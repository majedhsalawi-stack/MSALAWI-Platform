import {useEffect,useRef,useState} from 'react'
import type {FormEvent} from 'react'
import {ApiError,createInstitutionalClient} from './institutionalApi'
import type {RegisterPage,RegisterBody,RegisterMeeting,RegisterResolution,RegisterAudit,GovernanceRegisterResource,Unit} from './institutionalApi'
import './governanceRegister.css'

type Client=ReturnType<typeof createInstitutionalClient>
type Lang='ar'|'en'
const words={
 ar:{heading:'سجل المجالس واللجان والقرارات',subtitle:'توثيق المحاضر والقرارات المعتمدة مسبقًا ومتابعة التنفيذ. لا يُعد التسجيل توقيعًا أو اعتمادًا قانونيًا.',bodies:'المجالس واللجان',meetings:'المحاضر',resolutions:'القرارات',audit:'سجل التنفيذ',lineage:'سلسلة النسخ',current:'النسخة الحالية',historical:'نسخة تاريخية',unknownVersion:'حالة النسخة غير متاحة',version:'الإصدار',original:'أصل القرار',correction:'تصحيح',supersession:'استبدال',authority:'مرجع الاعتماد الخارجي',reason:'سبب التصحيح أو الاستبدال',predecessor:'النسخة السابقة',successor:'النسخة اللاحقة',lineageHint:'عرض تاريخي للنسخ المسجلة. لا يغيّر القرارات أو يعتمدها.',
 board:'مجلس الإدارة',committee:'لجنة',addBody:'تسجيل مجلس أو لجنة',addMeeting:'تسجيل محضر مرجعي',addResolution:'تسجيل قرار موثق',addProgress:'تحديث التنفيذ',code:'الرمز المرجعي',kind:'النوع',nameAr:'الاسم بالعربية',nameEn:'الاسم بالإنجليزية',
 date:'تاريخ الاجتماع',title:'العنوان',summary:'ملخص المحضر المعتمد',decision:'نص القرار الموثق',unit:'الوحدة المسؤولة',due:'تاريخ الاستحقاق',progress:'الإنجاز (%)',note:'توضيح التنفيذ',select:'اختر',save:'حفظ التسجيل',cancel:'إلغاء',
 open:'استعراض',previous:'السابق',next:'التالي',refresh:'تحديث السجل',back:'عودة',empty:'لا توجد سجلات',loading:'جارٍ التحميل',success:'تم تسجيل الإجراء',error:'تعذر تنفيذ الإجراء. تحقق من المدخلات والصلاحية.',conflict:'تعارض في المرجع أو إصدار القرار؛ حدّث السجل.',overdue:'متأخر',completed:'مكتمل',recorded:'تسجيل القرار',updated:'تحديث التنفيذ',before:'قبل',after:'بعد',source:'احفظ مرجع المحضر الأصلي. لا تُدخل بيانات شخصية غير لازمة.',history:'سجل القرار',confirm:'تأكيد تحديث التنفيذ'},
 en:{heading:'Governance decision register',subtitle:'Record previously approved minutes and resolutions, then track implementation. Recording does not sign or legally approve decisions.',bodies:'Boards and committees',meetings:'Meeting records',resolutions:'Resolutions',audit:'Implementation history',lineage:'Version lineage',current:'Current version',historical:'Historical version',unknownVersion:'Version status unavailable',version:'Version',original:'Original resolution',correction:'Correction',supersession:'Supersession',authority:'External authority reference',reason:'Correction or supersession reason',predecessor:'Previous version',successor:'Next version',lineageHint:'Read-only recorded version history. It does not change or approve decisions.',
 board:'Board',committee:'Committee',addBody:'Record board or committee',addMeeting:'Record meeting reference',addResolution:'Record documented resolution',addProgress:'Update implementation',code:'Reference code',kind:'Type',nameAr:'Arabic name',nameEn:'English name',
 date:'Meeting date',title:'Title',summary:'Approved minutes summary',decision:'Documented resolution text',unit:'Responsible unit',due:'Due date',progress:'Completion (%)',note:'Implementation note',select:'Select',save:'Save record',cancel:'Cancel',
 open:'Open',previous:'Previous',next:'Next',refresh:'Refresh register',back:'Back',empty:'No records',loading:'Loading',success:'Record saved',error:'Unable to complete the action. Check fields and authorization.',conflict:'Reference or revision conflict; refresh the register.',overdue:'Overdue',completed:'Completed',recorded:'Resolution recorded',updated:'Implementation updated',before:'Before',after:'After',source:'Retain the original minutes reference. Do not enter unnecessary personal information.',history:'Resolution history',confirm:'Confirm implementation update'}
}
type Selection={body?:RegisterBody;meeting?:RegisterMeeting;resolution?:RegisterResolution}
const initial={code:'',kind:'board' as 'board'|'committee',nameAr:'',nameEn:'',date:'',title:'',summary:'',unitId:'',progress:0,note:''}
export function GovernanceDecisionRegister({client,tenant,lang}:{client:Client;tenant:string;lang:Lang}){
  const t=words[lang]
  const [resource,setResource]=useState<GovernanceRegisterResource>('bodies')
  const [selection,setSelection]=useState<Selection>({})
  const [offset,setOffset]=useState(0)
  const [reload,setReload]=useState(0)
  const [page,setPage]=useState<{key:string;client:Client;value:RegisterPage}|null>(null)
  const [status,setStatus]=useState<'loading'|'ready'|'hidden'|'error'>('loading')
  const [editing,setEditing]=useState<RegisterResolution|null>(null)
  const [formOpen,setFormOpen]=useState(false)
  const [input,setInput]=useState(initial)
  const [units,setUnits]=useState<Unit[]>([])
  const [unitsFailed,setUnitsFailed]=useState(false)
  const [busy,setBusy]=useState(false)
  const [message,setMessage]=useState('')
  const [isError,setIsError]=useState(false)
  const pending=useRef<AbortController|null>(null)
  const parent=resource==='meetings'?selection.body?.id:resource==='resolutions'?selection.meeting?.id:(resource==='audit'||resource==='lineage')?selection.resolution?.id:null
  const key=tenant+':'+resource+':'+(parent??'')+':'+offset+':'+reload
  useEffect(()=>{
    const c=new AbortController()
    setStatus('loading')
    client.governanceRegister(tenant,resource,parent??null,offset,c.signal).then(value=>{if(!c.signal.aborted){setPage({key,client,value});setStatus('ready')}})
      .catch(error=>{if(!c.signal.aborted){setPage(null);setStatus(error instanceof ApiError&&[401,403,404].includes(error.status)?'hidden':'error')}})
    return ()=>c.abort()
  },[client,tenant,resource,parent,offset,reload,key])
  useEffect(()=>{
    if(resource!=='resolutions')return
    const c=new AbortController();setUnits([]);setUnitsFailed(false)
    client.units(tenant,c.signal).then(data=>{if(!c.signal.aborted)setUnits(data.filter(u=>u.active))}).catch(()=>{if(!c.signal.aborted)setUnitsFailed(true)})
    return ()=>c.abort()
  },[client,tenant,resource,reload])
  useEffect(()=>()=>pending.current?.abort(),[client,tenant])
  function clear(){setFormOpen(false);setEditing(null);setInput(initial);setMessage('');setIsError(false)}
  function navigate(value:GovernanceRegisterResource,next:Selection){clear();setSelection(next);setResource(value);setOffset(0)}
  const data=page?.key===key&&page.client===client?page.value:null
  if(status==='hidden')return null
  if(!data&&status!=='error'&&page?.client!==client)return null
  if(!data&&status==='error')return <section className="panel" aria-label={t.heading}><h3>{t.heading}</h3><p role="alert">{t.error}</p><button onClick={()=>setReload(x=>x+1)}>{t.refresh}</button></section>
  function begin(row?:RegisterResolution){clear();if(row){if(row.is_current!==true||resource!=='resolutions')return;setEditing(row);setInput({...initial,progress:row.progress+1})}setFormOpen(true)}
  async function save(e:FormEvent){
    e.preventDefault();if(!data?.canWrite||busy||(editing&&editing.is_current!==true))return
    const c=new AbortController();pending.current=c;setBusy(true);setMessage('');setIsError(false)
    try{
      if(editing)await client.registerProgress(tenant,editing.id,{revision:editing.revision,progress:input.progress,note:input.note},c.signal)
      else if(resource==='bodies')await client.registerBody(tenant,{code:input.code,kind:input.kind,nameAr:input.nameAr,nameEn:input.nameEn},c.signal)
      else if(resource==='meetings'&&selection.body)await client.registerMeeting(tenant,{bodyId:selection.body.id,code:input.code,date:input.date,title:input.title,summary:input.summary},c.signal)
      else if(resource==='resolutions'&&selection.meeting)await client.registerResolution(tenant,{meetingId:selection.meeting.id,unitId:input.unitId,code:input.code,date:input.date,title:input.title,summary:input.summary},c.signal)
      else return
      if(!c.signal.aborted){clear();setMessage(t.success);setReload(v=>v+1)}
    }catch(error){if(!c.signal.aborted){setIsError(true);setMessage(error instanceof ApiError&&error.status===409?t.conflict:t.error)}}
    finally{if(!c.signal.aborted)setBusy(false)}
  }
  const set=(k:keyof typeof initial,v:string|number)=>setInput(x=>({...x,[k]:v}))
  const back=()=>(resource==='audit'||resource==='lineage')?navigate('resolutions',{body:selection.body,meeting:selection.meeting}):resource==='resolutions'?navigate('meetings',{body:selection.body}):navigate('bodies',{})
  const addLabel=resource==='bodies'?t.addBody:resource==='meetings'?t.addMeeting:t.addResolution
  return <section className="panel governance-register" aria-label={t.heading} lang={lang} dir={lang==='ar'?'rtl':'ltr'} aria-busy={!data||busy}>
    <h3>{t.heading}</h3><p>{t.subtitle}</p>
    <div className="register-nav">{resource!=='bodies'&&<button disabled={busy} onClick={back}>{t.back}</button>}
      <strong>{t[resource]}</strong>{selection.body&&<span>{lang==='ar'?selection.body.name_ar:selection.body.name_en}</span>}
      {selection.meeting&&<span>{selection.meeting.title}</span>}{selection.resolution&&<span>{selection.resolution.code}</span>}
      <button disabled={busy||!data} onClick={()=>{clear();setReload(v=>v+1)}}>{t.refresh}</button>
      {data?.canWrite&&resource!=='audit'&&resource!=='lineage'&&<button disabled={busy} onClick={()=>begin()}>{addLabel}</button>}
    </div>
    {message&&<p role={isError?'alert':'status'}>{message}</p>}
    {!data?<p role="status">{t.loading}</p>:<>
      {formOpen&&data.canWrite&&<form className="register-form" onSubmit={save}>
        <h4>{editing?t.addProgress:addLabel}</h4>
        {editing?<><label>{t.progress}<input data-testid="register-progress-value" type="number" min={editing.progress+1} max={100} step={1} value={input.progress} required disabled={busy} onChange={e=>set('progress',Number(e.target.value))}/></label>
          <label>{t.note}<textarea data-testid="register-progress-note" minLength={3} maxLength={500} value={input.note} required disabled={busy} onChange={e=>set('note',e.target.value)}/></label></>:<>
          <label>{t.code}<input data-testid="register-code" maxLength={80} pattern="[A-Za-z0-9][A-Za-z0-9._-]{0,79}" required value={input.code} disabled={busy} onChange={e=>set('code',e.target.value)}/></label>
          {resource==='bodies'?<><label>{t.kind}<select value={input.kind} onChange={e=>set('kind',e.target.value)} disabled={busy}><option value="board">{t.board}</option><option value="committee">{t.committee}</option></select></label>
            <label>{t.nameAr}<input data-testid="register-ar" maxLength={250} required value={input.nameAr} disabled={busy} onChange={e=>set('nameAr',e.target.value)}/></label>
            <label>{t.nameEn}<input data-testid="register-en" maxLength={250} required value={input.nameEn} disabled={busy} onChange={e=>set('nameEn',e.target.value)}/></label></>:<>
            <label>{resource==='meetings'?t.date:t.due}<input data-testid="register-date" type="date" required value={input.date} disabled={busy} onChange={e=>set('date',e.target.value)}/></label>
            <label>{t.title}<input data-testid="register-title" maxLength={160} required value={input.title} disabled={busy} onChange={e=>set('title',e.target.value)}/></label>
            <label>{resource==='meetings'?t.summary:t.decision}<textarea data-testid="register-summary" maxLength={2000} required value={input.summary} disabled={busy} onChange={e=>set('summary',e.target.value)}/></label>
            {resource==='resolutions'&&<label>{t.unit}<select data-testid="register-unit" required value={input.unitId} disabled={busy||unitsFailed||!units.length} onChange={e=>set('unitId',e.target.value)}><option value="">{t.select}</option>{units.map(u=><option value={u.id} key={u.id}>{lang==='ar'?u.nameAr:u.nameEn}</option>)}</select>{unitsFailed&&<span role="alert">{t.error}</span>}</label>}
            <p>{t.source}</p>
          </>}
        </>}
        <div><button type="submit" disabled={busy||(!editing&&resource==='resolutions'&&!input.unitId)}>{editing?t.confirm:t.save}</button> <button type="button" disabled={busy} onClick={clear}>{t.cancel}</button></div>
      </form>}
      {resource==='lineage'&&<p className="register-lineage-hint">{t.lineageHint}</p>}
      {data.rows.length===0&&<p>{t.empty}</p>}
      <div className="register-list">
        {resource==='bodies'&&(data.rows as RegisterBody[]).map(row=><article key={row.id} data-testid={'register-body-'+row.code}><div><b dir="ltr">{row.code}</b> · {t[row.kind]}<h4>{lang==='ar'?row.name_ar:row.name_en}</h4></div><button disabled={busy} onClick={()=>navigate('meetings',{body:row})}>{t.open}</button></article>)}
        {resource==='meetings'&&(data.rows as RegisterMeeting[]).map(row=><article key={row.id} data-testid={'register-meeting-'+row.reference}><div><bdi>{row.reference} · {row.meeting_date}</bdi><h4>{row.title}</h4><p>{row.minutes_summary}</p></div><button disabled={busy} onClick={()=>navigate('resolutions',{body:selection.body,meeting:row})}>{t.open}</button></article>)}
        {(resource==='resolutions'||resource==='lineage')&&(data.rows as RegisterResolution[]).map(row=><article key={row.id} className={row.is_current===false?'register-historical':undefined} data-testid={(resource==='lineage'?'register-lineage-':'register-resolution-')+row.code}><div><bdi>{row.code}</bdi><div className="register-version-meta"><span data-testid={'register-version-state-'+row.code} className={row.is_current===true?'register-current-badge':'register-history-badge'}>{row.is_current===true?t.current:row.is_current===false?t.historical:t.unknownVersion}</span>{Number.isInteger(row.lineage_version)&&<span>{t.version} <bdi>{row.lineage_version}</bdi></span>}{row.revision_kind&&<span>{t[row.revision_kind]}</span>}</div><h4>{row.title}</h4><p>{row.decision_text}</p><p>{t.unit}: {lang==='ar'?row.unit_ar:row.unit_en} · {t.due}: <bdi>{row.due_date}</bdi></p><progress max={100} value={row.progress} aria-label={t.progress}/><span data-testid={'register-value-'+row.code} dir="ltr">{row.progress}%</span>{row.overdue&&<p className="register-alert">{t.overdue}</p>}{row.progress===100&&<p>{t.completed}</p>}{row.progress_note&&<p>{t.note}: {row.progress_note}</p>}{resource==='lineage'&&<div className="register-lineage-detail">{row.predecessor_code&&<p>{t.predecessor}: <bdi>{row.predecessor_code}</bdi></p>}{row.successor_code&&<p>{t.successor}: <bdi>{row.successor_code}</bdi></p>}{row.external_authority_reference&&<p>{t.authority}: <bdi>{row.external_authority_reference}</bdi></p>}{row.reason&&<p>{t.reason}: {row.reason}</p>}{row.recorded_at&&<p><bdi>{new Date(row.recorded_at).toLocaleString(lang==='ar'?'ar-SA':'en-GB')}</bdi></p>}</div>}</div>{resource==='resolutions'&&<div className="register-row-actions"><button disabled={busy} onClick={()=>navigate('audit',{...selection,resolution:row})}>{t.history}</button><button disabled={busy} onClick={()=>navigate('lineage',{...selection,resolution:row})}>{t.lineage}</button>{data.canWrite&&row.is_current===true&&row.progress<100&&<button disabled={busy} onClick={()=>begin(row)}>{t.addProgress}</button>}</div>}</article>)}
        {resource==='audit'&&(data.rows as RegisterAudit[]).map(row=><article key={row.id}><div><b>{row.action==='resolution_recorded'?t.recorded:t.updated}</b><p><bdi>{new Date(row.occurred_at).toLocaleString(lang==='ar'?'ar-SA':'en-GB')}</bdi></p><p>{t.before}: {row.before_state?.progress??'—'}% · {t.after}: {row.after_state.progress}%</p>{row.after_state.note&&<p>{row.after_state.note}</p>}</div></article>)}
      </div>
      <div className="register-nav"><button disabled={busy||offset===0} onClick={()=>{clear();setOffset(v=>Math.max(0,v-25))}}>{t.previous}</button><span dir="ltr">{data.rows.length?offset+1:0}–{offset+data.rows.length} / {data.total}</span><button disabled={busy||offset+25>=data.total||offset+25>10000} onClick={()=>{clear();setOffset(v=>v+25)}}>{t.next}</button></div>
    </>}
  </section>
}
