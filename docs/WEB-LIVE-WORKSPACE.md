# Live institutional workspace

A bilingual React component accepts a session-scoped institutional API client. It lists authorized organizations, requires explicit organization selection, and displays unit, job title and position directories with loading, empty, unauthorized, forbidden and error states. Selection is bound to the client instance. No fake fallback records. The component is not mounted until a real authenticated session adapter is configured. It is not a platform administrator portal. Browser and signed-token integration tests remain required.
