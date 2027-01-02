-- OPTIONAL: migration owner only, after runtime-privileges.sql and migration 010.
-- Leave the default API write flag false unless the approved pilot requires writes.
-- The runtime login receives EXECUTE only; direct table mutations remain denied.
BEGIN;
GRANT EXECUTE ON FUNCTION public.create_platform_organization(text,text,uuid,text,text,uuid) TO msalawi_runtime;
GRANT EXECUTE ON FUNCTION public.update_platform_organization(text,text,uuid,text,text,uuid) TO msalawi_runtime;
GRANT EXECUTE ON FUNCTION public.set_platform_organization_status(text,text,uuid,boolean,uuid) TO msalawi_runtime;
COMMIT;
