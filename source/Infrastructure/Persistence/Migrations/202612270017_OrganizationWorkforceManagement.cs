using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MSALAWI.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MsalawiDbContext))]
[Migration("20261227001700_OrganizationWorkforceManagement")]
public sealed class OrganizationWorkforceManagement : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE public.job_titles ADD COLUMN grade varchar(40), ADD COLUMN revision integer NOT NULL DEFAULT 1 CHECK(revision>0);
            ALTER TABLE public.positions ADD COLUMN revision integer NOT NULL DEFAULT 1 CHECK(revision>0);

            -- Keep assignment identifiers outside the public read directories.
            CREATE TABLE public.organization_position_occupancies (
                tenant_id uuid NOT NULL,
                position_id uuid NOT NULL,
                assignee_id uuid NOT NULL,
                PRIMARY KEY(tenant_id,position_id),
                FOREIGN KEY(tenant_id,position_id) REFERENCES public.positions(tenant_id,id),
                FOREIGN KEY(tenant_id,assignee_id) REFERENCES public.organization_memberships(tenant_id,user_id)
            );
            REVOKE ALL ON TABLE public.organization_position_occupancies FROM PUBLIC;
            CREATE TABLE public.organization_workforce_audit_events (
                id uuid PRIMARY KEY, tenant_id uuid NOT NULL,
                title_id uuid, position_id uuid,
                actor_id uuid NOT NULL REFERENCES public.user_accounts(id),
                occurred_at timestamptz NOT NULL,
                action text NOT NULL CHECK(action IN ('created','updated','assigned','released')),
                before_state jsonb, after_state jsonb NOT NULL,
                CHECK((title_id IS NULL)<>(position_id IS NULL)),
                CHECK((action='created')=(before_state IS NULL)),
                CHECK(action NOT IN ('assigned','released') OR position_id IS NOT NULL),
                FOREIGN KEY(tenant_id,title_id) REFERENCES public.job_titles(tenant_id,id),
                FOREIGN KEY(tenant_id,position_id) REFERENCES public.positions(tenant_id,id)
            );
            CREATE INDEX ix_workforce_audit_tenant ON public.organization_workforce_audit_events(tenant_id,occurred_at DESC,id DESC);
            CREATE TRIGGER organization_workforce_audit_immutable BEFORE UPDATE OR DELETE OR TRUNCATE
                ON public.organization_workforce_audit_events FOR EACH STATEMENT EXECUTE FUNCTION public.reject_audit_mutation();
            REVOKE ALL ON TABLE public.organization_workforce_audit_events FROM PUBLIC;

            CREATE FUNCTION public.advance_job_revision() RETURNS trigger LANGUAGE plpgsql
            SET search_path=pg_catalog,pg_temp AS $job_revision$
            BEGIN
                IF (NEW.tenant_id,NEW.id) IS DISTINCT FROM (OLD.tenant_id,OLD.id) THEN
                    RAISE EXCEPTION 'Immutable job identity' USING ERRCODE='23514';
                END IF;
                NEW.revision:=OLD.revision;
                IF (NEW.code,NEW.name_ar,NEW.name_en,NEW.grade,NEW.active) IS DISTINCT FROM
                    (OLD.code,OLD.name_ar,OLD.name_en,OLD.grade,OLD.active) THEN NEW.revision:=OLD.revision+1; END IF;
                RETURN NEW;
            END;
            $job_revision$;
            CREATE TRIGGER advance_job_revision BEFORE UPDATE ON public.job_titles
                FOR EACH ROW EXECUTE FUNCTION public.advance_job_revision();

            CREATE FUNCTION public.advance_position_revision() RETURNS trigger LANGUAGE plpgsql
            SET search_path=pg_catalog,pg_temp AS $position_revision$
            BEGIN
                IF (NEW.tenant_id,NEW.id) IS DISTINCT FROM (OLD.tenant_id,OLD.id) THEN
                    RAISE EXCEPTION 'Immutable position identity' USING ERRCODE='23514';
                END IF;
                IF (NEW.code,NEW.unit_id,NEW.job_title_id,NEW.active) IS DISTINCT FROM
                    (OLD.code,OLD.unit_id,OLD.job_title_id,OLD.active) OR NEW.revision=OLD.revision+1
                    THEN NEW.revision:=OLD.revision+1; ELSE NEW.revision:=OLD.revision; END IF;
                RETURN NEW;
            END;
            $position_revision$;
            CREATE TRIGGER advance_position_revision BEFORE UPDATE ON public.positions
                FOR EACH ROW EXECUTE FUNCTION public.advance_position_revision();

            CREATE FUNCTION public.workforce_visible_user(p_issuer text,p_user uuid)
            RETURNS uuid LANGUAGE sql STABLE SET search_path=pg_catalog,pg_temp AS $visible$
                SELECT u.id FROM public.user_accounts u WHERE u.id=p_user AND u.issuer=p_issuer AND NOT u.platform_protected
                    AND NOT EXISTS(SELECT 1 FROM public.platform_permission_grants g WHERE g.user_id=u.id);
            $visible$;
            CREATE FUNCTION public.workforce_candidate(p_issuer text,p_tenant uuid,p_user uuid)
            RETURNS boolean LANGUAGE sql STABLE SET search_path=pg_catalog,pg_temp AS $candidate$
                SELECT EXISTS(SELECT 1 FROM public.user_accounts u
                    JOIN public.organization_memberships m ON m.tenant_id=p_tenant AND m.user_id=u.id AND m.active
                    WHERE u.id=p_user AND NOT u.suspended AND public.workforce_visible_user(p_issuer,u.id) IS NOT NULL
                    AND EXISTS(SELECT 1 FROM public.role_assignments a WHERE a.tenant_id=p_tenant AND a.user_id=u.id AND a.active
                        AND a.role_id IN ('a0120000-0000-4000-8000-000000000012','a0130000-0000-4000-8000-000000000013',
                            'a0140000-0000-4000-8000-000000000014','b0140000-0000-4000-8000-000000000014')));
            $candidate$;
            CREATE FUNCTION public.workforce_title_snapshot(p_title public.job_titles)
            RETURNS jsonb LANGUAGE sql IMMUTABLE SET search_path=pg_catalog,pg_temp AS $title$
                SELECT jsonb_build_object('id',(p_title).id,'code',(p_title).code,'nameAr',(p_title).name_ar,
                    'nameEn',(p_title).name_en,'grade',(p_title).grade,'active',(p_title).active,'revision',(p_title).revision);
            $title$;
            CREATE FUNCTION public.workforce_position_snapshot(p_pos public.positions,p_user uuid)
            RETURNS jsonb LANGUAGE sql IMMUTABLE SET search_path=pg_catalog,pg_temp AS $position$
                SELECT jsonb_build_object('id',(p_pos).id,'code',(p_pos).code,'unitId',(p_pos).unit_id,
                    'jobTitleId',(p_pos).job_title_id,'active',(p_pos).active,'revision',(p_pos).revision,
                    'assigned',p_user IS NOT NULL,'assigneeId',p_user);
            $position$;
            CREATE FUNCTION public.workforce_redact_snapshot(p_issuer text,p_snapshot jsonb)
            RETURNS jsonb LANGUAGE sql STABLE SET search_path=pg_catalog,pg_temp AS $redact$
                SELECT CASE WHEN p_snapshot ? 'assigneeId' AND p_snapshot->>'assigneeId' IS NOT NULL
                    AND public.workforce_visible_user(p_issuer,(p_snapshot->>'assigneeId')::uuid) IS NULL
                    THEN jsonb_set(p_snapshot,'{assigneeId}','null'::jsonb) ELSE p_snapshot END;
            $redact$;
            REVOKE ALL ON FUNCTION public.workforce_visible_user(text,uuid),
                public.workforce_candidate(text,uuid,uuid),public.workforce_title_snapshot(public.job_titles),
                public.workforce_position_snapshot(public.positions,uuid),public.workforce_redact_snapshot(text,jsonb) FROM PUBLIC;

            CREATE FUNCTION public.read_organization_workforce(p_issuer text,p_subject text,p_tenant uuid)
            RETURNS jsonb LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $read$
                WITH actor AS MATERIALIZED (
                    SELECT u.id FROM public.user_accounts u
                    JOIN public.organizations o ON o.id=p_tenant AND o.active
                    JOIN public.organization_memberships m ON m.tenant_id=o.id AND m.user_id=u.id AND m.active
                    JOIN public.role_assignments a ON a.tenant_id=m.tenant_id AND a.user_id=u.id
                        AND a.role_id='a0120000-0000-4000-8000-000000000012' AND a.active
                    WHERE u.issuer=p_issuer AND u.subject=p_subject AND NOT u.suspended AND NOT u.platform_protected
                        AND NOT EXISTS(SELECT 1 FROM public.platform_permission_grants g WHERE g.user_id=u.id)
                ), candidates AS MATERIALIZED (
                    SELECT u.id,u.subject FROM public.organization_memberships m
                    JOIN public.user_accounts u ON u.id=m.user_id
                    WHERE m.tenant_id=p_tenant AND public.workforce_candidate(p_issuer,p_tenant,u.id)
                ), candidate_page AS (SELECT * FROM candidates ORDER BY id LIMIT 100),
                recent AS (
                    SELECT * FROM public.organization_workforce_audit_events WHERE tenant_id=p_tenant
                    ORDER BY occurred_at DESC,id DESC LIMIT 25
                )
                SELECT jsonb_build_object('snapshotAt',statement_timestamp(),'eventLimit',25,'candidateLimit',100,
                    'candidateTotal',(SELECT count(*) FROM candidates),
                    'candidates',COALESCE((SELECT jsonb_agg(jsonb_build_object('userId',id,'subject',subject) ORDER BY id)
                        FROM candidate_page),'[]'::jsonb),
                    'units',COALESCE((SELECT jsonb_agg(jsonb_build_object('id',id,'code',code,'nameAr',name_ar,'nameEn',name_en,
                        'active',active) ORDER BY code,id) FROM public.organization_units WHERE tenant_id=p_tenant),'[]'::jsonb),
                    'titles',COALESCE((SELECT jsonb_agg(public.workforce_title_snapshot(t) ORDER BY t.code,t.id)
                        FROM public.job_titles t WHERE t.tenant_id=p_tenant),'[]'::jsonb),
                    'positions',COALESCE((SELECT jsonb_agg(public.workforce_redact_snapshot(p_issuer,
                        public.workforce_position_snapshot(p,x.assignee_id)) || jsonb_build_object('occupancy',
                            CASE WHEN NOT p.active AND x.assignee_id IS NULL THEN 'inactive'
                                WHEN NOT EXISTS(SELECT 1 FROM public.organization_units u WHERE u.tenant_id=p.tenant_id AND u.id=p.unit_id AND u.active)
                                    OR NOT EXISTS(SELECT 1 FROM public.job_titles t WHERE t.tenant_id=p.tenant_id AND t.id=p.job_title_id AND t.active) THEN 'review'
                                WHEN x.assignee_id IS NULL THEN 'vacant'
                                WHEN p.active AND public.workforce_candidate(p_issuer,p_tenant,x.assignee_id) THEN 'occupied'
                                ELSE 'review' END) ORDER BY p.code,p.id)
                        FROM public.positions p LEFT JOIN public.organization_position_occupancies x
                            ON x.tenant_id=p.tenant_id AND x.position_id=p.id WHERE p.tenant_id=p_tenant),'[]'::jsonb),
                    'events',COALESCE((SELECT jsonb_agg(jsonb_build_object('id',e.id,'entity',CASE WHEN e.title_id IS NULL THEN 'position' ELSE 'title' END,
                        'entityId',COALESCE(e.title_id,e.position_id),'actorId',public.workforce_visible_user(p_issuer,e.actor_id),
                        'action',e.action,'occurredAt',e.occurred_at,'before',public.workforce_redact_snapshot(p_issuer,e.before_state),
                        'after',public.workforce_redact_snapshot(p_issuer,e.after_state)) ORDER BY e.occurred_at DESC,e.id DESC)
                        FROM recent e),'[]'::jsonb)) FROM actor;
            $read$;
            REVOKE ALL ON FUNCTION public.read_organization_workforce(text,text,uuid) FROM PUBLIC;

            -- One controlled mutation boundary; the API chooses the operation, not an arbitrary SQL command.
            CREATE FUNCTION public.apply_organization_workforce(p_issuer text,p_subject text,p_tenant uuid,p_id uuid,
                p_kind text,p_expected integer,p_code text,p_ar text,p_en text,p_grade text,p_unit uuid,p_title uuid,
                p_active boolean,p_assignee uuid,p_assign boolean,p_audit uuid)
            RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $apply$
            DECLARE v_actor uuid; v_old_title public.job_titles%ROWTYPE; v_new_title public.job_titles%ROWTYPE;
                v_old_pos public.positions%ROWTYPE; v_new_pos public.positions%ROWTYPE;
                v_assignee uuid; v_before jsonb; v_after jsonb; v_action text;
                v_code text:=upper(btrim(p_code) COLLATE "C"); v_ar text:=btrim(p_ar); v_en text:=btrim(p_en);
                v_grade text:=NULLIF(btrim(p_grade),'');
            BEGIN
                IF p_tenant IS NULL OR p_id IS NULL OR p_id='00000000-0000-0000-0000-000000000000'
                    OR p_audit IS NULL OR p_kind IS NULL OR p_kind NOT IN ('title','position','assignment')
                    OR p_expected<1 THEN RAISE EXCEPTION 'Invalid workforce request' USING ERRCODE='22023'; END IF;
                IF p_kind='assignment' THEN
                    IF p_expected IS NULL OR p_assign IS NULL OR p_assign<>(p_assignee IS NOT NULL)
                        OR p_assignee='00000000-0000-0000-0000-000000000000' THEN
                        RAISE EXCEPTION 'Invalid assignment' USING ERRCODE='22023';
                    END IF;
                ELSIF p_active IS NULL OR v_code IS NULL OR v_code !~ '^[A-Z0-9][A-Z0-9._-]{0,79}$'
                    OR (p_expected IS NULL AND NOT p_active)
                    OR (p_kind='title' AND (v_ar IS NULL OR length(v_ar) NOT BETWEEN 1 AND 250 OR v_en IS NULL
                        OR length(v_en) NOT BETWEEN 1 AND 250 OR length(v_grade)>40))
                    OR (p_kind='position' AND (p_unit IS NULL OR p_title IS NULL)) THEN
                    RAISE EXCEPTION 'Invalid workforce fields' USING ERRCODE='22023';
                END IF;
                SELECT id INTO v_actor FROM public.user_accounts WHERE issuer=p_issuer AND subject=p_subject;
                IF NOT FOUND THEN RETURN NULL; END IF;
                PERFORM pg_advisory_xact_lock(hashtextextended(p_tenant::text,0));
                PERFORM 1 FROM public.organizations WHERE id=p_tenant AND active FOR UPDATE;
                IF NOT FOUND THEN RETURN NULL; END IF;
                -- Shared order with staff delegation; it also serializes account suspension.
                PERFORM id FROM public.user_accounts WHERE id=v_actor OR id=p_assignee ORDER BY id FOR UPDATE;
                PERFORM 1 FROM public.user_accounts u
                    JOIN public.organization_memberships m ON m.tenant_id=p_tenant AND m.user_id=u.id AND m.active
                    JOIN public.role_assignments a ON a.tenant_id=m.tenant_id AND a.user_id=u.id
                        AND a.role_id='a0120000-0000-4000-8000-000000000012' AND a.active
                    WHERE u.id=v_actor AND NOT u.suspended AND public.workforce_visible_user(p_issuer,u.id) IS NOT NULL
                        AND u.subject=p_subject FOR SHARE OF m,a;
                IF NOT FOUND THEN RETURN NULL; END IF;
                v_action:=CASE WHEN p_expected IS NULL THEN 'created' ELSE 'updated' END;
                IF p_kind='title' THEN
                    IF p_expected IS NOT NULL THEN
                        SELECT * INTO v_old_title FROM public.job_titles WHERE tenant_id=p_tenant AND id=p_id FOR UPDATE;
                        IF NOT FOUND THEN RETURN NULL; END IF;
                        IF v_old_title.revision<>p_expected THEN RAISE EXCEPTION 'Stale workforce revision' USING ERRCODE='40001'; END IF;
                        IF (v_old_title.code,v_old_title.name_ar,v_old_title.name_en,v_old_title.grade,v_old_title.active)
                            IS NOT DISTINCT FROM (v_code,v_ar,v_en,v_grade,p_active) THEN RETURN p_id; END IF;
                        v_before:=public.workforce_title_snapshot(v_old_title);
                    END IF;
                    IF EXISTS(SELECT 1 FROM public.job_titles WHERE tenant_id=p_tenant AND id<>p_id AND upper(code COLLATE "C")=v_code) THEN
                        RAISE EXCEPTION 'Duplicate job title code' USING ERRCODE='23505';
                    END IF;
                    IF NOT p_active AND EXISTS(SELECT 1 FROM public.positions WHERE tenant_id=p_tenant AND job_title_id=p_id AND active) THEN
                        RAISE EXCEPTION 'Active positions use title' USING ERRCODE='23514';
                    END IF;
                    IF p_expected IS NULL THEN
                        INSERT INTO public.job_titles(tenant_id,id,code,name_ar,name_en,grade,active)
                            VALUES(p_tenant,p_id,v_code,v_ar,v_en,v_grade,p_active) RETURNING * INTO v_new_title;
                    ELSE
                        UPDATE public.job_titles SET code=v_code,name_ar=v_ar,name_en=v_en,grade=v_grade,active=p_active
                            WHERE tenant_id=p_tenant AND id=p_id RETURNING * INTO v_new_title;
                    END IF;
                    v_after:=public.workforce_title_snapshot(v_new_title);
                ELSE
                    IF p_expected IS NOT NULL THEN
                        SELECT * INTO v_old_pos FROM public.positions WHERE tenant_id=p_tenant AND id=p_id FOR UPDATE;
                        IF NOT FOUND THEN RETURN NULL; END IF;
                        IF v_old_pos.revision<>p_expected THEN RAISE EXCEPTION 'Stale workforce revision' USING ERRCODE='40001'; END IF;
                        SELECT assignee_id INTO v_assignee FROM public.organization_position_occupancies
                            WHERE tenant_id=p_tenant AND position_id=p_id FOR UPDATE;
                        v_before:=public.workforce_position_snapshot(v_old_pos,v_assignee);
                    END IF;
                    IF p_kind='assignment' THEN
                        IF p_assign THEN
                            IF NOT v_old_pos.active OR NOT EXISTS(SELECT 1 FROM public.organization_units
                                WHERE tenant_id=p_tenant AND id=v_old_pos.unit_id AND active)
                                OR NOT EXISTS(SELECT 1 FROM public.job_titles WHERE tenant_id=p_tenant AND id=v_old_pos.job_title_id AND active)
                                OR EXISTS(WITH RECURSIVE ancestors(id,parent_id,active) AS (
                                    SELECT id,parent_id,active FROM public.organization_units WHERE tenant_id=p_tenant AND id=v_old_pos.unit_id
                                    UNION SELECT u.id,u.parent_id,u.active FROM public.organization_units u JOIN ancestors a ON u.id=a.parent_id
                                    WHERE u.tenant_id=p_tenant) SELECT 1 FROM ancestors WHERE NOT active)
                                THEN RAISE EXCEPTION 'Inactive position dependencies' USING ERRCODE='23514'; END IF;
                            -- A target must still be a live, local member with an institutional role.
                            PERFORM 1 FROM public.organization_memberships WHERE tenant_id=p_tenant AND user_id=p_assignee AND active FOR SHARE;
                            IF NOT FOUND OR NOT public.workforce_candidate(p_issuer,p_tenant,p_assignee) THEN RETURN NULL; END IF;
                            IF v_assignee=p_assignee THEN RETURN p_id; END IF;
                            IF v_assignee IS NOT NULL THEN RAISE EXCEPTION 'Release current assignment first' USING ERRCODE='23514'; END IF;
                            INSERT INTO public.organization_position_occupancies(tenant_id,position_id,assignee_id)
                                VALUES(p_tenant,p_id,p_assignee);
                            v_assignee:=p_assignee; v_action:='assigned';
                        ELSE
                            IF v_assignee IS NULL THEN RETURN p_id; END IF;
                            DELETE FROM public.organization_position_occupancies WHERE tenant_id=p_tenant AND position_id=p_id;
                            v_assignee:=NULL; v_action:='released';
                        END IF;
                        UPDATE public.positions SET revision=revision+1 WHERE tenant_id=p_tenant AND id=p_id RETURNING * INTO v_new_pos;
                    ELSE
                        IF p_expected IS NOT NULL AND (v_old_pos.code,v_old_pos.unit_id,v_old_pos.job_title_id,v_old_pos.active)
                            IS NOT DISTINCT FROM (v_code,p_unit,p_title,p_active) THEN RETURN p_id; END IF;
                        IF EXISTS(SELECT 1 FROM public.positions WHERE tenant_id=p_tenant AND id<>p_id AND upper(code COLLATE "C")=v_code) THEN
                            RAISE EXCEPTION 'Duplicate position code' USING ERRCODE='23505';
                        END IF;
                        IF NOT EXISTS(SELECT 1 FROM public.organization_units WHERE tenant_id=p_tenant AND id=p_unit AND (NOT p_active OR active))
                            OR NOT EXISTS(SELECT 1 FROM public.job_titles WHERE tenant_id=p_tenant AND id=p_title AND (NOT p_active OR active))
                            OR (v_assignee IS NOT NULL AND (NOT p_active OR v_old_pos.unit_id<>p_unit OR v_old_pos.job_title_id<>p_title)) THEN
                            RAISE EXCEPTION 'Invalid position dependencies or occupied position' USING ERRCODE='23514';
                        END IF;
                        IF p_active AND EXISTS(WITH RECURSIVE ancestors(id,parent_id,active) AS (
                            SELECT id,parent_id,active FROM public.organization_units WHERE tenant_id=p_tenant AND id=p_unit
                            UNION SELECT u.id,u.parent_id,u.active FROM public.organization_units u JOIN ancestors a ON u.id=a.parent_id
                                WHERE u.tenant_id=p_tenant) SELECT 1 FROM ancestors WHERE NOT active) THEN
                            RAISE EXCEPTION 'Inactive ancestor' USING ERRCODE='23514';
                        END IF;
                        IF p_expected IS NULL THEN
                            INSERT INTO public.positions(tenant_id,id,code,unit_id,job_title_id,active)
                                VALUES(p_tenant,p_id,v_code,p_unit,p_title,p_active) RETURNING * INTO v_new_pos;
                        ELSE
                            UPDATE public.positions SET code=v_code,unit_id=p_unit,job_title_id=p_title,active=p_active
                                WHERE tenant_id=p_tenant AND id=p_id RETURNING * INTO v_new_pos;
                        END IF;
                    END IF;
                    v_after:=public.workforce_position_snapshot(v_new_pos,v_assignee);
                END IF;
                INSERT INTO public.organization_workforce_audit_events(id,tenant_id,title_id,position_id,actor_id,occurred_at,action,before_state,after_state)
                    VALUES(p_audit,p_tenant,CASE WHEN p_kind='title' THEN p_id END,CASE WHEN p_kind<>'title' THEN p_id END,
                        v_actor,clock_timestamp(),v_action,v_before,v_after);
                RETURN p_id;
            END;
            $apply$;
            REVOKE ALL ON FUNCTION public.apply_organization_workforce(text,text,uuid,uuid,text,integer,text,text,text,text,uuid,uuid,boolean,uuid,boolean,uuid) FROM PUBLIC;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Restore a verified pre-migration backup to roll back workforce revisions and audit.");
}
