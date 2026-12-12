# Runtime database privileges

The deployment SQL establishes an initial least-privilege grant set for a separately provisioned msalawi_runtime login. The runtime login must not own tables, inherit privileged roles, have superuser or bypassrls rights, or be a member of the migration owner role. Credentials must be provisioned externally. Apply only after migrations, using the migration owner, in a dedicated application database.

The script revokes public schema creation and table grants, so review existing consumers before applying. It is not executed automatically and has not yet been verified against a restricted runtime login. It does not enforce row-level security; application tenant filters remain necessary. Identity administration writes are intentionally not granted. Audit inserts are allowed but updates/deletes/truncate are not granted. Verify effective privileges, inherited grants and ownership before deployment.
