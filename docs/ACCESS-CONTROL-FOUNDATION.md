# Access control foundation

TenantRole, RoleAssignment and PermissionPolicy implement an initial deny-by-default tenant-scoped RBAC domain. Exact permission codes are required; wildcard grants are rejected. Revoked memberships and assignments deny access. Role assignment requires an active matching membership.

This is domain logic only. Trusted persistent account, membership and role loading, permission catalog, authenticated administration, resource-level policy checks, audit of grants and revocations, and API integration remain outstanding. No endpoint is enabled by this change. The database migration snapshot gate remains open.
