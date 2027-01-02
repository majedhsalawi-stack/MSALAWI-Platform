-- Explicit read-only pilot opt-in; do not grant direct SELECT on audit tables.
BEGIN;
REVOKE ALL ON FUNCTION public.read_organization_governance(text,text,uuid,uuid,integer,integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.read_organization_governance(text,text,uuid,uuid,integer,integer) TO msalawi_runtime;
COMMIT;
