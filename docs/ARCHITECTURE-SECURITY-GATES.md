# Architecture and local deployment security gates

- The existing Architecture.Tests project now checks declared and compiled dependencies, prohibits database and web dependencies in the shared/domain/application layers, and inspects the actual API route metadata in all four combinations of authentication and platform-write flags.
- In every mode health remains public and the People API returns 503. An unregistered endpoint or unreviewed HTTP method fails the allowlist. Any enabled institutional API route must require authorization and rejects anonymous requests.
- The scoped actor and tenant placeholders remain fail-closed. No route value or request alone confers tenant authority.
- CI independently requires discovery and execution of at least seven architecture test cases. A zero-test run must not be treated as a pass.
- Legacy development Compose publishes its database and API ports only on 127.0.0.1; CI verifies the resolved Compose configuration. Never use the development credentials for real data.
- The API now requires an explicit, nonblank database connection. There is no default database credential in the general appsettings. Authentication and organization writes default to false.

These are automated safeguards and synthetic-data tests, not production certification. Architecture tests do not replace threat modeling, external OIDC/browser login, least-privilege write design, concurrent revocation tests, and database tenant-isolation review. No real owner, live pilot, domain or paid service is provisioned.
