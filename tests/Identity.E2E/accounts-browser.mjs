import assert from 'node:assert/strict'
import { chromium } from 'playwright'

const portal = 'https://portal.msalawi.test:8443'
const issuer = 'https://identity.msalawi.test:8443/realms/msalawi-e2e'
const a = '11111111-1111-4111-8111-111111111111'
const b = '22222222-2222-4222-8222-222222222222'
const browser = await chromium.launch({ headless: true })
const timeout = 35000
let stage = 'account test startup'
function checkpoint(value) { stage = value; console.log('[accounts] ' + value) }
const deadline = setTimeout(() => {
  console.error('[accounts] Hard deadline exceeded at: ' + stage)
  process.exit(1)
}, 150000)

async function login(context, username, password) {
  const page = await context.newPage()
  page.setDefaultTimeout(timeout)
  await page.goto(portal, { waitUntil: 'domcontentloaded' })
  const authorization = page.waitForRequest(request =>
    request.url().startsWith(issuer + '/protocol/openid-connect/auth?'), { timeout })
  await page.getByRole('button', {name: 'تسجيل الدخول', exact: true}).click()
  const parameters = new URL((await authorization).url()).searchParams
  assert.equal(parameters.get('response_type'), 'code')
  assert.equal(parameters.get('code_challenge_method'), 'S256')
  assert.equal(Boolean(parameters.get('code_challenge')), true)
  assert.equal(parameters.get('redirect_uri'), portal + '/auth/callback')
  await page.locator('#username').fill(username)
  await page.locator('#password').fill(password)
  const organizations = page.waitForResponse(response =>
    response.url() === portal + '/api/organizations' && response.request().method() === 'GET', { timeout })
  const directory = page.waitForResponse(response =>
    response.url() === portal + '/api/platform/organizations' && response.request().method() === 'GET', { timeout })
  await page.locator('#kc-login').click()
  await page.getByRole('button', {name: 'تسجيل الخروج', exact: true}).waitFor({state:'visible'})
  assert.equal(new URL(page.url()).pathname, '/')
  assert.equal(new URL(page.url()).search, '')
  const orgResponse = await organizations
  assert.equal(orgResponse.status(), 200)
  const authorizationHeader = (await orgResponse.request().allHeaders()).authorization
  // Test-only access token stays in memory. Never write it or headers to logs/artifacts.
  assert.equal(Boolean(authorizationHeader?.startsWith('Bearer ')), true)
  const token = authorizationHeader.slice(7)
  const persisted = await page.evaluate(value =>
    Object.values(sessionStorage).concat(Object.values(localStorage)).some(item => item.includes(value)), token)
  assert.equal(persisted, false, 'Access token must not be persisted')
  await page.getByRole('button', {name:'English', exact:true}).click()
  return {page, authorizationHeader, directory: await directory, orgResponse}
}

async function logout(page) {
  const endSession = page.waitForRequest(request =>
    request.url().startsWith(issuer + '/protocol/openid-connect/logout'), { timeout })
  await page.getByRole('button', {name:'Sign out', exact:true}).click()
  await endSession
  await page.waitForURL(url => url.origin === portal && url.pathname === '/', { timeout })
  await page.getByRole('button', {name:'تسجيل الدخول', exact:true}).waitFor({state:'visible'})
  const anonymous = await page.request.get(portal + '/api/organizations')
  assert.equal(anonymous.status(), 401)
}

const ownerId = '33333333-3333-4333-8333-333333333333'
const memberId = '44444444-4444-4444-8444-444444444444'
const newSubject = '99999999-9999-4999-8999-999999999999'
const usersPath = portal + '/api/platform/users'

