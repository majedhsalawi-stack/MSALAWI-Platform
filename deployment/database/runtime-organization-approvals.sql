-- Explicit opt-in after migrations 019 and 020. No direct request, delegation or audit table access.
BEGIN;
GRANT EXECUTE ON FUNCTION public.read_organization_approvals(text,text,uuid) TO msalawi_runtime;
GRANT EXECUTE ON FUNCTION public.apply_organization_approval(text,text,uuid,text,uuid,integer,jsonb,uuid) TO msalawi_runtime;
GRANT EXECUTE ON FUNCTION public.read_organization_approval_monitoring(text,text,uuid,text,text,text,integer) TO msalawi_runtime;
GRANT EXECUTE ON FUNCTION public.read_organization_executive_summary(text,text,uuid,integer) TO msalawi_runtime;
COMMIT;
