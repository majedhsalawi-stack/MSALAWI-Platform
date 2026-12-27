import assert from 'node:assert/strict'
import { chromium } from 'playwright'

const portal = 'https://portal.msalawi.test:8443'
const issuer = 'https://identity.msalawi.test:8443/realms/msalawi-e2e'
const a = '11111111-1111-4111-8111-111111111111'
const b = '22222222-2222-4222-8222-222222222222'
const browser = await chromium.launch({ headless: true })
const timeout = 90000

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

try {
  // Chromium uses the lab CA installed in runner trust; TLS errors are NOT ignored.
  const memberContext = await browser.newContext({ ignoreHTTPSErrors: false })
  try {
    const {page, authorizationHeader, directory, orgResponse} =
      await login(memberContext, 'pilot-member', 'Synthetic-Member-Only-1739!')
    assert.equal(directory.status(), 403)
    const organizations = await orgResponse.json()
    assert.deepEqual(organizations.map(org => org.id), [a])
    await page.getByRole('heading', {name:'Available organizations', exact:true}).waitFor({state:'visible'})
    const select = page.locator('select')
    const options = await select.locator('option').evaluateAll(nodes => nodes.map(node => node.value))
    assert.deepEqual(options, ['', a])
    await select.selectOption(a)
    await page.getByRole('cell', {name:'Pilot Operations A', exact:true}).waitFor({state:'visible'})
    await page.getByRole('button', {name:'Job titles', exact:true}).click()
    await page.getByRole('cell', {name:'Pilot Director A', exact:true}).waitFor({state:'visible'})
    await page.getByRole('button', {name:'Positions', exact:true}).click()
    await page.getByRole('cell', {name:'PILOT-A-01', exact:true}).waitFor({state:'visible'})
    for (const resource of ['units','job-titles','positions','access']) {
      const response = await page.request.get(portal + '/api/organizations/' + b + '/' + resource,
        {headers:{authorization:authorizationHeader}})
      assert.equal(response.status(), 403)
    }
    assert.equal(await page.getByRole('heading', {name:'Control center — organization directory'}).count(), 0)
    assert.equal(await page.getByRole('button', {name:'Add organization', exact:true}).count(), 0)
    for (const method of ['POST','PUT']) {
      const suffix = method === 'PUT' ? '/' + a : ''
      const denied = await page.request.fetch(portal + '/api/platform/organizations' + suffix, {
        method, headers:{authorization:authorizationHeader}, data:{nameAr:'لا',nameEn:'Denied member write'}
      })
      assert.equal(denied.status(), 403)
    }
    const deniedStatus = await page.request.put(portal + '/api/platform/organizations/' + a + '/status',
      {headers:{authorization:authorizationHeader},data:{active:false}})
    assert.equal(deniedStatus.status(), 403)
    const deniedUserDirectory = await page.request.get(portal + '/api/platform/users',{headers:{authorization:authorizationHeader}})
    assert.equal(deniedUserDirectory.status(),403)
    const deniedRegistration = await page.request.post(portal + '/api/platform/users',{headers:{authorization:authorizationHeader},data:{subject:'denied-registration'}})
    assert.equal(deniedRegistration.status(),403)
    await logout(page)
    console.log('Member: real OIDC login, three tenant directories, cross-tenant denials and logout verified.')
  } finally { await memberContext.close() }

  const ownerContext = await browser.newContext({ ignoreHTTPSErrors: false })
  try {
    const {page, authorizationHeader, directory, orgResponse} =
      await login(ownerContext, 'pilot-owner', 'Synthetic-Owner-Only-1739!')
    assert.equal(directory.status(), 200)
    assert.deepEqual((await orgResponse.json()).map(org => org.id), [])
    const organizations = await directory.json()
    assert.deepEqual(organizations.map(org => org.id).sort(), [a,b])
    await page.getByRole('heading', {name:'Control center — organization directory', exact:true}).waitFor({state:'visible'})
    await page.getByRole('cell', {name:'Pilot Association A', exact:true}).waitFor({state:'visible'})
    await page.getByRole('cell', {name:'Pilot Association B', exact:true}).waitFor({state:'visible'})
    // Exercise the real, permission-gated UI against the audited database procedures.
    await page.getByRole('button', {name:'Add organization', exact:true}).click()
    await page.getByLabel('Arabic name', {exact:true}).fill('جهة اختبار متصفح')
    await page.getByLabel('English name', {exact:true}).fill('Pilot Browser Created')
    const created = page.waitForResponse(r => r.url() === portal + '/api/platform/organizations' && r.request().method() === 'POST', {timeout})
    await page.getByRole('button', {name:'Save', exact:true}).click()
    assert.equal((await created).status(), 201)
    const row = page.getByRole('row').filter({has: page.getByRole('cell', {name:'Pilot Browser Created', exact:true})})
    await row.getByRole('button', {name:'Edit', exact:true}).click()
    await page.getByLabel('Arabic name', {exact:true}).fill('جهة اختبار محدثة')
    await page.getByLabel('English name', {exact:true}).fill('Pilot Browser Updated')
    const updated = page.waitForResponse(r => r.url().startsWith(portal + '/api/platform/organizations/') && r.request().method() === 'PUT', {timeout})
    await page.getByRole('button', {name:'Save', exact:true}).click()
    assert.equal((await updated).status(), 204)
    await page.getByRole('cell', {name:'Pilot Browser Updated', exact:true}).waitFor({state:'visible'})
    assert.equal(await page.getByRole('cell', {name:'Pilot Browser Created', exact:true}).count(), 0)
    const association = page.getByRole('row').filter({has:page.getByRole('cell',{name:'Pilot Association A',exact:true})})
    async function statusChange(button, nextLabel) {
      await association.getByRole('button',{name:button,exact:true}).click()
      await page.getByRole('group',{name:button,exact:true}).waitFor({state:'visible'})
      const changed = page.waitForResponse(r => r.url() === portal + '/api/platform/organizations/' + a + '/status' && r.request().method() === 'PUT', {timeout})
      await page.getByRole('button',{name:'Confirm',exact:true}).click()
      assert.equal((await changed).status(),204)
      await association.getByRole('cell',{name:nextLabel,exact:true}).waitFor({state:'visible'})
    }
    const accounts = page.getByRole('heading',{name:'Control center — user accounts',exact:true})
    await accounts.waitFor({state:'visible'})
    const ownerRow = page.getByRole('row').filter({has:page.getByRole('cell',{name:'33333333-3333-4333-8333-333333333333',exact:true})})
    await ownerRow.getByRole('cell',{name:'Protected account',exact:true}).waitFor({state:'visible'})
    const protectedResponse = await page.request.put(portal + '/api/platform/users/33333333-3333-4333-8333-333333333333/status',
      {headers:{authorization:authorizationHeader},data:{suspended:true}})
    assert.equal(protectedResponse.status(),403)
    const newSubject='99999999-9999-4999-8999-999999999999'
    await page.getByRole('button',{name:'Register user',exact:true}).click()
    const registration = page.getByRole('form',{name:'Register user',exact:true})
    await registration.getByLabel('Provider subject (sub)',{exact:true}).fill(newSubject)
    await registration.getByRole('checkbox').check()
    const registered = page.waitForResponse(r=>r.url()===portal+'/api/platform/users'&&r.request().method()==='POST',{timeout})
    await registration.getByRole('button',{name:'Confirm',exact:true}).click()
    const registrationResponse=await registered
    assert.equal(registrationResponse.status(),201)
    const registeredId=(await registrationResponse.json()).id
    async function accountChange(subject,id,button,nextLabel) {
      const account=page.getByRole('row').filter({has:page.getByRole('cell',{name:subject,exact:true})})
      await account.getByRole('button',{name:button,exact:true}).click()
      const changed=page.waitForResponse(r=>r.url()===portal+'/api/platform/users/'+id+'/status'&&r.request().method()==='PUT',{timeout})
      await page.getByRole('form',{name:button,exact:true}).getByRole('button',{name:'Confirm',exact:true}).click()
      assert.equal((await changed).status(),204)
      await account.getByRole('cell',{name:nextLabel,exact:true}).waitFor({state:'visible'})
    }
    await accountChange(newSubject,registeredId,'Enable account','Enabled')
    // Real provider login for the newly registered and activated identity: no memberships/grants.
    const newContext=await browser.newContext({ignoreHTTPSErrors:false})
    try {
      const fresh=await login(newContext,'pilot-unassigned','Synthetic-Unassigned-Only-1739!')
      assert.deepEqual(await fresh.orgResponse.json(),[])
      assert.equal(fresh.directory.status(),403)
      assert.equal((await fresh.page.request.get(portal+'/api/platform/users',{headers:{authorization:fresh.authorizationHeader}})).status(),403)
      await logout(fresh.page)
    } finally { await newContext.close() }
    await statusChange('Deactivate','Inactive')
    // Authenticate a member while its organization is inactive, then reuse
    // that exact bearer ticket after reactivation without re-authentication.
    const disabledContext = await browser.newContext({ignoreHTTPSErrors:false})
    try {
      const disabled = await login(disabledContext,'pilot-member','Synthetic-Member-Only-1739!')
      assert.deepEqual(await disabled.orgResponse.json(),[])
      assert.equal(disabled.directory.status(),403)
      for (const resource of ['units','job-titles','positions','access']) {
        const response = await disabled.page.request.get(portal + '/api/organizations/' + a + '/' + resource,
          {headers:{authorization:disabled.authorizationHeader}})
        assert.equal(response.status(),403)
      }
      await statusChange('Activate','Active')
      const restored = await disabled.page.request.get(portal + '/api/organizations/' + a + '/units',
        {headers:{authorization:disabled.authorizationHeader}})
      assert.equal(restored.status(),200)
      assert.deepEqual((await restored.json()).map(unit => unit.nameEn),['Pilot Operations A'])
      const memberId='44444444-4444-4444-8444-444444444444'
      await accountChange(memberId,memberId,'Suspend account','Suspended')
      const deniedAccount=await disabled.page.request.get(portal+'/api/organizations/'+a+'/units',{headers:{authorization:disabled.authorizationHeader}})
      assert.equal(deniedAccount.status(),403)
      await accountChange(memberId,memberId,'Enable account','Enabled')
      const restoredAccount=await disabled.page.request.get(portal+'/api/organizations/'+a+'/units',{headers:{authorization:disabled.authorizationHeader}})
      assert.equal(restoredAccount.status(),200)
      console.log('Accounts: real registration and activation, protected owner, no implicit access, member suspension and same-token restoration verified.')
      await logout(disabled.page)
      console.log('Lifecycle: real browser confirmation, disabled tenant denial and same-token restoration verified.')
    } finally { await disabledContext.close() }
    const tenant = await page.request.get(portal + '/api/organizations/' + a + '/units',
      {headers:{authorization:authorizationHeader}})
    assert.equal(tenant.status(), 403, 'Central read does not grant tenant directory access')
    await logout(page)
    console.log('Owner: actual UI create and update, no implicit tenant access and logout verified.')
  } finally { await ownerContext.close() }
} finally { await browser.close() }
