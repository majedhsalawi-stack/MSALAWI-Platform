using Npgsql;

namespace MSALAWI.Application.Tests;

public sealed partial class PostgresPersistenceTests
{
    // Run inside the existing serialized migration test, in a rollback-only
    // synthetic transaction using the migration owner. No test grants the
    // runtime revision function. The existing runtime privilege test denies it.
    private static async Task VerifyGovernanceRevisionPersistence(string connection)
    {
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        await using var transaction = await db.BeginTransactionAsync();
        await using var command = new NpgsqlCommand("""
            DO $test$
            DECLARE
                a uuid:=gen_random_uuid(); b uuid:=gen_random_uuid(); actor uuid:=gen_random_uuid(); nonmanager uuid:=gen_random_uuid();
                unit_a uuid:=gen_random_uuid(); unit_b uuid:=gen_random_uuid(); body uuid:=gen_random_uuid(); meeting uuid:=gen_random_uuid();
                original uuid:=gen_random_uuid(); corrected uuid:=gen_random_uuid(); replacement uuid:=gen_random_uuid(); failed uuid:=gen_random_uuid();
                original_audit uuid:=gen_random_uuid(); manager_role constant uuid:='a0120000-0000-4000-8000-000000000012';
                test_issuer constant text:='synthetic-revision-test';
                meeting_day date:=(clock_timestamp() AT TIME ZONE 'UTC')::date-1;
                payload jsonb; result uuid; view_data jsonb;
            BEGIN
                INSERT INTO public.organizations(id,name_ar,name_en) VALUES(a,'اختبار أ','Revision test A'),(b,'اختبار ب','Revision test B');
                INSERT INTO public.user_accounts(id,issuer,subject) VALUES(actor,test_issuer,actor::text),(nonmanager,test_issuer,nonmanager::text);
                INSERT INTO public.organization_memberships(tenant_id,user_id) VALUES(a,actor),(a,nonmanager);
                INSERT INTO public.tenant_roles(tenant_id,id,name) VALUES(a,manager_role,'Institutional manager (system)');
                INSERT INTO public.role_assignments(tenant_id,user_id,role_id) VALUES(a,actor,manager_role);
                INSERT INTO public.organization_units(tenant_id,id,code,name_ar,name_en,unit_type) VALUES
                    (a,unit_a,'REV-A','اختبار','Revision test','department'),
                    (b,unit_b,'REV-B','اختبار','Revision test','department');

                result:=public.apply_organization_governance_register(test_issuer,actor::text,a,'body',body,NULL,
                    jsonb_build_object('code','REV-BOARD','kind','board','nameAr','مجلس تجريبي','nameEn','Synthetic board'),gen_random_uuid());
                IF result IS DISTINCT FROM body THEN RAISE EXCEPTION 'Synthetic governance body was not created'; END IF;
                result:=public.apply_organization_governance_register(test_issuer,actor::text,a,'meeting',meeting,NULL,
                    jsonb_build_object('code','REV-MEETING','bodyId',body,'date',meeting_day,'title','Synthetic meeting','summary','Synthetic minutes'),gen_random_uuid());
                IF result IS DISTINCT FROM meeting THEN RAISE EXCEPTION 'Synthetic governance meeting was not created'; END IF;

                payload:=jsonb_build_object('code','REV-ORIGINAL','meetingId',meeting,'unitId',unit_a,'date',meeting_day+30,
                    'title','Original synthetic decision','summary','Recorded synthetic decision');
                result:=public.apply_organization_governance_register(test_issuer,actor::text,a,'resolution',original,NULL,payload,original_audit);
                IF result IS DISTINCT FROM original THEN RAISE EXCEPTION 'Synthetic original decision was not recorded'; END IF;
                result:=public.apply_organization_governance_register(test_issuer,actor::text,a,'progress',original,1,
                    jsonb_build_object('progress',50,'note','Synthetic progress'),gen_random_uuid());
                IF result IS DISTINCT FROM original THEN RAISE EXCEPTION 'Synthetic original progress was not recorded'; END IF;

                payload:=payload||jsonb_build_object('code','REV-CORRECTED','title','Corrected synthetic decision',
                    'externalAuthorityReference','EXTERNAL-001','reason','Correct synthetic reference');

                IF public.apply_organization_governance_revision(test_issuer,nonmanager::text,a,
                    original,corrected,1,2,'correction',payload,gen_random_uuid()) IS NOT NULL THEN
                    RAISE EXCEPTION 'Nonmanager was allowed to revise';
                END IF;
                IF public.apply_organization_governance_revision(test_issuer,actor::text,b,
                    original,corrected,1,2,'correction',payload,gen_random_uuid()) IS NOT NULL THEN
                    RAISE EXCEPTION 'Wrong tenant was allowed to revise';
                END IF;
                IF public.apply_organization_governance_revision(test_issuer,actor::text,a,
                    gen_random_uuid(),corrected,1,2,'correction',payload,gen_random_uuid()) IS NOT NULL THEN
                    RAISE EXCEPTION 'Missing predecessor was accepted';
                END IF;
                IF public.apply_organization_governance_revision(test_issuer,actor::text,a,
                    original,corrected,1,2,'correction',payload||jsonb_build_object('meetingId',gen_random_uuid()),gen_random_uuid()) IS NOT NULL THEN
                    RAISE EXCEPTION 'Unknown meeting was accepted';
                END IF;
                BEGIN
                    PERFORM public.apply_organization_governance_revision(test_issuer,actor::text,a,
                        original,corrected,1,2,'correction',payload||jsonb_build_object('unitId',unit_b),gen_random_uuid());
                    RAISE EXCEPTION 'Cross-tenant responsibility was accepted';
                EXCEPTION WHEN check_violation THEN NULL; END;
                BEGIN
                    PERFORM public.apply_organization_governance_revision(test_issuer,actor::text,a,
                        original,corrected,1,2,'correction',payload-'reason',gen_random_uuid());
                    RAISE EXCEPTION 'Missing revision reason was accepted';
                EXCEPTION WHEN invalid_parameter_value THEN NULL; END;
                BEGIN
                    PERFORM public.apply_organization_governance_revision(test_issuer,actor::text,a,
                        original,corrected,1,1,'correction',payload,gen_random_uuid());
                    RAISE EXCEPTION 'Stale original version was accepted';
                EXCEPTION WHEN serialization_failure THEN NULL; END;

                result:=public.apply_organization_governance_revision(test_issuer,actor::text,a,
                    original,corrected,1,2,'correction',payload,gen_random_uuid());
                IF result IS DISTINCT FROM corrected THEN RAISE EXCEPTION 'Correction was not recorded'; END IF;
                IF NOT EXISTS(SELECT 1 FROM public.organization_governance_revision_links WHERE tenant_id=a AND new_resolution_id=corrected
                    AND root_resolution_id=original AND predecessor_id=original AND lineage_version=2 AND predecessor_version=2
                    AND prior_progress=50 AND actor_id=actor AND kind='correction' AND external_authority_reference='EXTERNAL-001'
                    AND reason='Correct synthetic reference')
                    OR NOT EXISTS(SELECT 1 FROM public.organization_governance_resolutions WHERE tenant_id=a AND id=original AND progress=50 AND revision=2)
                    OR NOT EXISTS(SELECT 1 FROM public.organization_governance_resolutions WHERE tenant_id=a AND id=corrected AND progress=0 AND revision=1)
                    OR NOT EXISTS(SELECT 1 FROM public.organization_governance_register_audit WHERE tenant_id=a AND resolution_id=corrected AND action='resolution_recorded')
                THEN RAISE EXCEPTION 'Original history, new record or linked audit did not reconcile'; END IF;

                BEGIN
                    PERFORM public.apply_organization_governance_register(test_issuer,actor::text,a,'progress',original,2,
                        jsonb_build_object('progress',75,'note','Historical record must not change'),gen_random_uuid());
                    RAISE EXCEPTION 'Old register route advanced a superseded record';
                EXCEPTION WHEN serialization_failure THEN NULL; END;
                BEGIN
                    PERFORM public.apply_organization_governance_revision(test_issuer,actor::text,a,
                        original,failed,1,2,'supersession',payload||jsonb_build_object('code','REV-CONFLICT'),gen_random_uuid());
                    RAISE EXCEPTION 'A second successor was accepted';
                EXCEPTION WHEN serialization_failure THEN NULL; END;
                BEGIN
                    UPDATE public.organization_governance_resolutions SET title='Overwritten synthetic content'
                        WHERE tenant_id=a AND id=corrected;
                    RAISE EXCEPTION 'Recorded decision content could be overwritten';
                EXCEPTION WHEN SQLSTATE '55000' THEN NULL; END;
                BEGIN
                    DELETE FROM public.organization_governance_revision_links WHERE tenant_id=a AND new_resolution_id=corrected;
                    RAISE EXCEPTION 'Revision history could be deleted';
                EXCEPTION WHEN SQLSTATE '55000' THEN NULL; END;
                BEGIN
                    DELETE FROM public.organization_governance_resolutions WHERE false;
                    RAISE EXCEPTION 'Decision history allowed a delete statement';
                EXCEPTION WHEN SQLSTATE '55000' THEN NULL; END;

                result:=public.apply_organization_governance_register(test_issuer,actor::text,a,'progress',corrected,1,
                    jsonb_build_object('progress',20,'note','New revision progress'),gen_random_uuid());
                IF result IS DISTINCT FROM corrected THEN RAISE EXCEPTION 'Current revision could not advance'; END IF;
                payload:=payload||jsonb_build_object('code','REV-SUPERSEDING','title','Superseding synthetic decision',
                    'externalAuthorityReference','EXTERNAL-002','reason','Supersede synthetic record');
                BEGIN
                    PERFORM public.apply_organization_governance_revision(test_issuer,actor::text,a,
                        corrected,failed,2,2,'supersession',payload,original_audit);
                    RAISE EXCEPTION 'Duplicate audit event was accepted';
                EXCEPTION WHEN unique_violation THEN NULL; END;
                IF EXISTS(SELECT 1 FROM public.organization_governance_resolutions WHERE tenant_id=a AND id=failed)
                    OR EXISTS(SELECT 1 FROM public.organization_governance_revision_links WHERE tenant_id=a AND new_resolution_id=failed)
                THEN RAISE EXCEPTION 'Failed revision left a partial record'; END IF;

                result:=public.apply_organization_governance_revision(test_issuer,actor::text,a,
                    corrected,replacement,2,2,'supersession',payload,gen_random_uuid());
                IF result IS DISTINCT FROM replacement THEN RAISE EXCEPTION 'Second revision was not recorded'; END IF;
                IF (SELECT count(*) FROM public.organization_governance_revision_links WHERE tenant_id=a AND root_resolution_id=original)<>2
                    OR NOT EXISTS(SELECT 1 FROM public.organization_governance_revision_links WHERE tenant_id=a AND root_resolution_id=original
                        AND predecessor_id=corrected AND new_resolution_id=replacement AND lineage_version=3 AND predecessor_version=2 AND prior_progress=20 AND kind='supersession')
                    OR NOT EXISTS(SELECT 1 FROM public.organization_governance_resolutions WHERE tenant_id=a AND id=replacement AND revision=1 AND progress=0)
                    OR NOT EXISTS(SELECT 1 FROM public.organization_governance_register_audit WHERE tenant_id=a AND resolution_id=replacement AND action='resolution_recorded')
                THEN RAISE EXCEPTION 'Superseding lineage or journal did not reconcile'; END IF;

                view_data:=public.read_organization_governance_register(test_issuer,actor::text,a,'lineage',corrected,0);
                IF (view_data->>'total')::int IS DISTINCT FROM 3
                    OR (view_data->'rows'->0->>'id')::uuid IS DISTINCT FROM original
                    OR (view_data->'rows'->1->>'id')::uuid IS DISTINCT FROM corrected
                    OR (view_data->'rows'->2->>'id')::uuid IS DISTINCT FROM replacement
                    OR (view_data->'rows'->0->>'is_current')::boolean IS DISTINCT FROM false
                    OR (view_data->'rows'->1->>'is_current')::boolean IS DISTINCT FROM false
                    OR (view_data->'rows'->2->>'is_current')::boolean IS DISTINCT FROM true
                    OR (view_data->'rows'->0->>'overdue')::boolean IS DISTINCT FROM false
                    OR (view_data->'rows'->2->>'lineage_version')::int IS DISTINCT FROM 3
                    OR (view_data->'rows'->2->>'progress')::int IS DISTINCT FROM 0
                    OR (view_data->'rows'->2->>'predecessor_id')::uuid IS DISTINCT FROM corrected
                    OR (view_data->'rows'->0->>'successor_id')::uuid IS DISTINCT FROM corrected
                    OR view_data->'rows'->2->>'external_authority_reference' IS DISTINCT FROM 'EXTERNAL-002'
                    OR view_data->'rows'->2->>'reason' IS DISTINCT FROM 'Supersede synthetic record'
                    OR (view_data->'rows'->2) ? 'actor_id'
                    OR public.read_organization_governance_register(test_issuer,actor::text,a,'lineage',original,0) IS DISTINCT FROM view_data
                    OR public.read_organization_governance_register(test_issuer,actor::text,a,'lineage',replacement,0) IS DISTINCT FROM view_data
                    OR (public.read_organization_governance_register(test_issuer,actor::text,a,'lineage',original,25)->'rows') IS DISTINCT FROM '[]'::jsonb
                    OR public.read_organization_governance_register(test_issuer,actor::text,b,'lineage',original,0) IS NOT NULL
                    OR public.read_organization_governance_register(test_issuer,nonmanager::text,a,'lineage',original,0) IS NOT NULL
                    OR public.read_organization_governance_register(test_issuer,actor::text,a,'lineage',gen_random_uuid(),0) IS NOT NULL
                THEN RAISE EXCEPTION 'Revision lineage read model or isolation differs'; END IF;
                view_data:=public.read_organization_governance_register(test_issuer,actor::text,a,'resolutions',meeting,0);
                IF (view_data->>'total')::int IS DISTINCT FROM 3
                    OR (SELECT count(*) FROM jsonb_array_elements(view_data->'rows') r WHERE (r->>'is_current')::boolean)<>1
                THEN RAISE EXCEPTION 'Resolution list failed to identify one current record'; END IF;

                UPDATE public.role_assignments SET active=false WHERE tenant_id=a AND user_id=actor AND role_id=manager_role;
                IF public.read_organization_governance_register(test_issuer,actor::text,a,'lineage',original,0) IS NOT NULL THEN
                    RAISE EXCEPTION 'Revoked manager retained lineage read access';
                END IF;
                IF public.apply_organization_governance_revision(test_issuer,actor::text,a,
                    replacement,failed,3,1,'correction',payload||jsonb_build_object('code','REV-REVOKED'),gen_random_uuid()) IS NOT NULL THEN
                    RAISE EXCEPTION 'Revoked manager was allowed to revise';
                END IF;
            END;
            $test$;
            """, db, transaction);
        await command.ExecuteNonQueryAsync();
        await transaction.RollbackAsync();
    }
}
