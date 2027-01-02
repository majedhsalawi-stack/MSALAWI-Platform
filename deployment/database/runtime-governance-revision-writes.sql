-- Independently reviewed opt-in candidate; use ONLY in disposable synthetic
-- tests until a future gated HTTP route, threat model, and release review exist.
-- Never add this script to the default pilot provisioner or production bootstrap.
BEGIN;
GRANT EXECUTE ON FUNCTION public.prepare_organization_governance_revision(text,text,uuid,uuid,uuid,uuid) TO msalawi_runtime;
GRANT EXECUTE ON FUNCTION public.apply_organization_governance_revision(text,text,uuid,uuid,uuid,integer,integer,text,jsonb,uuid) TO msalawi_runtime;
COMMIT;
