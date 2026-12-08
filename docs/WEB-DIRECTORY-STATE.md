# Web directory state

React hooks expose loading, ready (including empty collections), unauthorized, forbidden and error states. Requests are cancelled on unmount or client/tenant/resource changes. Rendered snapshots are scoped to the current client, tenant and resource, preventing stale rows during switching. A future session adapter must replace the client instance on identity changes. These hooks are not yet mounted in the demo or connected to a real identity provider. Browser tests for switching, logout, errors and delayed responses are required before activation.
