-- Explicit pilot opt-in for the two fixed, scoped profile assignments.
BEGIN;
REVOKE ALL ON FUNCTION public.set_organization_staff_profile(text,text,uuid,uuid,text,boolean,uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.set_organization_staff_profile(text,text,uuid,uuid,text,boolean,uuid) TO msalawi_runtime;
COMMIT;
