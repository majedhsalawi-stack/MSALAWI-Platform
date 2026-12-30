import {useEffect,useRef,useState} from 'react'
import type {FormEvent} from 'react'
import {ApiError,createInstitutionalClient} from './institutionalApi'
import type {RegisterPage,RegisterBody,RegisterMeeting,RegisterResolution,RegisterAudit,GovernanceRegisterResource,Unit,RegisterRevisionInput} from './institutionalApi'
import './governanceRegister.css'

type Client=ReturnType<typeof createInstitutionalClient>
type Lang='ar'|'en'
const words={
 ar:{heading:'سجل المجالس واللجان والقرارات',subtitle:'توثيق المحاضر والقرارات المعتمدة مسبقًا ومتابعة التنفيذ. لا يُعد التسجيل توقيعًا أو اعتمادًا قانونيًا.',bodies:'المجالس واللجان',meetings:'المحاضر',resolutions:'القرارات',audit:'سجل التنفيذ',lineage:'سلسلة النسخ',current:'النسخة الحالية',historical:'نسخة تاريخية',unknownVersion:'حالة النسخة غير متاحة',version:'الإصدار',original:'أصل القرار',correction:'تصحيح',supersession:'استبدال',authority:'مرجع الاعتماد الخارجي',reason:'سبب التصحيح أو الاستبدال',predecessor:'النسخة السابقة',successor:'النسخة اللاحقة',lineageHint:'عرض تاريخي للنسخ المسجلة. لا يغيّر القرارات أو يعتمدها.',
 board:'مجلس الإدارة',committee:'لجنة',addBody:'تسجيل مجلس أو لجنة',addMeeting:'تسجيل محضر مرجعي',addResolution:'تسجيل قرار موثق',addProgress:'تحديث التنفيذ',code:'الرمز المرجعي',kind:'النوع',nameAr:'الاسم بالعربية',nameEn:'الاسم بالإنجليزية',
 date:'تاريخ الاجتماع',title:'العنوان',summary:'ملخص المحضر المعتمد',decision:'نص القرار الموثق',unit:'الوحدة المسؤولة',due:'تاريخ الاستحقاق',progress:'الإنجاز (%)',note:'توضيح التنفيذ',select:'اختر',save:'حفظ التسجيل',cancel:'إلغاء',
 open:'استعراض',previous:'السابق',next:'التالي',refresh:'تحديث السجل',back:'عودة',empty:'لا توجد سجلات',loading:'جارٍ التحميل',success:'تم تسجيل الإجراء',error:'تعذر تنفيذ الإجراء. تحقق من المدخلات والصلاحية.',conflict:'تعارض في المرجع أو إصدار القرار؛ حدّث السجل.',overdue:'متأخر',completed:'مكتمل',recorded:'تسجيل القرار',updated:'تحديث التنفيذ',before:'قبل',after:'بعد',source:'احفظ مرجع المحضر الأصلي. لا تُدخل بيانات شخصية غير لازمة.',history:'سجل القرار',confirm:'تأكيد تحديث التنفيذ',addRevision:'تسجيل تصحيح أو استبدال',revisionSource:'القرار السابق',revisionMeeting:'المحضر المرتبط',revisionNotice:'تبقى النسخة السابقة وتقدم تنفيذها محفوظين في السجل؛ تبدأ النسخة الجديدة بنسبة إنجاز 0%. يُسجل هذا الإجراء مرجعًا معتمدًا مسبقًا ولا يشكل اعتمادًا قانونيًا.',newCode:'رمز النسخة الجديدة',revisionConfirm:'أؤكد مراجعة نص النسخة الجديدة ومرجع اعتمادها وسبب التغيير.',saveRevision:'تسجيل النسخة الجديدة',revisionSaved:'تم تسجيل نسخة جديدة. النسخة السابقة محفوظة.',revisionDenied:'تعذر تسجيل النسخة. تحقق من صلاحيتك وحدّث السجل.',revisionUncertain:'تعذر تأكيد النتيجة. تحقق من السجل قبل محاولة التسجيل مجددًا.'},
 en:{heading:'Governance decision register',subtitle:'Record previously approved minutes and resolutions, then track implementation. Recording does not sign or legally approve decisions.',bodies:'Boards and committees',meetings:'Meeting records',resolutions:'Resolutions',audit:'Implementation history',lineage:'Version lineage',current:'Current version',historical:'Historical version',unknownVersion:'Version status unavailable',version:'Version',original:'Original resolution',correction:'Correction',supersession:'Supersession',authority:'External authority reference',reason:'Correction or supersession reason',predecessor:'Previous version',successor:'Next version',lineageHint:'Read-only recorded version history. It does not change or approve decisions.',
 board:'Board',committee:'Committee',addBody:'Record board or committee',addMeeting:'Record meeting reference',addResolution:'Record documented resolution',addProgress:'Update implementation',code:'Reference code',kind:'Type',nameAr:'Arabic name',nameEn:'English name',
 date:'Meeting date',title:'Title',summary:'Approved minutes summary',decision:'Documented resolution text',unit:'Responsible unit',due:'Due date',progress:'Completion (%)',note:'Implementation note',select:'Select',save:'Save record',cancel:'Cancel',
 open:'Open',previous:'Previous',next:'Next',refresh:'Refresh register',back:'Back',empty:'No records',loading:'Loading',success:'Record saved',error:'Unable to complete the action. Check fields and authorization.',conflict:'Reference or revision conflict; refresh the register.',overdue:'Overdue',completed:'Completed',recorded:'Resolution recorded',updated:'Implementation updated',before:'Before',after:'After',source:'Retain the original minutes reference. Do not enter unnecessary personal information.',history:'Resolution history',confirm:'Confirm implementation update',addRevision:'Record correction or supersession',revisionSource:'Previous resolution',revisionMeeting:'Linked meeting',revisionNotice:'The previous version and its implementation progress remain in the register; the new version starts at 0% progress. This records a previously authorized reference and does not constitute legal approval.',newCode:'New version reference code',revisionConfirm:'I confirm that I reviewed the new version text, its authority reference and the reason for the change.',saveRevision:'Record new version',revisionSaved:'A new version was recorded. The previous version is preserved.',revisionDenied:'Unable to record the version. Check your authorization and refresh the register.',revisionUncertain:'The result could not be confirmed. Check the register before attempting another submission.'}
}
type Selection={body?:RegisterBody;meeting?:RegisterMeeting;resolution?:RegisterResolution}
type RevisionDraft={key:string;client:Client;source:RegisterResolution;value:Omit<RegisterRevisionInput,'confirmed'> & {confirmed:boolean}}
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
  const [revisionDraft,setRevisionDraft]=useState<RevisionDraft|null>(null)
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
  useEffect(()=>{setRevisionDraft(null);setBusy(false);return ()=>{pending.current?.abort();pending.current=null}},[client,tenant])
  function clear(){setFormOpen(false);setEditing(null);setRevisionDraft(null);setInput(initial);setMessage('');setIsError(false)}
  function navigate(value:GovernanceRegisterResource,next:Selection){clear();setSelection(next);setResource(value);setOffset(0)}
  const data=page?.key===key&&page.client===client?page.value:null
  if(status==='hidden')return null
  if(!data&&status!=='error'&&page?.client!==client)return null
  if(!data&&status==='error')return <section className="panel" aria-label={t.heading}><h3>{t.heading}</h3><p role="alert">{t.error}</p><button onClick={()=>setReload(x=>x+1)}>{t.refresh}</button></section>
  function begin(row?:RegisterResolution){if(busy||pending.current)return;clear();if(row){if(row.is_current!==true||resource!=='resolutions')return;setEditing(row);setInput({...initial,progress:row.progress+1})}setFormOpen(true)}
  async function save(e:FormEvent){
    e.preventDefault();if(!data?.canWrite||busy||pending.current||(editing&&editing.is_current!==true))return
    const c=new AbortController();pending.current=c;setBusy(true);setMessage('');setIsError(false)
    try{
      if(editing)await client.registerProgress(tenant,editing.id,{revision:editing.revision,progress:input.progress,note:input.note},c.signal)
      else if(resource==='bodies')await client.registerBody(tenant,{code:input.code,kind:input.kind,nameAr:input.nameAr,nameEn:input.nameEn},c.signal)
      else if(resource==='meetings'&&selection.body)await client.registerMeeting(tenant,{bodyId:selection.body.id,code:input.code,date:input.date,title:input.title,summary:input.summary},c.signal)
      else if(resource==='resolutions'&&selection.meeting)await client.registerResolution(tenant,{meetingId:selection.meeting.id,unitId:input.unitId,code:input.code,date:input.date,title:input.title,summary:input.summary},c.signal)
      else return
      if(!c.signal.aborted){clear();setMessage(t.success);setReload(v=>v+1)}
    }catch(error){if(!c.signal.aborted){setIsError(true);setMessage(error instanceof ApiError&&error.status===409?t.conflict:t.error)}}
    finally{if(pending.current===c){pending.current=null;setBusy(false)}}
  }
  const set=(k:keyof typeof initial,v:string|number)=>setInput(x=>({...x,[k]:v}))
  function canRevise(row:RegisterResolution){
    return data?.canRevise===true&&resource==='resolutions'&&row.is_current===true&&
      !!selection.meeting&&row.meeting_id===selection.meeting.id&&
      Number.isInteger(row.lineage_version)&&row.lineage_version>0&&Number.isInteger(row.revision)&&row.revision>0
  }
  function beginRevision(row:RegisterResolution){
    if(busy||pending.current||!canRevise(row)||!selection.meeting||unitsFailed||!units.length)return
    clear()
    setRevisionDraft({key,client,source:row,value:{
      expectedLineageVersion:row.lineage_version,expectedRecordVersion:row.revision,kind:'correction',
      meetingId:selection.meeting.id,unitId:units.some(u=>u.id===row.responsible_unit_id)?row.responsible_unit_id:'',
      code:'',date:row.due_date,title:row.title,summary:row.decision_text,externalAuthorityReference:'',reason:'',confirmed:false
    }})
  }
  const draft=revisionDraft?.key===key&&revisionDraft.client===client&&canRevise(revisionDraft.source)?revisionDraft:null
  function changeRevision<K extends keyof RevisionDraft['value']>(field:K,value:RevisionDraft['value'][K]){
    setRevisionDraft(old=>old?{...old,value:{...old.value,[field]:value,confirmed:field==='confirmed'?value===true:false}}:null)
  }
  const validRevision=!!draft&&!!selection.meeting&&!unitsFailed&&units.some(u=>u.id===draft.value.unitId)&&
    draft.value.meetingId===selection.meeting.id&&draft.value.date>=selection.meeting.meeting_date&&
    /^[A-Za-z0-9][A-Za-z0-9._-]{0,79}$/.test(draft.value.code.trim())&&
    draft.value.title.trim().length>0&&draft.value.title.trim().length<=160&&
    draft.value.summary.trim().length>0&&draft.value.summary.trim().length<=2000&&
    draft.value.externalAuthorityReference.trim().length>=3&&draft.value.externalAuthorityReference.trim().length<=160&&
    draft.value.reason.trim().length>=3&&draft.value.reason.trim().length<=500
  async function saveRevision(e:FormEvent){
    e.preventDefault()
    if(!draft||!validRevision||draft.value.confirmed!==true||busy||pending.current||!data||!canRevise(draft.source))return
    const latest=(data.rows as RegisterResolution[]).find(row=>row.id===draft.source.id)
    if(!latest||!canRevise(latest)||latest.revision!==draft.value.expectedRecordVersion||latest.lineage_version!==draft.value.expectedLineageVersion)return
    const c=new AbortController();pending.current=c;setBusy(true);setMessage('');setIsError(false)
    try{
      await client.registerRevision(tenant,latest.id,{...draft.value,confirmed:true},c.signal)
      if(!c.signal.aborted){clear();setMessage(t.revisionSaved);setReload(v=>v+1)}
    }catch(error){
      if(!c.signal.aborted){
        setIsError(true)
        if(error instanceof ApiError&&error.status===400){changeRevision('confirmed',false);setMessage(t.error)}
        else {
          setRevisionDraft(null);setReload(v=>v+1)
          setMessage(error instanceof ApiError&&error.status===409?t.conflict:
            error instanceof ApiError&&[401,403,404].includes(error.status)?t.revisionDenied:t.revisionUncertain)
        }
      }
    }finally{if(pending.current===c){pending.current=null;setBusy(false)}}
  }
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
      {draft&&<form className="register-form register-revision-form" data-testid="register-revision-form" onSubmit={saveRevision}>
        <h4>{t.addRevision}</h4>
        <div className="register-revision-context">
          <div>{t.revisionSource}: <bdi>{draft.source.code}</bdi> · {t.version} <bdi>{draft.source.lineage_version}</bdi> · <bdi>{draft.source.progress}%</bdi></div>
          <div>{t.revisionMeeting}: <bdi>{selection.meeting?.reference}</bdi></div>
          <p>{t.revisionNotice}</p>
        </div>
        <label>{t.kind}<select data-testid="revision-kind" value={draft.value.kind} disabled={busy} onChange={e=>changeRevision('kind',e.target.value as RegisterRevisionInput['kind'])}><option value="correction">{t.correction}</option><option value="supersession">{t.supersession}</option></select></label>
        <label>{t.newCode}<input data-testid="revision-code" dir="ltr" value={draft.value.code} required maxLength={80} pattern={"[A-Za-z0-9][A-Za-z0-9._\\-]{0,79}"} disabled={busy} onChange={e=>changeRevision('code',e.target.value)}/></label>
        <label>{t.title}<input data-testid="revision-title" value={draft.value.title} required maxLength={160} disabled={busy} onChange={e=>changeRevision('title',e.target.value)}/></label>
        <label>{t.decision}<textarea data-testid="revision-summary" value={draft.value.summary} required maxLength={2000} disabled={busy} onChange={e=>changeRevision('summary',e.target.value)}/></label>
        <label>{t.due}<input data-testid="revision-date" type="date" min={selection.meeting?.meeting_date} value={draft.value.date} required disabled={busy} onChange={e=>changeRevision('date',e.target.value)}/></label>
        <label>{t.unit}<select data-testid="revision-unit" required value={draft.value.unitId} disabled={busy||unitsFailed||!units.length} onChange={e=>changeRevision('unitId',e.target.value)}><option value="">{t.select}</option>{units.map(unit=><option value={unit.id} key={unit.id}>{lang==='ar'?unit.nameAr:unit.nameEn}</option>)}</select></label>
        <label>{t.authority}<input data-testid="revision-authority" value={draft.value.externalAuthorityReference} required minLength={3} maxLength={160} disabled={busy} onChange={e=>changeRevision('externalAuthorityReference',e.target.value)}/></label>
        <label>{t.reason}<textarea data-testid="revision-reason" value={draft.value.reason} required minLength={3} maxLength={500} disabled={busy} onChange={e=>changeRevision('reason',e.target.value)}/></label>
        <label className="register-revision-confirm"><input data-testid="revision-confirm" type="checkbox" required checked={draft.value.confirmed} disabled={busy||!validRevision} onChange={e=>changeRevision('confirmed',e.target.checked)}/><span>{t.revisionConfirm}</span></label>
        <div className="register-row-actions"><button data-testid="revision-submit" type="submit" disabled={busy||!validRevision||!draft.value.confirmed}>{t.saveRevision}</button><button type="button" disabled={busy} onClick={clear}>{t.cancel}</button></div>
      </form>}
      {resource==='lineage'&&<p className="register-lineage-hint">{t.lineageHint}</p>}
      {data.rows.length===0&&<p>{t.empty}</p>}
      <div className="register-list">
        {resource==='bodies'&&(data.rows as RegisterBody[]).map(row=><article key={row.id} data-testid={'register-body-'+row.code}><div><b dir="ltr">{row.code}</b> · {t[row.kind]}<h4>{lang==='ar'?row.name_ar:row.name_en}</h4></div><button disabled={busy} onClick={()=>navigate('meetings',{body:row})}>{t.open}</button></article>)}
        {resource==='meetings'&&(data.rows as RegisterMeeting[]).map(row=><article key={row.id} data-testid={'register-meeting-'+row.reference}><div><bdi>{row.reference} · {row.meeting_date}</bdi><h4>{row.title}</h4><p>{row.minutes_summary}</p></div><button disabled={busy} onClick={()=>navigate('resolutions',{body:selection.body,meeting:row})}>{t.open}</button></article>)}
        {(resource==='resolutions'||resource==='lineage')&&(data.rows as RegisterResolution[]).map(row=><article key={row.id} className={row.is_current===false?'register-historical':undefined} data-testid={(resource==='lineage'?'register-lineage-':'register-resolution-')+row.code}><div><bdi>{row.code}</bdi><div className="register-version-meta"><span data-testid={'register-version-state-'+row.code} className={row.is_current===true?'register-current-badge':'register-history-badge'}>{row.is_current===true?t.current:row.is_current===false?t.historical:t.unknownVersion}</span>{Number.isInteger(row.lineage_version)&&<span>{t.version} <bdi>{row.lineage_version}</bdi></span>}{row.revision_kind&&<span>{t[row.revision_kind]}</span>}</div><h4>{row.title}</h4><p>{row.decision_text}</p><p>{t.unit}: {lang==='ar'?row.unit_ar:row.unit_en} · {t.due}: <bdi>{row.due_date}</bdi></p><progress max={100} value={row.progress} aria-label={t.progress}/><span data-testid={'register-value-'+row.code} dir="ltr">{row.progress}%</span>{row.overdue&&<p className="register-alert">{t.overdue}</p>}{row.progress===100&&<p>{t.completed}</p>}{row.progress_note&&<p>{t.note}: {row.progress_note}</p>}{resource==='lineage'&&<div className="register-lineage-detail">{row.predecessor_code&&<p>{t.predecessor}: <bdi>{row.predecessor_code}</bdi></p>}{row.successor_code&&<p>{t.successor}: <bdi>{row.successor_code}</bdi></p>}{row.external_authority_reference&&<p>{t.authority}: <bdi>{row.external_authority_reference}</bdi></p>}{row.reason&&<p>{t.reason}: {row.reason}</p>}{row.recorded_at&&<p><bdi>{new Date(row.recorded_at).toLocaleString(lang==='ar'?'ar-SA':'en-GB')}</bdi></p>}</div>}</div>{resource==='resolutions'&&<div className="register-row-actions"><button disabled={busy} onClick={()=>navigate('audit',{...selection,resolution:row})}>{t.history}</button><button disabled={busy} onClick={()=>navigate('lineage',{...selection,resolution:row})}>{t.lineage}</button>{data.canWrite&&row.is_current===true&&row.progress<100&&<button disabled={busy} onClick={()=>begin(row)}>{t.addProgress}</button>}{canRevise(row)&&<button type="button" data-testid={'register-revise-'+row.code} disabled={busy||unitsFailed||!units.length} onClick={()=>beginRevision(row)}>{t.addRevision}</button>}</div>}</article>)}
        {resource==='audit'&&(data.rows as RegisterAudit[]).map(row=><article key={row.id}><div><b>{row.action==='resolution_recorded'?t.recorded:t.updated}</b><p><bdi>{new Date(row.occurred_at).toLocaleString(lang==='ar'?'ar-SA':'en-GB')}</bdi></p><p>{t.before}: {row.before_state?.progress??'—'}% · {t.after}: {row.after_state.progress}%</p>{row.after_state.note&&<p>{row.after_state.note}</p>}</div></article>)}
      </div>
      <div className="register-nav"><button disabled={busy||offset===0} onClick={()=>{clear();setOffset(v=>Math.max(0,v-25))}}>{t.previous}</button><span dir="ltr">{data.rows.length?offset+1:0}–{offset+data.rows.length} / {data.total}</span><button disabled={busy||offset+25>=data.total||offset+25>10000} onClick={()=>{clear();setOffset(v=>v+25)}}>{t.next}</button></div>
    </>}
  </section>
}
