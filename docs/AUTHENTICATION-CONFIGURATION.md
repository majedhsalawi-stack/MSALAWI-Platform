# Authentication configuration

InstitutionalAuthentication configures JWT bearer validation against an HTTPS OpenID Connect authority. Configure Authentication:Authority and Authentication:Audience through deployment configuration. The handler validates issuer, audience, signature and expiration; inbound claim mapping is disabled.

The registration extension is not invoked by Program yet. No provider has been selected or configured, and no protected endpoint is enabled. Signed-token integration tests and migration parity are required before activation. The package version follows the existing .NET 10 baseline and must pass dependency audit and be reviewed for security updates before deployment.
