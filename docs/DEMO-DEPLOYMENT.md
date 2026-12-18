# Local demo deployment

From the repository root run:

    docker compose -f deployment/docker-compose.demo.yml up --build

Open http://localhost:8088. This is a fictional-data UI preview only, bound to loopback. No API, database or identity provider is exposed by this compose file. The nginx configuration intentionally rejects API requests. Do not use this image configuration for live authentication; a separate HTTPS same-origin gateway is required. Stop with docker compose -f deployment/docker-compose.demo.yml down.

The Docker image build and browser smoke test have not yet been verified. npm dependency lockfile and immutable base image pinning remain release gates.
