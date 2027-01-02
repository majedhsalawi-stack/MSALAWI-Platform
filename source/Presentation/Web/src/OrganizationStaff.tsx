import { useEffect, useRef, useState } from 'react'
import { ApiError, createInstitutionalClient } from './institutionalApi'
import type { OrganizationStaffState } from './institutionalApi'

type Client=ReturnType<typeof createInstitutionalClient>
type Pending={id:string;active:boolean}
const uuid=/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const copy={
  ar:{title:'إدارة موظفي الجهة',hint:'دور الموظف التجريبي يمنح قراءة الهيكل التنظيمي فقط. سحب الدور لا يعطل الحساب المركزي ولا يمس أدوارًا مستقلة.',
    account:'معرّف حساب معتمد من الإدارة المركزية',add:'منح دور الموظف',refresh:'تحديث القائمة',subject:'المستخدم',role:'الدور',reader:'موظف — قارئ',
    status:'حالة التكليف',actions:'الإجراءات',active:'مفعّل',inactive:'مسحوب',blocked:'الحساب أو العضوية معطلة',protected:'غير قابل للتعديل',
    revoke:'سحب الدور',restore:'إعادة منح الدور',confirm:'تأكيد',cancel:'إلغاء',empty:'لا يوجد موظفون مفوّضون',
    saved:'تم تحديث دور الموظف',denied:'لم تُمنح الصلاحية: تحقق من المعرف وحالة الحساب وصلاحياتك.',error:'تعذر تحميل القائمة أو حفظ التغيير. تحقق قبل إعادة المحاولة.',
    confirmGrant:'تأكيد منح دور الموظف للمعرّف',confirmRevoke:'تأكيد سحب دور الموظف من المعرّف'},
  en:{title:'Organization staff',hint:'The pilot staff role grants organizational read access only. Revocation does not disable the central account or independent roles.',
    account:'Account ID approved by the control center',add:'Grant staff role',refresh:'Refresh staff',subject:'User',role:'Role',reader:'Staff — reader',
    status:'Assignment status',actions:'Actions',active:'Assigned',inactive:'Revoked',blocked:'Account or membership disabled',protected:'Not editable',
    revoke:'Revoke staff role',restore:'Restore staff role',confirm:'Confirm',cancel:'Cancel',empty:'No delegated staff',
    saved:'Staff role updated',denied:'Change denied: verify the account ID, account status and your permissions.',error:'Unable to load or save staff. Verify before retrying.',
    confirmGrant:'Confirm granting staff role to account',confirmRevoke:'Confirm revoking staff role from account'}
}

export function OrganizationStaff({client,tenant,lang}:{client:Client;tenant:string;lang:'ar'|'en'}){
  const [data,setData]=useState<{client:Client;tenant:string;state:OrganizationStaffState}|null>(null)
  const [revision,setRevision]=useState(0)
  const [candidate,setCandidate]=useState('')
  const [pending,setPending]=useState<Pending|null>(null)
  const [busy,setBusy]=useState(false)
  const [notice,setNotice]=useState<'saved'|'denied'|'error'|null>(null)
  const mutation=useRef<AbortController|null>(null)
  const previous=useRef(false)
  const t=copy[lang]
  useEffect(()=>{
    const c=new AbortController()
    previous.current=false;setData(null);setCandidate('');setPending(null);setBusy(false);setNotice(null)
    return ()=>{c.abort();mutation.current?.abort();mutation.current=null}
  },[client,tenant])
  useEffect(()=>{
    const c=new AbortController()
    setData(null)
    void client.organizationStaff(tenant,c.signal).then(state=>{
      if(!c.signal.aborted){previous.current=true;setData({client,tenant,state})}
    }).catch(error=>{
      if(!c.signal.aborted&&previous.current){
        setNotice(error instanceof ApiError&&[401,403].includes(error.status)?'denied':'error')
      }
    })
    return ()=>c.abort()
  },[client,tenant,revision])
  const state=data?.client===client&&data.tenant===tenant?data.state:null
  async function confirm(){
    if(!pending||!state?.canManage||busy||mutation.current)return
    if(!uuid.test(pending.id))return
    const c=new AbortController();mutation.current=c;setBusy(true);setNotice(null)
    try{
      await client.setOrganizationStaff(tenant,pending.id,pending.active,c.signal)
      if(!c.signal.aborted)setNotice('saved')
    }catch(error){
      if(!c.signal.aborted)setNotice(error instanceof ApiError&&[401,403].includes(error.status)?'denied':'error')
    }finally{
      if(!c.signal.aborted){setBusy(false);setCandidate('');setPending(null);setData(null);setRevision(r=>r+1)}
      if(mutation.current===c)mutation.current=null
    }
  }
  if(!state&&!previous.current)return null
  return <section role="region" aria-labelledby="organization-staff-title" className="organization-editor">
    <h3 id="organization-staff-title">{t.title}</h3>
    <p>{t.hint}</p>
    <button type="button" className="language" disabled={busy||!!pending} onClick={()=>{setNotice(null);setRevision(r=>r+1)}}>{t.refresh}</button>
    {notice&&<p role={notice==='saved'?'status':'alert'}>{t[notice]}</p>}
    {state&&<>
      {state.canManage&&<div className="platform-directory-toolbar">
        <label>{t.account}<input data-testid="staff-candidate" dir="ltr" value={candidate} disabled={busy||!!pending}
          maxLength={36} onChange={e=>setCandidate(e.target.value)}/></label>
        <button className="language" type="button" disabled={!uuid.test(candidate)||busy||!!pending}
          onClick={()=>setPending({id:candidate,active:true})}>{t.add}</button>
      </div>}
      {pending&&<div className="platform-directory-toolbar">
        <p>{pending.active?t.confirmGrant:t.confirmRevoke} <bdi>{pending.id}</bdi></p>
        <button type="button" className="language" disabled={busy} onClick={()=>void confirm()}>{t.confirm}</button>
        <button type="button" className="language" disabled={busy} onClick={()=>setPending(null)}>{t.cancel}</button>
      </div>}
      {!state.members.length?<p>{t.empty}</p>:<div className="table-wrap"><table>
        <thead><tr><th scope="col">{t.subject}</th><th scope="col">{t.role}</th><th scope="col">{t.status}</th><th scope="col">{t.actions}</th></tr></thead>
        <tbody>{state.members.map(row=><tr key={row.userId} data-testid={'staff-row-'+row.userId}>
          <td><bdi>{row.subject}</bdi></td><td>{t.reader}</td><td>{row.active?t.active:t.inactive}
            {(row.accountSuspended||!row.membershipActive)&&<p>{t.blocked}</p>}</td>
          <td>{state.canManage&&row.canChange?<button className="language" type="button"
            disabled={busy||!!pending||(!row.active&&(row.accountSuspended||!row.membershipActive))}
            onClick={()=>setPending({id:row.userId,active:!row.active})}>{row.active?t.revoke:t.restore}</button>:t.protected}</td>
        </tr>)}</tbody>
      </table></div>}
    </>}
  </section>
}
