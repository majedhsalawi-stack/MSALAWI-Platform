export interface IdentityConfiguration {
  authority: string
  clientId: string
  redirectUri: string
  postLogoutRedirectUri: string
  scope: string
}

export function readIdentityConfiguration(env: Record<string, unknown>, origin: string): IdentityConfiguration {
  const required = (key: string): string => {
    const value = env[key]
    if (typeof value !== 'string' || !value.trim()) throw new Error('Missing identity configuration: ' + key)
    return value.trim()
  }
  const authority = new URL(required('VITE_OIDC_AUTHORITY'))
  const site = new URL(origin)
  if (authority.protocol !== 'https:' || authority.username || authority.password || authority.search || authority.hash)
    throw new Error('Invalid HTTPS identity authority')
  if (site.protocol !== 'https:' || site.origin !== origin)
    throw new Error('HTTPS application origin required')
  const clientId = required('VITE_OIDC_CLIENT_ID')
  const scopes = required('VITE_OIDC_SCOPE').split(/\s+/)
  if (!scopes.includes('openid')) throw new Error('OpenID scope required')
  return {
    authority: authority.href.replace(/\/$/, ''),
    clientId,
    redirectUri: site.origin + '/auth/callback',
    postLogoutRedirectUri: site.origin + '/',
    scope: scopes.join(' ')
  }
}
