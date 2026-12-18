# OIDC session lifecycle

Adds a React adapter for redirect sign-in, callback processing, token expiry, user unload and logout. Bootstrap must be invoked once outside React and its promise passed to the component. The workspace is cleared on logout or expiry. The callback URL is cleaned after processing. Tokens remain in memory. The demo entry point is unchanged; no provider is configured. Browser tests for callback, logout failure, expiry, reload and concurrent session changes are required before live activation. Provider logout support must be verified.
