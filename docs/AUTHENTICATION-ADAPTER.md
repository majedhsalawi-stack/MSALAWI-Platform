# HTTP verified identity adapter

The HTTP adapter accepts issuer and subject only from a successful authentication ticket issued by the designated InstitutionalBearer scheme. Missing tickets, other schemes, unauthenticated principals and ambiguous claims are denied. It does not read identity headers or request payloads.

The adapter is intentionally not registered yet. The bearer handler must validate signature, issuer, audience and lifetime, disable inbound claim mapping, and use the designated scheme as the default authentication scheme so the middleware populates the authentication result feature. Provider configuration and real signed-token integration tests remain required. No endpoint is enabled.