try {
  const ownerContext = await browser.newContext({ignoreHTTPSErrors:false})
  const memberContext = await browser.newContext({ignoreHTTPSErrors:false})
  try {
    checkpoint('member login and central-user denial')
    const member = await login(memberContext,'pilot-member','Synthetic-Member-Only-1739!')
    assert.equal(member.directory.status(),403)
    assert.deepEqual((await member.orgResponse.json()).map(org=>org.id),[a])
    const memberHeaders={authorization:member.authorizationHeader}
    assert.equal((await member.page.request.get(usersPath,{headers:memberHeaders})).status(),403)
    assert.equal((await member.page.request.post(usersPath,{headers:memberHeaders,data:{subject:'denied-registration'}})).status(),403)
    assert.equal((await member.page.request.put(usersPath+'/'+memberId+'/status',{headers:memberHeaders,data:{suspended:true}})).status(),403)
    assert.equal(await member.page.getByRole('heading',{name:'Control center — user accounts',exact:true}).count(),0)

    checkpoint('owner login, user capabilities and protected account')
    const owner=await login(ownerContext,'pilot-owner','Synthetic-Owner-Only-1739!')
    assert.equal(owner.directory.status(),200)
    assert.deepEqual(await owner.orgResponse.json(),[])
    const page=owner.page
    const ownerHeaders={authorization:owner.authorizationHeader}
    const list=await page.request.get(usersPath,{headers:ownerHeaders})
    assert.equal(list.status(),200)
    const rows=await list.json()
    assert.equal(rows.find(row=>row.id===ownerId)?.protected,true)
    const caps=await page.request.get(usersPath+'/capabilities',{headers:ownerHeaders})
    assert.equal(caps.status(),200)
    assert.deepEqual(await caps.json(),{canCreate:true,canSetStatus:true})
    const directory = page.getByRole('region',{name:'Control center — user accounts',exact:true})
    await directory.waitFor({state:'visible'})
    const accountRow=subject=>directory.getByRole('row').filter({has:page.getByRole('cell',{name:subject,exact:true})})
    await accountRow(ownerId).getByRole('cell',{name:'Protected account',exact:true}).waitFor({state:'visible'})
    assert.equal((await page.request.put(usersPath+'/'+ownerId+'/status',{headers:ownerHeaders,data:{suspended:true}})).status(),403)

    checkpoint('registration: open form')
    await page.getByTestId('register-platform-user').click({timeout:10000})
    const registration=page.getByTestId('platform-user-registration')
    await registration.waitFor({state:'visible',timeout:10000})
    checkpoint('registration: fill provider subject')
    const subjectInput=registration.getByTestId('provider-subject')
    await subjectInput.fill(newSubject,{timeout:10000})
    assert.equal(await subjectInput.inputValue({timeout:10000}),newSubject)
    checkpoint('registration: explicitly confirm verified provider subject')
    const acknowledgement=registration.getByTestId('verify-provider-subject')
    assert.equal(await acknowledgement.getAttribute('aria-pressed'), 'false')
    await acknowledgement.click({timeout:10000})
    assert.equal(await acknowledgement.getAttribute('aria-pressed'), 'true')
    const submit=registration.getByTestId('submit-user-registration')
    assert.equal(await submit.isEnabled({timeout:10000}),true)
    checkpoint('registration: submit once through the UI')
    // The prior lab proved the POST committed (journal row present), but its
    // Playwright response listener never settled. Verify the actual UI success
    // and an independent restricted API read instead of retrying the mutation.
    await submit.click({timeout:10000,noWaitAfter:true})
    checkpoint('registration: verify UI success and persisted suspended state')
    await directory.getByRole('status').filter({hasText:'Account updated'}).waitFor({state:'visible',timeout:15000})
    await accountRow(newSubject).getByRole('cell',{name:'Suspended',exact:true}).waitFor({state:'visible',timeout:15000})
    const persistedAccounts=await page.request.get(usersPath,{headers:ownerHeaders,timeout:10000})
    assert.equal(persistedAccounts.status(),200)
    const persisted=(await persistedAccounts.json()).filter(account=>account.subject===newSubject)
    assert.equal(persisted.length,1)
    assert.equal(persisted[0].suspended,true)
    const registeredId=persisted[0].id
    assert.match(registeredId,/^[0-9a-f-]{36}$/i)

    async function accountChange(subject,id,button,nextLabel) {
      await accountRow(subject).getByRole('button',{name:button,exact:true}).click()
      const confirmation=directory.getByRole('form',{name:button,exact:true})
      await confirmation.getByRole('button',{name:'Confirm',exact:true}).click({timeout:10000,noWaitAfter:true})
      await directory.getByRole('status').filter({hasText:'Account updated'}).waitFor({state:'visible',timeout:15000})
      await accountRow(subject).getByRole('cell',{name:nextLabel,exact:true}).waitFor({state:'visible',timeout:15000})
      const confirmed=await page.request.get(usersPath,{headers:ownerHeaders,timeout:10000})
      assert.equal(confirmed.status(),200)
      const found=(await confirmed.json()).filter(account=>account.id===id)
      assert.equal(found.length,1)
      assert.equal(found[0].suspended,nextLabel==='Suspended')
    }

    checkpoint('activate new account without membership or grants')
    await accountChange(newSubject,registeredId,'Enable account','Enabled')
    const newContext=await browser.newContext({ignoreHTTPSErrors:false})
    try {
      const fresh=await login(newContext,'pilot-unassigned','Synthetic-Unassigned-Only-1739!')
      assert.deepEqual(await fresh.orgResponse.json(),[])
      assert.equal(fresh.directory.status(),403)
      assert.equal((await fresh.page.request.get(usersPath,{headers:{authorization:fresh.authorizationHeader}})).status(),403)
      assert.equal((await fresh.page.request.get(portal+'/api/organizations/'+a+'/units',{headers:{authorization:fresh.authorizationHeader}})).status(),403)
      checkpoint('manager assignment: appoint activated user in organization B')
      const panel=page.getByRole('region',{name:'Control center — organization managers',exact:true})
      await panel.getByTestId('manager-organization').selectOption(b,{timeout:10000})
      await panel.getByTestId('manager-candidate').selectOption(registeredId,{timeout:15000})
      await panel.getByRole('button',{name:'Appoint manager',exact:true}).click({timeout:10000})
      await panel.getByRole('button',{name:'Confirm assignment',exact:true}).click({timeout:10000,noWaitAfter:true})
      await panel.getByRole('status').filter({hasText:'Manager assignment updated'}).waitFor({state:'visible',timeout:15000})
      await panel.getByTestId('current-manager').filter({hasText:newSubject}).waitFor({state:'visible',timeout:15000})
      const managerPath=portal+'/api/platform/organizations/'+b+'/manager'
      const assigned=await page.request.get(managerPath,{headers:ownerHeaders,timeout:10000})
      assert.equal(assigned.status(),200)
      assert.equal((await assigned.json()).userId,registeredId)
      const freshHeaders={authorization:fresh.authorizationHeader}
      const bUnits=portal+'/api/organizations/'+b+'/units'
      assert.equal((await fresh.page.request.get(bUnits,{headers:freshHeaders,timeout:10000})).status(),200)
      assert.equal((await fresh.page.request.get(portal+'/api/organizations/'+a+'/units',{headers:freshHeaders,timeout:10000})).status(),403)
      assert.equal((await fresh.page.request.put(managerPath,{headers:freshHeaders,data:{userId:registeredId,active:false},timeout:10000})).status(),403)
      checkpoint('local staff delegation: manager signs in with newly assigned institution')
      const staffContext=await browser.newContext({ignoreHTTPSErrors:false})
      try {
        const managing=await login(staffContext,'pilot-unassigned','Synthetic-Unassigned-Only-1739!')
        assert.deepEqual((await managing.orgResponse.json()).map(org=>org.id),[b])
        const managerHeaders={authorization:managing.authorizationHeader}
        const staffPath=portal+'/api/organizations/'+b+'/staff'
        assert.equal((await managing.page.request.get(portal+'/api/organizations/'+a+'/staff',{headers:managerHeaders})).status(),403)
        assert.equal((await managing.page.request.put(staffPath,{headers:managerHeaders,data:{userId:ownerId,active:true}})).status(),403)
        assert.equal((await member.page.request.get(staffPath,{headers:memberHeaders})).status(),403)
        assert.equal((await member.page.request.get(bUnits,{headers:memberHeaders})).status(),403)
        await managing.page.getByTestId('workspace-organization').selectOption(b,{timeout:10000})
        const staffPanel=managing.page.getByRole('region',{name:'Organization staff',exact:true})
        await staffPanel.waitFor({state:'visible',timeout:15000})
        const approvedAccountId=await directory.getByTestId('delegation-id-'+memberId).innerText({timeout:10000})
        assert.equal(approvedAccountId,memberId)
        assert.equal(await directory.getByTestId('delegation-id-'+ownerId).count(),0)
        await staffPanel.getByTestId('staff-candidate').fill(approvedAccountId)
        await staffPanel.getByRole('button',{name:'Grant staff role',exact:true}).click()
        await staffPanel.getByRole('button',{name:'Confirm',exact:true}).click({timeout:10000,noWaitAfter:true})
        await staffPanel.getByRole('status').filter({hasText:'Staff role updated'}).waitFor({state:'visible',timeout:15000})
        const staffRow=staffPanel.getByTestId('staff-row-'+memberId)
        await staffRow.getByRole('cell',{name:'Assigned',exact:true}).waitFor({state:'visible',timeout:15000})
        const staffState=await managing.page.request.get(staffPath,{headers:managerHeaders,timeout:10000})
        assert.equal(staffState.status(),200)
        assert.deepEqual((await staffState.json()).members.map(row=>[row.userId,row.active]),[[memberId,true]])
        assert.equal((await member.page.request.get(bUnits,{headers:memberHeaders})).status(),200)
        assert.equal((await member.page.request.put(staffPath,{headers:memberHeaders,data:{userId:registeredId,active:true}})).status(),403)

        checkpoint('local staff delegation: revoke B without affecting pre-existing A access')
        await staffRow.getByRole('button',{name:'Revoke staff role',exact:true}).click()
        await staffPanel.getByRole('button',{name:'Confirm',exact:true}).click({timeout:10000,noWaitAfter:true})
        await staffPanel.getByRole('status').filter({hasText:'Staff role updated'}).waitFor({state:'visible',timeout:15000})
        await staffRow.getByRole('cell',{name:'Revoked',exact:true}).waitFor({state:'visible',timeout:15000})
        assert.equal((await member.page.request.get(bUnits,{headers:memberHeaders})).status(),403)
        assert.equal((await member.page.request.get(portal+'/api/organizations/'+a+'/units',{headers:memberHeaders})).status(),200)
        const revokedStaff=await managing.page.request.get(staffPath,{headers:managerHeaders,timeout:10000})
        assert.equal(revokedStaff.status(),200)
        assert.deepEqual((await revokedStaff.json()).members.map(row=>[row.userId,row.active]),[[memberId,false]])
        console.log('Staff: actual manager UI grant and revocation, tenant isolation, protected owner and original membership verified.')
        checkpoint('role permission matrix: two fixed profiles and independent live access')
        const profilePath=portal+'/api/organizations/'+b+'/role-profiles'
        const profilePanel=managing.page.getByRole('region',{name:'Role permission matrix',exact:true})
        await profilePanel.getByRole('columnheader',{name:'Structure reader',exact:true}).waitFor({state:'visible',timeout:15000})
        await profilePanel.getByRole('columnheader',{name:'Job directory reader',exact:true}).waitFor({state:'visible',timeout:15000})
        const profileState=await managing.page.request.get(profilePath,{headers:managerHeaders})
        assert.equal(profileState.status(),200)
        assert.deepEqual((await profileState.json()).profiles,[
          {key:'structure',permissions:['organization.read','organization.units.read']},
          {key:'workforce',permissions:['organization.read','organization.job_titles.read','organization.positions.read']}
        ])
        assert.equal((await managing.page.request.put(profilePath,{headers:managerHeaders,data:{userId:memberId,profile:'platform.owner',active:true}})).status(),400)
        assert.equal((await managing.page.request.put(profilePath,{headers:managerHeaders,data:{userId:ownerId,profile:'structure',active:true}})).status(),403)
        assert.equal((await managing.page.request.get(portal+'/api/organizations/'+a+'/role-profiles',{headers:managerHeaders})).status(),403)
        const bTitles=portal+'/api/organizations/'+b+'/job-titles'
        const bPositions=portal+'/api/organizations/'+b+'/positions'
        async function grantProfile(profile) {
          await profilePanel.getByTestId('profile-candidate').fill(approvedAccountId)
          await profilePanel.getByTestId('profile-choice').selectOption(profile)
          await profilePanel.getByRole('button',{name:'Grant specialized role',exact:true}).click()
          await profilePanel.getByRole('button',{name:'Confirm',exact:true}).click({timeout:10000,noWaitAfter:true})
          await profilePanel.getByRole('status').filter({hasText:'Specialized role updated'}).waitFor({state:'visible',timeout:15000})
          await profilePanel.getByTestId('profile-row-'+profile+'-'+memberId).getByRole('cell',{name:'Assigned',exact:true}).waitFor({state:'visible',timeout:15000})
        }
        async function revokeProfile(profile) {
          const row=profilePanel.getByTestId('profile-row-'+profile+'-'+memberId)
          await row.getByRole('button',{name:'Revoke specialized role',exact:true}).click()
          await profilePanel.getByRole('button',{name:'Confirm',exact:true}).click({timeout:10000,noWaitAfter:true})
          await profilePanel.getByRole('status').filter({hasText:'Specialized role updated'}).waitFor({state:'visible',timeout:15000})
          await row.getByRole('cell',{name:'Revoked',exact:true}).waitFor({state:'visible',timeout:15000})
        }
        await grantProfile('structure')
        assert.equal((await member.page.request.get(bUnits,{headers:memberHeaders})).status(),200)
        assert.equal((await member.page.request.get(bTitles,{headers:memberHeaders})).status(),403)
        assert.equal((await member.page.request.get(bPositions,{headers:memberHeaders})).status(),403)
        await grantProfile('workforce')
        assert.equal((await member.page.request.get(bTitles,{headers:memberHeaders})).status(),200)
        assert.equal((await member.page.request.get(bPositions,{headers:memberHeaders})).status(),200)
        assert.equal((await member.page.request.get(profilePath,{headers:memberHeaders})).status(),403)
        checkpoint('governance: inspect live permissions after both profile grants')
        const governancePath=portal+'/api/organizations/'+b+'/governance'
        assert.equal((await member.page.request.get(governancePath,{headers:memberHeaders})).status(),403)
        assert.equal((await managing.page.request.get(portal+'/api/organizations/'+a+'/governance',{headers:managerHeaders})).status(),403)
        const governancePanel=managing.page.getByRole('region',{name:'Institutional governance and audit',exact:true})
        await governancePanel.waitFor({state:'visible',timeout:15000})
        await governancePanel.getByTestId('governance-member-query').fill(approvedAccountId)
        await governancePanel.getByRole('button',{name:'Search by ID',exact:true}).click()
        const governanceRow=governancePanel.getByTestId('governance-member-'+memberId)
        const effective=governanceRow.getByTestId('governance-effective-permissions')
        await effective.locator('[data-permission="organization.units.read"]').waitFor({state:'visible',timeout:15000})
        await effective.locator('[data-permission="organization.job_titles.read"]').waitFor({state:'visible',timeout:15000})
        await effective.locator('[data-permission="organization.positions.read"]').waitFor({state:'visible',timeout:15000})
        const managerReport=await managing.page.request.get(governancePath+'?memberId='+registeredId,{headers:managerHeaders})
        assert.equal(managerReport.status(),200)
        const managerSnapshot=await managerReport.json()
        assert.equal(managerSnapshot.events.length,1)
        assert.equal(managerSnapshot.events[0].role,'manager')
        assert.equal(managerSnapshot.events[0].actorScope,'central')
        assert.equal(managerSnapshot.events[0].actorId,null)
        assert.equal(managerSnapshot.members[0].managerActive,true)
        checkpoint('role permission matrix: revoke structure without affecting job directory')
        await revokeProfile('structure')
        assert.equal((await member.page.request.get(bUnits,{headers:memberHeaders})).status(),403)
        assert.equal((await member.page.request.get(bTitles,{headers:memberHeaders})).status(),200)
        assert.equal((await member.page.request.get(bPositions,{headers:memberHeaders})).status(),200)
        await governancePanel.getByRole('button',{name:'Refresh governance',exact:true}).click()
        await effective.locator('[data-permission="organization.units.read"]').waitFor({state:'hidden',timeout:15000})
        await effective.locator('[data-permission="organization.job_titles.read"]').waitFor({state:'visible',timeout:15000})
        await revokeProfile('workforce')
        assert.equal((await member.page.request.get(bTitles,{headers:memberHeaders})).status(),403)
        assert.equal((await member.page.request.get(bPositions,{headers:memberHeaders})).status(),403)
        assert.equal((await member.page.request.get(portal+'/api/organizations/'+a+'/units',{headers:memberHeaders})).status(),200)
        const finalProfiles=await managing.page.request.get(profilePath,{headers:managerHeaders})
        assert.equal(finalProfiles.status(),200)
        assert.deepEqual((await finalProfiles.json()).assignments.map(row=>[row.profile,row.active]),[['structure',false],['workforce',false]])
        console.log('Profiles: actual UI grants and independent revocations, least privilege, original membership and protected owner verified.')
        checkpoint('governance: refresh revoked permissions and immutable before/after history')
        await governancePanel.getByRole('button',{name:'Refresh governance',exact:true}).click()
        await effective.getByText('No effective permissions',{exact:true}).waitFor({state:'visible',timeout:15000})
        await governancePanel.getByTestId('governance-events').waitFor({state:'visible',timeout:15000})
        assert.equal(await governancePanel.getByTestId('governance-event').count(),6)
        const auditResponse=await managing.page.request.get(governancePath+'?memberId='+memberId,{headers:managerHeaders})
        assert.equal(auditResponse.status(),200)
        assert.equal(auditResponse.headers()['cache-control'],'no-store')
        const report=await auditResponse.json()
        assert.equal(report.memberTotal,1)
        assert.equal(report.eventTotal,6)
        assert.deepEqual(report.members[0].effectivePermissions,[])
        assert.equal(report.members[0].roles.length,3)
        assert.ok(report.members[0].roles.every(row=>!row.active))
        assert.ok(report.events.every(event=>event.targetId===memberId&&event.actorScope==='local'&&event.actorId===registeredId))
        assert.equal(report.events.filter(event=>event.oldActive===null&&event.newActive).length,3)
        assert.equal(report.events.filter(event=>event.oldActive===true&&!event.newActive).length,3)
        assert.equal(report.events.filter(event=>event.membershipCreated).length,1)
        const protectedReport=await managing.page.request.get(governancePath+'?memberId='+ownerId,{headers:managerHeaders})
        assert.equal(protectedReport.status(),200)
        const protectedSnapshot=await protectedReport.json()
        assert.deepEqual(protectedSnapshot.members,[])
        assert.deepEqual(protectedSnapshot.events,[])
        console.log('Governance: actual UI effective permission changes, scoped audit history and central account redaction verified.')
        checkpoint('structure: create, edit, protect and disable a parent and child unit')
        const unitPath=portal+'/api/organizations/'+b+'/unit-management'
        const unitPanel=managing.page.getByRole('region',{name:'Organization unit management',exact:true})
        await unitPanel.waitFor({state:'visible',timeout:15000})
        assert.equal((await member.page.request.get(unitPath,{headers:memberHeaders})).status(),403)
        assert.equal((await managing.page.request.get(portal+'/api/organizations/'+a+'/unit-management',{headers:managerHeaders})).status(),403)
        async function unitSnapshot(){
          const response=await managing.page.request.get(unitPath,{headers:managerHeaders})
          assert.equal(response.status(),200)
          assert.equal(response.headers()['cache-control'],'no-store')
          return await response.json()
        }
        async function createUnit(code,name,parent=''){
          await unitPanel.getByRole('button',{name:'Add unit',exact:true}).click()
          await unitPanel.getByTestId('unit-code').fill(code)
          await unitPanel.getByTestId('unit-name-ar').fill('وحدة اختبار')
          await unitPanel.getByTestId('unit-name-en').fill(name)
          if(parent)await unitPanel.getByTestId('unit-parent').selectOption(parent)
          await unitPanel.getByRole('button',{name:'Create unit',exact:true}).click({noWaitAfter:true})
          await unitPanel.getByTestId('managed-unit-'+code).waitFor({state:'visible',timeout:15000})
          return (await unitSnapshot()).units.find(u=>u.code===code)
        }
        const pilotRoot=await createUnit('PILOT-ADMIN','Pilot Administration')
        const pilotChild=await createUnit('PILOT-SECTION','Pilot Section',pilotRoot.id)
        assert.equal(pilotChild.parentId,pilotRoot.id)
        assert.equal(pilotChild.revision,1)
        const rootRow=unitPanel.getByTestId('managed-unit-PILOT-ADMIN')
        const childRow=unitPanel.getByTestId('managed-unit-PILOT-SECTION')
        await childRow.getByRole('button',{name:'Edit unit',exact:true}).click()
        await unitPanel.getByTestId('unit-name-en').fill('Pilot Section Updated')
        await unitPanel.getByRole('button',{name:'Save unit',exact:true}).click({noWaitAfter:true})
        await childRow.getByRole('cell',{name:'Pilot Section Updated',exact:true}).waitFor({state:'visible',timeout:15000})
        const stale=await managing.page.request.put(unitPath+'/'+pilotChild.id,{headers:managerHeaders,data:{...pilotChild,nameEn:'Stale edit'}})
        assert.equal(stale.status(),409)
        const cycle=await managing.page.request.put(unitPath+'/'+pilotRoot.id,{headers:managerHeaders,data:{...pilotRoot,parentId:pilotChild.id}})
        assert.equal(cycle.status(),409)
        await rootRow.getByRole('button',{name:'Edit unit',exact:true}).click()
        await unitPanel.getByTestId('unit-active').uncheck()
        await unitPanel.getByRole('button',{name:'Save unit',exact:true}).click({noWaitAfter:true})
        await unitPanel.getByRole('status').filter({hasText:'Revision, code or hierarchy conflict'}).waitFor({state:'visible',timeout:15000})
        await unitPanel.getByRole('button',{name:'Cancel',exact:true}).click()
        for(const row of [childRow,rootRow]){
          await row.getByRole('button',{name:'Edit unit',exact:true}).click()
          await unitPanel.getByTestId('unit-active').uncheck()
          await unitPanel.getByRole('button',{name:'Save unit',exact:true}).click({noWaitAfter:true})
          await row.getByRole('cell',{name:'Inactive',exact:true}).waitFor({state:'visible',timeout:15000})
        }
        const unitsFinal=await unitSnapshot()
        assert.equal(unitsFinal.events.length,5)
        assert.ok(unitsFinal.events.every(e=>e.actorId===registeredId))
        assert.equal(unitsFinal.events.filter(e=>e.before===null).length,2)
        assert.equal(unitsFinal.units.find(u=>u.id===pilotChild.id).revision,3)
        assert.equal(unitsFinal.units.find(u=>u.id===pilotRoot.id).revision,2)
        console.log('Unit management: actual UI hierarchy, revision conflict, dependency protection and audit verified.')
      } finally { await staffContext.close() }
      checkpoint('manager assignment: revoke and deny the same bearer ticket')
      await panel.getByRole('button',{name:'Revoke assignment',exact:true}).click({timeout:10000})
      await panel.getByRole('button',{name:'Confirm revocation',exact:true}).click({timeout:10000,noWaitAfter:true})
      await panel.getByTestId('current-manager').filter({hasText:'No assigned manager'}).waitFor({state:'visible',timeout:15000})
      const revoked=await page.request.get(managerPath,{headers:ownerHeaders,timeout:10000})
      assert.equal(revoked.status(),200)
      assert.equal((await revoked.json()).occupied,false)
      assert.equal((await fresh.page.request.get(bUnits,{headers:freshHeaders,timeout:10000})).status(),403)
      assert.equal((await fresh.page.request.get(portal+'/api/organizations/'+b+'/unit-management',{headers:freshHeaders})).status(),403)
      assert.equal((await fresh.page.request.get(portal+'/api/organizations/'+b+'/staff',{headers:freshHeaders})).status(),403)
      assert.equal((await fresh.page.request.put(portal+'/api/organizations/'+b+'/staff',{headers:freshHeaders,data:{userId:memberId,active:true}})).status(),403)
      assert.equal((await fresh.page.request.get(portal+'/api/organizations/'+b+'/role-profiles',{headers:freshHeaders})).status(),403)
      assert.equal((await fresh.page.request.put(portal+'/api/organizations/'+b+'/role-profiles',{headers:freshHeaders,data:{userId:memberId,profile:'structure',active:true}})).status(),403)
      assert.equal((await fresh.page.request.get(portal+'/api/organizations/'+b+'/governance',{headers:freshHeaders})).status(),403)
      console.log('Manager: real UI appointment and revocation, single-tenant scope and existing-token denial verified.')
      await logout(fresh.page)
    } finally { await newContext.close() }

    checkpoint('suspend existing member and restore same bearer ticket')
    const unitPath=portal+'/api/organizations/'+a+'/units'
    assert.equal((await member.page.request.get(unitPath,{headers:memberHeaders})).status(),200)
    await accountChange(memberId,memberId,'Suspend account','Suspended')
    assert.equal((await member.page.request.get(unitPath,{headers:memberHeaders})).status(),403)
    await accountChange(memberId,memberId,'Enable account','Enabled')
    assert.equal((await member.page.request.get(unitPath,{headers:memberHeaders})).status(),200)

    checkpoint('logout and verify both sessions cleared')
    await logout(member.page)
    await logout(owner.page)
    console.log('Accounts: real registration and activation, protected owner, no implicit access, member suspension and same-token restoration verified.')
  } finally {
    await memberContext.close()
    await ownerContext.close()
  }
} catch (error) {
  // Do not print request URLs, headers, tokens, screenshots or HTML from identity pages.
  console.error('[accounts] Failed at: ' + stage + ' (' + (error?.name ?? 'Error') + ')')
  process.exitCode=1
} finally {
  try { await browser.close() } finally { clearTimeout(deadline) }
}
