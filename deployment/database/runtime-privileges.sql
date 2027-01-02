-- Run as migration owner after migrations, against the intended database.
-- Provision msalawi_runtime LOGIN and its secret separately.
BEGIN;
REVOKE CREATE ON SCHEMA public FROM PUBLIC;
REVOKE ALL ON TABLE public.people, public.audit_events, public.organizations,
    public.user_accounts, public.organization_memberships, public.tenant_roles,
    public.role_permissions, public.role_assignments FROM PUBLIC, msalawi_runtime;
GRANT USAGE ON SCHEMA public TO msalawi_runtime;
GRANT SELECT, INSERT ON public.people TO msalawi_runtime;
GRANT SELECT, INSERT ON public.audit_events TO msalawi_runtime;
GRANT SELECT ON public.organizations, public.user_accounts,
    public.organization_memberships, public.tenant_roles,
    public.role_permissions, public.role_assignments TO msalawi_runtime;
REVOKE ALL ON TABLE public.organization_units FROM PUBLIC, msalawi_runtime;
GRANT SELECT ON public.organization_units TO msalawi_runtime;
REVOKE ALL ON public.job_titles, public.positions FROM PUBLIC, msalawi_runtime;
GRANT SELECT ON public.job_titles, public.positions TO msalawi_runtime;
REVOKE ALL ON public.platform_permission_grants FROM PUBLIC, msalawi_runtime;
GRANT SELECT ON public.platform_permission_grants TO msalawi_runtime;
REVOKE ALL ON public.platform_audit_events FROM PUBLIC, msalawi_runtime;
REVOKE ALL ON FUNCTION public.create_platform_organization(text,text,uuid,text,text,uuid) FROM PUBLIC, msalawi_runtime;
REVOKE ALL ON FUNCTION public.update_platform_organization(text,text,uuid,text,text,uuid) FROM PUBLIC, msalawi_runtime;
REVOKE ALL ON FUNCTION public.set_platform_organization_status(text,text,uuid,boolean,uuid) FROM PUBLIC, msalawi_runtime;
REVOKE ALL ON TABLE public.platform_user_audit_events FROM PUBLIC, msalawi_runtime;
REVOKE ALL ON FUNCTION public.bootstrap_platform_owner(text,text,uuid,uuid) FROM PUBLIC, msalawi_runtime;
REVOKE ALL ON FUNCTION public.register_platform_user(text,text,uuid,text,uuid) FROM PUBLIC, msalawi_runtime;
REVOKE ALL ON FUNCTION public.set_platform_user_status(text,text,uuid,boolean,uuid) FROM PUBLIC, msalawi_runtime;
REVOKE ALL ON TABLE public.platform_manager_audit_events FROM PUBLIC, msalawi_runtime;
REVOKE ALL ON FUNCTION public.set_platform_organization_manager(text,text,uuid,uuid,boolean,uuid) FROM PUBLIC, msalawi_runtime;
REVOKE ALL ON TABLE public.organization_staff_audit_events FROM PUBLIC, msalawi_runtime;
REVOKE ALL ON FUNCTION public.set_organization_staff(text,text,uuid,uuid,boolean,uuid) FROM PUBLIC, msalawi_runtime;
REVOKE ALL ON TABLE public.organization_profile_audit_events FROM PUBLIC, msalawi_runtime;
REVOKE ALL ON FUNCTION public.set_organization_staff_profile(text,text,uuid,uuid,text,boolean,uuid) FROM PUBLIC, msalawi_runtime;
REVOKE ALL ON FUNCTION public.read_organization_governance(text,text,uuid,uuid,integer,integer) FROM PUBLIC, msalawi_runtime;
REVOKE ALL ON TABLE public.organization_unit_audit_events FROM PUBLIC, msalawi_runtime;
REVOKE ALL ON FUNCTION public.read_organization_unit_management(text,text,uuid) FROM PUBLIC, msalawi_runtime;
REVOKE ALL ON FUNCTION public.apply_organization_unit(text,text,uuid,uuid,integer,uuid,text,text,text,text,boolean,uuid) FROM PUBLIC, msalawi_runtime;
REVOKE ALL ON TABLE public.organization_position_occupancies, public.organization_workforce_audit_events FROM PUBLIC, msalawi_runtime;
REVOKE ALL ON FUNCTION public.read_organization_workforce(text,text,uuid) FROM PUBLIC, msalawi_runtime;
REVOKE ALL ON FUNCTION public.apply_organization_workforce(text,text,uuid,uuid,text,integer,text,text,text,text,uuid,uuid,boolean,uuid,boolean,uuid) FROM PUBLIC, msalawi_runtime;
REVOKE ALL ON TABLE public.organization_approval_policies,public.organization_approval_delegations,
    public.organization_approval_requests,public.organization_approval_audit_events FROM PUBLIC, msalawi_runtime;
REVOKE ALL ON FUNCTION public.read_organization_approvals(text,text,uuid) FROM PUBLIC, msalawi_runtime;
REVOKE ALL ON FUNCTION public.apply_organization_approval(text,text,uuid,text,uuid,integer,jsonb,uuid) FROM PUBLIC, msalawi_runtime;
REVOKE ALL ON FUNCTION public.read_organization_approval_monitoring(text,text,uuid,text,text,text,integer) FROM PUBLIC, msalawi_runtime;
REVOKE ALL ON FUNCTION public.read_organization_executive_summary(text,text,uuid,integer) FROM PUBLIC, msalawi_runtime;
REVOKE ALL ON TABLE public.organization_governance_bodies,public.organization_governance_meetings,
    public.organization_governance_resolutions,public.organization_governance_register_audit FROM PUBLIC, msalawi_runtime;
REVOKE ALL ON FUNCTION public.read_organization_governance_register(text,text,uuid,text,uuid,integer),
    public.apply_organization_governance_register(text,text,uuid,text,uuid,integer,jsonb,uuid) FROM PUBLIC, msalawi_runtime;
REVOKE ALL ON TABLE public.organization_governance_revision_links FROM PUBLIC, msalawi_runtime;
REVOKE ALL ON FUNCTION public.prepare_organization_governance_revision(text,text,uuid,uuid,uuid,uuid) FROM PUBLIC, msalawi_runtime;
REVOKE ALL ON FUNCTION public.apply_organization_governance_revision(text,text,uuid,uuid,uuid,integer,integer,text,jsonb,uuid),
    public.protect_governance_resolution_history() FROM PUBLIC, msalawi_runtime;
COMMIT;
