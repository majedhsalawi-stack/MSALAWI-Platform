# Verified permission service

The application service bridges the verified identity context to the live permission lookup. It rejects absent or incomplete identities, empty tenants and empty permission codes before querying storage. It does not accept an identity as a method argument from the caller.

This is not authentication: the identity context still requires an adapter backed by validated authentication middleware. No API endpoints are enabled. The service is not yet registered in production dependency injection. Resource-level authorization, audit provenance, database privileges and migration parity remain open gates.
