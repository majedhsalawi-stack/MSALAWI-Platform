# OIDC client adapter

Introduces pinned oidc-client-ts 3.3.0 and a UserManager factory configured for authorization code with PKCE. Redirect transaction state uses sessionStorage; user tokens use in-memory storage. Reloading the page therefore loses the local user session. Silent renewal is disabled for this initial pilot. No provider credentials are committed. The factory is not yet mounted in the entry point; callback handling, logout, expiry events, dependency lockfile and security review, and browser integration tests remain required before live activation.
