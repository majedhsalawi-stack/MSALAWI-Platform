import { useEffect, useRef, useState } from 'react'
import { ApiError, createInstitutionalClient } from './institutionalApi'
import type { OrganizationProfileState, RoleProfileKey } from './institutionalApi'

type Client=ReturnType<typeof createInstitutionalClient>
type Pending={id:string;profile:RoleProfileKey;active:boolean}
const uuid=/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const permissionKeys=['organization.read','organization.units.read','organization.job_titles.read','organization.positions.read'] as const
const copy={
  ar:{title:'مصفوفة الصلاحيات الوظيفية',hint:'أدوار قراءة محددة مسبقًا. عند اجتماع أكثر من دور، تُجمع صلاحياتها؛ سحب دور لا يلغي الأدوار الأخرى.',
    structure:'قارئ الهيكل التنظيمي',workforce:'قارئ دليل الوظائف',permission:'الصلاحية',permissions:['الدخول إلى الجهة','الهيكل التنظيمي','المسميات الوظيفية','المواقع الوظيفية'],
    allowed:'مسموح',notAllowed:'غير ممنوح',account:'معرّف الحساب المعتمد',profile:'الدور المتخصص',grant:'منح الدور المتخصص',refresh:'تحديث الأدوار',
    user:'المستخدم',state:'حالة التكليف',actions:'الإجراءات',active:'مفعّل',inactive:'مسحوب',blocked:'الحساب أو العضوية معطلة',protected:'غير قابل للتعديل',
    revoke:'سحب الدور المتخصص',restore:'إعادة منح الدور المتخصص',confirm:'تأكيد',cancel:'إلغاء',empty:'لا توجد تكليفات بالأدوار المتخصصة',
    readonly:'عرض فقط؛ التفويض غير مفعّل.',saved:'تم تحديث الدور المتخصص',denied:'لم يُسمح بالتغيير. تحقق من الحساب والصلاحيات.',error:'تعذر تحميل الأدوار أو حفظها. تحقق قبل إعادة المحاولة.',
    confirmGrant:'تأكيد منح الدور',confirmRevoke:'تأكيد سحب الدور'},
  en:{title:'Role permission matrix',hint:'Fixed read-only roles. Multiple roles combine their permissions; revoking one role does not remove independent roles.',
    structure:'Structure reader',workforce:'Job directory reader',permission:'Permission',permissions:['Organization access','Organization units','Job titles','Positions'],
    allowed:'Granted',notAllowed:'Not granted',account:'Approved account ID',profile:'Specialized role',grant:'Grant specialized role',refresh:'Refresh roles',
    user:'User',state:'Assignment status',actions:'Actions',active:'Assigned',inactive:'Revoked',blocked:'Account or membership disabled',protected:'Not editable',
    revoke:'Revoke specialized role',restore:'Restore specialized role',confirm:'Confirm',cancel:'Cancel',empty:'No specialized role assignments',
    readonly:'Read only; delegation is disabled.',saved:'Specialized role updated',denied:'Change denied. Verify the account and your permissions.',error:'Unable to load or save roles. Verify before retrying.',
    confirmGrant:'Confirm granting role',confirmRevoke:'Confirm revoking role'}
}

