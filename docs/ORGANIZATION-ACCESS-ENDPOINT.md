# Organization access endpoint

GET /api/organizations/{tenantId}/access is available only when authentication is enabled. It requires the verified bearer identity and a live organization.read permission in the requested tenant. It returns 204 on success, 403 for denied access, 401 for unauthenticated requests, and 400 for an empty tenant ID. No organization data is returned. The permission is explicit and must be provisioned through an authorized process.

This is a read-only access probe, not a tenant session or a write authorization. Signed-token end-to-end tests, permission provisioning, tenant-scoped resource access and revocation handling remain required before production deployment.
