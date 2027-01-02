-- OPTIONAL after migration 012 and baseline. No direct role, membership, or permission-table writes.
BEGIN;
GRANT EXECUTE ON FUNCTION public.set_platform_organization_manager(text,text,uuid,uuid,boolean,uuid) TO msalawi_runtime;
COMMIT;
