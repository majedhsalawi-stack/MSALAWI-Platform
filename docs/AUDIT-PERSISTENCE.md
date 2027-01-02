# Audit persistence baseline

People creation now stages a tenant-owned audit event and the person in one relational SaveChanges operation. Audit reads are tenant-filtered; tracked audit updates/deletes and cross-tenant inserts are rejected. Actor resolution fails closed until trusted authentication is implemented.

This is application-level enforcement, not database-level immutability. Raw SQL, bulk operations and privileged database access require separate controls. The People endpoint remains disabled. Before acceptance: create and validate migrations, test atomic rollback and tenant isolation on PostgreSQL, restrict database privileges, and implement authenticated actor resolution. CI build alone does not prove these properties.
