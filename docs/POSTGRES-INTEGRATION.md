# PostgreSQL integration verification

CI now provisions a disposable PostgreSQL 17 service and runs a persistence test covering a fresh context read, cross-tenant read/write rejection, audit provenance and tracked audit deletion rejection. The test uses EnsureCreated only for the disposable test database; it does not validate migrations or database-level security. Local execution without MSALAWI_TEST_POSTGRES returns without exercising the database. CI requires the connection. Do not point this test at production.

Remaining: versioned migrations, atomic rollback test, database privileges and authenticated tenant/actor resolution. The People API remains disabled.