export function OrganizationRoleProfiles({client,tenant,lang}:{client:Client;tenant:string;lang:'ar'|'en'}){
  const [data,setData]=useState<{client:Client;tenant:string;state:OrganizationProfileState}|null>(null)
  const [revision,setRevision]=useState(0)
  const [candidate,setCandidate]=useState('')
  const [profile,setProfile]=useState<RoleProfileKey>('structure')
  const [pending,setPending]=useState<Pending|null>(null)
  const [busy,setBusy]=useState(false)
  const [notice,setNotice]=useState<'saved'|'denied'|'error'|null>(null)
  const mutation=useRef<AbortController|null>(null)
  const previous=useRef(false)
  const t=copy[lang]
  useEffect(()=>{
    previous.current=false;setData(null);setCandidate('');setProfile('structure');setPending(null);setBusy(false);setNotice(null)
    return ()=>{mutation.current?.abort();mutation.current=null}
  },[client,tenant])
  useEffect(()=>{
    const c=new AbortController()
    setData(null)
    void client.roleProfiles(tenant,c.signal).then(state=>{
      if(!c.signal.aborted){previous.current=true;setData({client,tenant,state})}
    }).catch(error=>{
      if(!c.signal.aborted&&previous.current)setNotice(error instanceof ApiError&&[401,403].includes(error.status)?'denied':'error')
    })
    return ()=>c.abort()
  },[client,tenant,revision])
  const state=data?.client===client&&data.tenant===tenant?data.state:null
  async function confirm(){
    if(!pending||!state?.canManage||busy||mutation.current||!uuid.test(pending.id))return
    const c=new AbortController();mutation.current=c;setBusy(true);setNotice(null)
    try{
      await client.setRoleProfile(tenant,pending.id,pending.profile,pending.active,c.signal)
      if(!c.signal.aborted)setNotice('saved')
    }catch(error){
      if(!c.signal.aborted)setNotice(error instanceof ApiError&&[401,403].includes(error.status)?'denied':'error')
    }finally{
      if(!c.signal.aborted){setBusy(false);setCandidate('');setPending(null);setData(null);setRevision(r=>r+1)}
      if(mutation.current===c)mutation.current=null
    }
  }
  if(!state&&!previous.current)return null
  return <section role="region" aria-labelledby="role-profile-title" className="organization-editor">
    <h3 id="role-profile-title">{t.title}</h3>
    <p>{t.hint}</p>
    <button type="button" className="language" disabled={busy||!!pending} onClick={()=>{setNotice(null);setRevision(r=>r+1)}}>{t.refresh}</button>
    {notice&&<p role={notice==='saved'?'status':'alert'}>{t[notice]}</p>}
    {state&&<>
      <div className="table-wrap"><table>
        <thead><tr><th scope="col">{t.permission}</th>{state.profiles.map(p=><th key={p.key} scope="col">{t[p.key]}</th>)}</tr></thead>
        <tbody>{permissionKeys.map((permission,i)=><tr key={permission}><th scope="row">{t.permissions[i]}</th>
          {state.profiles.map(p=><td key={p.key}>{p.permissions.includes(permission)?t.allowed:t.notAllowed}</td>)}</tr>)}</tbody>
      </table></div>
      {!state.canManage&&<p>{t.readonly}</p>}
      {state.canManage&&<div className="platform-directory-toolbar">
        <label>{t.account}<input data-testid="profile-candidate" dir="ltr" value={candidate} maxLength={36}
          disabled={busy||!!pending} onChange={e=>setCandidate(e.target.value)}/></label>
        <label>{t.profile}<select data-testid="profile-choice" value={profile} disabled={busy||!!pending}
          onChange={e=>{if(e.target.value==='structure'||e.target.value==='workforce')setProfile(e.target.value)}}>
          {state.profiles.map(p=><option value={p.key} key={p.key}>{t[p.key]}</option>)}</select></label>
        <button className="language" type="button" disabled={!uuid.test(candidate)||busy||!!pending}
          onClick={()=>setPending({id:candidate,profile,active:true})}>{t.grant}</button>
      </div>}
      {pending&&<div className="platform-directory-toolbar">
        <p>{pending.active?t.confirmGrant:t.confirmRevoke}: {t[pending.profile]} — <bdi>{pending.id}</bdi></p>
        <button type="button" className="language" disabled={busy} onClick={()=>void confirm()}>{t.confirm}</button>
        <button type="button" className="language" disabled={busy} onClick={()=>setPending(null)}>{t.cancel}</button>
      </div>}
      {!state.assignments.length?<p>{t.empty}</p>:<div className="table-wrap"><table>
        <thead><tr><th scope="col">{t.user}</th><th scope="col">{t.profile}</th><th scope="col">{t.state}</th><th scope="col">{t.actions}</th></tr></thead>
        <tbody>{state.assignments.map(row=><tr key={row.userId+'-'+row.profile} data-testid={'profile-row-'+row.profile+'-'+row.userId}>
          <td><bdi>{row.subject}</bdi></td><td>{t[row.profile]}</td><td>{row.active?t.active:t.inactive}
            {(row.accountSuspended||!row.membershipActive)&&<p>{t.blocked}</p>}</td>
          <td>{state.canManage&&row.canChange?<button className="language" type="button"
            disabled={busy||!!pending||(!row.active&&(row.accountSuspended||!row.membershipActive))}
            onClick={()=>setPending({id:row.userId,profile:row.profile,active:!row.active})}>{row.active?t.revoke:t.restore}</button>:t.protected}</td>
        </tr>)}</tbody>
      </table></div>}
    </>}
  </section>
}
