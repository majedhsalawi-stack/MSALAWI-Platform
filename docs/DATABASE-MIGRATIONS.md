# Institutional database migrations

The first explicit EF Core migration creates people and audit_events with tenant composite primary keys and tenant indexes. The PostgreSQL integration test applies the migration and checks its history before exercising persistence.

The migration is hand-authored. A generated model snapshot and migration/model parity verification are still required. PendingModelChangesWarning is ignored only in the disposable integration test until that gate is complete. Do not use this exception in production. No automatic startup migration is enabled. The down migration drops tables and is destructive; do not run it against live data.

Before deployment: generate the snapshot with compatible EF tooling, verify upgrade and rollback on disposable databases, establish separate migration/runtime roles, and complete authenticated tenancy and audit protection.
