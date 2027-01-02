# Institutional web API adapter

Typed same-origin read client for organizations, units, job titles and positions. Caller supplies a short-lived access token through an asynchronous callback. No token storage or login form is implemented. Requests reject redirects and do not cache responses. Server remains authoritative for tenant permissions. JSON types are compile-time contracts, not runtime validation.

The demo workspace remains separate and fictional. Before live activation: select and configure an OIDC provider with authorization code + PKCE, verify signed-token HTTP tests, configure same-origin HTTPS reverse proxy, implement session expiry and tenant-switch cancellation, validate response shapes, and test unauthorized and empty states. No live credentials or real organization data are required for this commit.
