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
    const response = await page.request.post(portal + '/api/platform/organizations', {
      headers:{authorization:authorizationHeader}, data:{nameAr:'اختبار',nameEn:'Denied'}
    })
    assert.ok([404,405].includes(response.status()), 'Organization writes must stay disabled')
    const tenant = await page.request.get(portal + '/api/organizations/' + a + '/units',
      {headers:{authorization:authorizationHeader}})
    assert.equal(tenant.status(), 403, 'Central read does not grant tenant directory access')
    await logout(page)
    console.log('Owner: central read-only organization directory, no implicit tenant access, disabled writes and logout verified.')
  } finally { await ownerContext.close() }
} finally { await browser.close() }
