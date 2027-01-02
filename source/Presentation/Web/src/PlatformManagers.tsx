import { useEffect,useRef,useState } from 'react'
import { ApiError,createInstitutionalClient } from './institutionalApi'
import type { PlatformManagerState,PlatformOrganization,PlatformUser } from './institutionalApi'

type Client=ReturnType<typeof createInstitutionalClient>
type Directory={client:Client; organizations:PlatformOrganization[]; users:PlatformUser[]}
type Manager={client:Client; tenant:string; state:PlatformManagerState}
const copy={
  ar:{title:'الإدارة المركزية — مديرو الجهات',org:'الجهة',choose:'اختر الجهة',user:'المستخدم المؤهل',chooseUser:'اختر المستخدم',
    current:'المدير المكلّف',vacant:'لا يوجد مدير مكلّف',other:'تكليف موجود بحساب من مزود هوية آخر',inactive:'الجهة معطلة',
    hint:'التكليف يمنح قراءة البيانات التنظيمية وإدارة دور الموظف المحصور بهذه الجهة عند تفعيل الميزة، دون صلاحيات الإدارة المركزية أو إنشاء أدوار.',
    appoint:'تعيين مدير',revoke:'سحب التكليف',confirm:'تأكيد التكليف',confirmRevoke:'تأكيد سحب التكليف',cancel:'إلغاء',
    saved:'تم تحديث تكليف المدير',denied:'تعذر التغيير: راجع حالة الجهة والمستخدم والصلاحيات',error:'تعذر تحميل التكليف أو حفظه. أعد التحقق قبل المحاولة.',loading:'جارٍ تحميل التكليف',refresh:'تحديث التكليف والمستخدمين'},
  en:{title:'Control center — organization managers',org:'Organization',choose:'Choose organization',user:'Eligible user',chooseUser:'Choose user',
    current:'Assigned manager',vacant:'No assigned manager',other:'An assignment exists for another identity provider',inactive:'Organization inactive',
    hint:'The pilot assignment grants organizational read access and limited staff delegation when enabled, not central administration or custom role management.',
    appoint:'Appoint manager',revoke:'Revoke assignment',confirm:'Confirm assignment',confirmRevoke:'Confirm revocation',cancel:'Cancel',
    saved:'Manager assignment updated',denied:'Change denied: check organization, account and permissions',error:'Unable to load or save the assignment. Verify before retrying.',loading:'Loading assignment',refresh:'Refresh assignment and users'}
}
export function PlatformManagers({client,lang}:{client:Client;lang:'ar'|'en'}){
  const [directory,setDirectory]=useState<Directory|null>(null)
  const [tenant,setTenant]=useState('')
  const [manager,setManager]=useState<Manager|null>(null)
  const [candidate,setCandidate]=useState('')
  const [pending,setPending]=useState<{target:string;active:boolean}|null>(null)
  const [busy,setBusy]=useState(false)
  const [revision,setRevision]=useState(0)
  const [feedback,setFeedback]=useState<'saved'|'denied'|'error'|null>(null)
  const [loadError,setLoadError]=useState(false)
  const mutation=useRef<AbortController|null>(null)
  const t=copy[lang]
  useEffect(()=>{
    const c=new AbortController()
    setDirectory(null);setTenant('');setCandidate('');setManager(null);setPending(null);setBusy(false);setFeedback(null)
    void (async()=>{
      try {
        const organizations=await client.platformOrganizations(c.signal)
        const users=await client.platformUsers(c.signal)
        if(!c.signal.aborted)setDirectory({client,organizations,users})
      } catch {if(!c.signal.aborted)setDirectory(null)}
    })()
    return ()=>{c.abort();mutation.current?.abort();mutation.current=null}
  },[client])
  useEffect(()=>{
    const c=new AbortController()
    setManager(null);setLoadError(false)
    if(tenant)void (async()=>{
      try{
        const [state,organizations,users]=await Promise.all([
          client.platformManager(tenant,c.signal),
          client.platformOrganizations(c.signal),
          client.platformUsers(c.signal)
        ])
        if(!c.signal.aborted){
          setDirectory({client,organizations,users});setManager({client,tenant,state})
        }
      }catch{if(!c.signal.aborted)setLoadError(true)}
    })()
    return ()=>c.abort()
  },[client,tenant,revision])
  if(!directory||directory.client!==client)return null
  const selected=directory.organizations.find(o=>o.id===tenant)
  const state=manager&&manager.client===client&&manager.tenant===tenant?manager.state:null
  const eligible=directory.users.filter(u=>!u.suspended&&!u.protected)
  async function confirm(){
    if(!pending||!state?.canManage||busy||mutation.current||!selected)return
    if(pending.active&&(!selected.active||state.occupied||!eligible.some(u=>u.id===pending.target)))return
    if(!pending.active&&(!state.occupied||state.userId!==pending.target))return
    const c=new AbortController()
    mutation.current=c;setBusy(true);setFeedback(null)
    try{
      await client.setPlatformManager(selected.id,pending.target,pending.active,c.signal)
      if(!c.signal.aborted)setFeedback('saved')
    }catch(error){
      if(!c.signal.aborted)setFeedback(error instanceof ApiError&&[401,403].includes(error.status)?'denied':'error')
    }finally{
      if(!c.signal.aborted){
        setBusy(false);setPending(null);setCandidate('');setManager(null);setRevision(r=>r+1)
      }
      if(mutation.current===c)mutation.current=null
    }
  }
  return <section className="panel" role="region" aria-labelledby="platform-managers-title" dir={lang==='ar'?'rtl':'ltr'} lang={lang}>
    <h2 id="platform-managers-title">{t.title}</h2>
    <p>{t.hint}</p>
    <div className="organization-editor">
      <label>{t.org}<select data-testid="manager-organization" value={tenant} disabled={busy||!!pending} onChange={e=>{
        setTenant(e.target.value);setCandidate('');setPending(null);setFeedback(null);setManager(null)
      }}><option value="">{t.choose}</option>{directory.organizations.map(o=><option key={o.id} value={o.id}>{lang==='ar'?o.nameAr:o.nameEn}</option>)}</select></label>
      {tenant&&<button type="button" className="language" disabled={busy||!!pending} onClick={()=>{setFeedback(null);setManager(null);setRevision(r=>r+1)}}>{t.refresh}</button>}
      {feedback&&<p role={feedback==='saved'?'status':'alert'}>{t[feedback]}</p>}
      {tenant&&!state&&!loadError&&<p role="status">{t.loading}</p>}
      {loadError&&<p role="alert">{t.error}</p>}
      {state&&selected&&<>
        {!selected.active&&<p>{t.inactive}</p>}
        <p><strong>{t.current}: </strong><bdi data-testid="current-manager">{state.occupied?state.subject??t.other:t.vacant}</bdi></p>
        {state.canManage&&!state.occupied&&selected.active&&<>
          <label>{t.user}<select data-testid="manager-candidate" value={candidate} disabled={busy||!!pending} onChange={e=>setCandidate(e.target.value)}>
            <option value="">{t.chooseUser}</option>{eligible.map(u=><option key={u.id} value={u.id}>{u.subject}</option>)}
          </select></label>
          <button type="button" className="language" disabled={!candidate||busy||!!pending} onClick={()=>setPending({target:candidate,active:true})}>{t.appoint}</button>
        </>}
        {state.canManage&&state.occupied&&state.userId&&<button type="button" className="language" disabled={busy||!!pending}
          onClick={()=>setPending({target:state.userId!,active:false})}>{t.revoke}</button>}
        {pending&&<div className="platform-directory-toolbar">
          <button type="button" className="language" disabled={busy} onClick={()=>void confirm()}>{pending.active?t.confirm:t.confirmRevoke}</button>
          <button type="button" className="language" disabled={busy} onClick={()=>setPending(null)}>{t.cancel}</button>
        </div>}
      </>}
    </div>
  </section>
}
