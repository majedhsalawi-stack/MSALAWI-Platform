# Session portal

Provider-neutral bilingual shell for loading, anonymous, error and authenticated session states. An authenticated workspace is keyed by session ID and unmounted on logout. The caller must supply a trusted OIDC adapter, stable token callback and a new session ID on identity changes; logout must clear session state immediately. No passwords or tokens are stored by this component. This is not an authentication implementation and is not mounted in the demo entry point. Real OIDC configuration, callback handling, expiry and browser tests remain required.
