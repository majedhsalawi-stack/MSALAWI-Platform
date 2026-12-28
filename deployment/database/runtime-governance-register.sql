-- Explicit governance register pilot grant. Do not grant direct table access.
BEGIN;
GRANT EXECUTE ON FUNCTION public.read_organization_governance_register(text,text,uuid,text,uuid,integer) TO msalawi_runtime;
GRANT EXECUTE ON FUNCTION public.apply_organization_governance_register(text,text,uuid,text,uuid,integer,jsonb,uuid) TO msalawi_runtime;
COMMIT;
