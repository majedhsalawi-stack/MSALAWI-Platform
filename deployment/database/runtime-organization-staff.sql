-- OPTIONAL: local staff delegation in a deliberately enabled pilot only.
BEGIN;
REVOKE ALL ON FUNCTION public.set_organization_staff(text,text,uuid,uuid,boolean,uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.set_organization_staff(text,text,uuid,uuid,boolean,uuid) TO msalawi_runtime;
COMMIT;
