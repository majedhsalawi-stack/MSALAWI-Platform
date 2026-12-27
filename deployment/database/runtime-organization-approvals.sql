-- Explicit opt-in after migration 018. No direct request, delegation or audit table access.
BEGIN;
GRANT EXECUTE ON FUNCTION public.read_organization_approvals(text,text,uuid) TO msalawi_runtime;
GRANT EXECUTE ON FUNCTION public.apply_organization_approval(text,text,uuid,text,uuid,integer,jsonb,uuid) TO msalawi_runtime;
COMMIT;
