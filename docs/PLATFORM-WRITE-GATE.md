# Platform write gate

POST /api/platform/organizations and PUT /api/platform/organizations/{id} are opt-in via Platform:OrganizationWritesEnabled (default false), only with authentication enabled. Explicit create/update permissions remain mandatory. Runtime SQL grants remain read-only; do not enable until least-privilege write design, signed-token HTTP tests, actual runtime login, concurrent revocation/update tests and browser acceptance pass. Update returns 403 for denied or missing organization. No owner provisioned; no production release or paid service authorized by this change.
