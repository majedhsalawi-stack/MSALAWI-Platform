# Platform organization read API

GET /api/platform/organizations is registered only when authentication is enabled. Requires verified identity and an active platform.organizations.read grant. Tenant membership alone does not authorize this endpoint. Returns organization identifiers and bilingual names only; 401 for missing verified identity, 403 for missing grant, 200 for authorized results. Runtime role may read platform grants but not mutate them. No owner account is provisioned. Signed-token HTTP tests and actual runtime deployment remain release gates.
