-- Opt-in only after migration 016. Never grant direct unit or journal writes.
BEGIN;
GRANT EXECUTE ON FUNCTION public.read_organization_unit_management(text,text,uuid) TO msalawi_runtime;
GRANT EXECUTE ON FUNCTION public.apply_organization_unit(text,text,uuid,uuid,integer,uuid,text,text,text,text,boolean,uuid) TO msalawi_runtime;
COMMIT;
