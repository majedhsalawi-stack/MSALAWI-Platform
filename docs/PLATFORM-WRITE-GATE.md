# Platform write gate

POST /api/platform/organizations and PUT /api/platform/organizations/{id} are opt-in via Platform:OrganizationWritesEnabled (default false), only with authentication enabled. Explicit create/update permissions remain mandatory. Runtime SQL grants remain read-only; do not enable until least-privilege write design, signed-token HTTP tests, actual runtime login, concurrent revocation/update tests and browser acceptance pass. Update returns 403 for denied or missing organization. No owner provisioned; no production release or paid service authorized by this change.

## Automated authenticated HTTP gate

The Application.Tests suite includes a synthetic RSA-signed token test through the real API request pipeline and a disposable restricted PostgreSQL login using the deployment privilege script. Only the test discovery metadata is substituted; real signature, issuer, audience, lifetime and subject checks remain active. It also exercises tenant isolation, live grant revocation, suspension, and disabled organization-write routes even with a signed token and explicit write grants. This is not evidence of a configured external identity provider or browser login; all remaining gates still apply.
