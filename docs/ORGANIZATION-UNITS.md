# Organization units

A tenant-scoped hierarchy supports branches, departments, divisions and other configurable unit types, with bilingual names and tenant-unique codes. The composite parent foreign key rejects cross-tenant relationships and the check constraint rejects self-parenting.

Longer hierarchy cycles must be prevented by a transactional hierarchy mutation service before enabling writes. Unit types are not yet managed reference data. No CRUD endpoint is enabled. The SQL-only migration is independently tested and does not alter the EF model snapshot. Runtime read grants are explicit; write grants remain withheld.
