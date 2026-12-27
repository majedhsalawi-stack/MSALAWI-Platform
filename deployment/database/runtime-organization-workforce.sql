-- Explicit opt-in after migration 017; no raw journal or assignment access.
BEGIN;
GRANT EXECUTE ON FUNCTION public.read_organization_workforce(text,text,uuid) TO msalawi_runtime;
GRANT EXECUTE ON FUNCTION public.apply_organization_workforce(text,text,uuid,uuid,text,integer,text,text,text,text,uuid,uuid,boolean,uuid,boolean,uuid) TO msalawi_runtime;
COMMIT;
