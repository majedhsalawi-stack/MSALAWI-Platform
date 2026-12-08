import { UserManager, WebStorageStateStore, InMemoryWebStorage } from 'oidc-client-ts'
import type { IdentityConfiguration } from './identityConfiguration'

// Transaction state survives the authorization redirect in session storage.
// Access tokens are kept in memory, not persistent browser storage.
export function createIdentityManager(config: IdentityConfiguration) {
  return new UserManager({
    authority: config.authority,
    client_id: config.clientId,
    redirect_uri: config.redirectUri,
    post_logout_redirect_uri: config.postLogoutRedirectUri,
    scope: config.scope,
    response_type: 'code',
    disablePKCE: false,
    automaticSilentRenew: false,
    monitorSession: false,
    loadUserInfo: false,
    stateStore: new WebStorageStateStore({ store: window.sessionStorage }),
    userStore: new WebStorageStateStore({ store: new InMemoryWebStorage() })
  })
}
