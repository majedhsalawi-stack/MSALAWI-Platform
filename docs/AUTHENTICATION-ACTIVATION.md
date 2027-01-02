# Opt-in authentication activation

Authentication:Enabled defaults to false. When explicitly enabled, the application registers institutional JWT authentication, the verified identity adapter and PostgreSQL permission lookup. Authority and audience are mandatory. The diagnostic GET /api/security/session returns 204 only for a verified identity and otherwise denies access. It returns no identity or tenant data and does not imply organization membership.

People writes remain disabled. No provider is configured in the repository. Signed-token tests, deployment configuration, database privileges, migration parity and resource authorization remain release gates. Do not enable this feature in production until these checks pass.
