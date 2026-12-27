-- OPTIONAL, separate user lifecycle write gate; after migration 011 and baseline privileges.
-- Never grant the offline first-owner bootstrap to the runtime login.
BEGIN;
GRANT EXECUTE ON FUNCTION public.register_platform_user(text,text,uuid,text,uuid) TO msalawi_runtime;
GRANT EXECUTE ON FUNCTION public.set_platform_user_status(text,text,uuid,boolean,uuid) TO msalawi_runtime;
COMMIT;
