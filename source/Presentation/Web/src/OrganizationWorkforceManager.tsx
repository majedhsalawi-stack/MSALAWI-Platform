import { useEffect, useRef, useState } from 'react'
import type { FormEvent } from 'react'
import { ApiError, createInstitutionalClient } from './institutionalApi'
import type { WorkforceTitleInput, WorkforcePositionInput, WorkforceAssignmentInput, WorkforceSnapshot, WorkforceTitle, WorkforcePosition, WorkforceEvent } from './institutionalApi'

type Client=ReturnType<typeof createInstitutionalClient>
type Language='ar'|'en'
type Editor={kind:'title';id?:string;value:WorkforceTitleInput}|{kind:'position';id?:string;value:WorkforcePositionInput}|{kind:'assignment';id:string;value:WorkforceAssignmentInput}
const words={
  ar:{heading:'إدارة المسميات والمواقع الوظيفية',titles:'المسميات الوظيفية',positions:'المواقع الوظيفية',addTitle:'إضافة مسمى',addPosition:'إضافة موقع',edit:'تعديل',assign:'إسناد موقع',release:'تحرير موقع',save:'حفظ',cancel:'إلغاء',refresh:'تحديث البيانات',search:'بحث بالرمز أو الاسم',code:'الرمز',ar:'المسمى العربي',en:'المسمى الإنجليزي',grade:'الدرجة الوظيفية',unit:'الوحدة التنظيمية',title:'المسمى الوظيفي',active:'نشط',inactive:'غير نشط',vacant:'شاغر',occupied:'مشغول',review:'يتطلب مراجعة',all:'الكل',status:'الحالة',revision:'الإصدار',member:'معرف العضو',assignee:'المسند إليه',select:'اختر',none:'لا توجد نتائج',saved:'تم الحفظ',conflict:'تعارض في الإصدار أو الرمز أو الارتباط. حدّث البيانات وتحقق من المواقع التابعة والإسنادات.',invalid:'تحقق من الحقول المطلوبة.',denied:'الصلاحية غير متاحة أو العضو غير مؤهل للإسناد.',error:'تعذر إكمال الإجراء.',loading:'جارٍ التحميل',readOnly:'عرض فقط',history:'آخر التعديلات',created:'إنشاء',updated:'تعديل',assigned:'إسناد',released:'تحرير',before:'قبل',after:'بعد',actor:'المنفذ',releaseNotice:'تحرير هذا الموقع لا يلغي صلاحيات المستخدم أو عضويته.',assignNotice:'الإسناد لا يمنح المستخدم صلاحيات دخول جديدة.',limited:'تعرض القائمة أول 100 عضو مؤهل فقط. يمكنك إدخال معرف عضو مؤهل من سجل الحوكمة.',hidden:'غير متاح',confirmRelease:'تأكيد تحرير الموقع',confirmAssign:'تأكيد الإسناد',current:'الحالية'},
  en:{heading:'Workforce management',titles:'Job titles',positions:'Positions',addTitle:'Add job title',addPosition:'Add position',edit:'Edit',assign:'Assign position',release:'Release position',save:'Save',cancel:'Cancel',refresh:'Refresh workforce',search:'Search by code or name',code:'Code',ar:'Arabic title',en:'English title',grade:'Job grade',unit:'Organization unit',title:'Job title',active:'Active',inactive:'Inactive',vacant:'Vacant',occupied:'Occupied',review:'Review required',all:'All',status:'Status',revision:'Revision',member:'Member ID',assignee:'Assignee',select:'Select',none:'No records',saved:'Workforce change saved',conflict:'Revision, code or dependency conflict. Refresh and check linked positions and assignments.',invalid:'Check required fields.',denied:'Access unavailable or the member is not eligible.',error:'Unable to complete action.',loading:'Loading',readOnly:'Read only',history:'Recent changes',created:'Created',updated:'Updated',assigned:'Assigned',released:'Released',before:'Before',after:'After',actor:'Actor',releaseNotice:'Releasing this position does not revoke user permissions or membership.',assignNotice:'Assigning a position does not grant new sign-in permissions.',limited:'Only the first 100 eligible members are listed. You may enter an eligible member ID from governance.',hidden:'Unavailable',confirmRelease:'Confirm release',confirmAssign:'Confirm assignment',current:'Current'}
}
export function OrganizationWorkforceManager({client,tenant,lang,refreshKey,onChanged}:{client:Client;tenant:string;lang:Language;refreshKey:number;onChanged:()=>void}) {
  const t=words[lang]
  const [snapshot,setSnapshot]=useState<WorkforceSnapshot|null>(null)
  const [editor,setEditor]=useState<Editor|null>(null)
  const [message,setMessage]=useState('')
  const [error,setError]=useState(false)
  const [loadError,setLoadError]=useState(false)
  const [loading,setLoading]=useState(true)
  const [busy,setBusy]=useState(false)
  const [reload,setReload]=useState(0)
  const [tab,setTab]=useState<'title'|'position'>('title')
  const [query,setQuery]=useState('')
  const [filter,setFilter]=useState('all')
  const pending=useRef<AbortController|null>(null)
  useEffect(()=>{
    const controller=new AbortController()
    setLoading(true);setLoadError(false)
    client.workforceManagement(tenant,controller.signal).then(value=>{
      if(!controller.signal.aborted)setSnapshot(value)
    }).catch(e=>{
      if(!controller.signal.aborted){
        setSnapshot(null)
        if(!(e instanceof ApiError&&[401,403,404].includes(e.status)))setLoadError(true)
      }
    }).finally(()=>{if(!controller.signal.aborted)setLoading(false)})
    return ()=>controller.abort()
  },[client,tenant,refreshKey,reload])
  useEffect(()=>()=>pending.current?.abort(),[client,tenant])
  function start(next:Editor) {setEditor(next);setMessage('');setError(false)}
  function titleEditor(row?:WorkforceTitle):Editor {
    return {kind:'title',id:row?.id,value:row?{code:row.code,nameAr:row.nameAr,nameEn:row.nameEn,grade:row.grade,active:row.active,revision:row.revision}:{code:'',nameAr:'',nameEn:'',grade:null,active:true}}
  }
  function positionEditor(row?:WorkforcePosition):Editor {
    return {kind:'position',id:row?.id,value:row?{code:row.code,unitId:row.unitId,jobTitleId:row.jobTitleId,active:row.active,revision:row.revision}:{code:'',unitId:'',jobTitleId:'',active:true}}
  }
  function assignmentEditor(row:WorkforcePosition):Editor {
    return {kind:'assignment',id:row.id,value:{assigned:!row.assigned,assigneeId:null,revision:row.revision}}
  }
  async function save(e:FormEvent){
    e.preventDefault()
    if(!editor||busy||loading||!snapshot?.canManage)return
    const controller=new AbortController()
    pending.current=controller;setBusy(true);setMessage('');setError(false)
    try{
      if(editor.kind==='title') {
        if(editor.id)await client.updateJobTitle(tenant,editor.id,editor.value,controller.signal)
        else await client.createJobTitle(tenant,editor.value,controller.signal)
      } else if(editor.kind==='position') {
        if(editor.id)await client.updatePosition(tenant,editor.id,editor.value,controller.signal)
        else await client.createPosition(tenant,editor.value,controller.signal)
      } else await client.setPositionAssignment(tenant,editor.id,editor.value,controller.signal)
      if(!controller.signal.aborted){setEditor(null);setMessage(t.saved);setLoading(true);onChanged()}
    }catch(e){
      if(!controller.signal.aborted){
        setError(true)
        setMessage(e instanceof ApiError?e.status===409?t.conflict:e.status===400?t.invalid:e.status===403?t.denied:t.error:t.error)
      }
    }finally{if(!controller.signal.aborted)setBusy(false)}
  }
  if(!snapshot)return loadError?<section className="panel" aria-label={t.heading}><p role="alert">{t.error}</p><button onClick={()=>setReload(v=>v+1)}>{t.refresh}</button></section>:null
  const disabled=busy||loading
  const titleName=(id:string)=>{const r=snapshot.titles.find(x=>x.id===id);return r?(lang==='ar'?r.nameAr:r.nameEn):t.hidden}
  const unitName=(id:string)=>{const r=snapshot.units.find(x=>x.id===id);return r?(lang==='ar'?r.nameAr:r.nameEn):t.hidden}
  const matches=(...values:(string|null)[])=>values.some(value=>value?.toLocaleLowerCase().includes(query.trim().toLocaleLowerCase()))
  const titleRows=snapshot.titles.filter(r=>matches(r.code,r.nameAr,r.nameEn,r.grade)&&(filter==='all'||(r.active?'active':'inactive')===filter))
  const positions=snapshot.positions.filter(r=>matches(r.code,titleName(r.jobTitleId),unitName(r.unitId))&&(filter==='all'||r.occupancy===filter))
  const counts={
    active:snapshot.titles.filter(r=>r.active).length,
    vacant:snapshot.positions.filter(r=>r.occupancy==='vacant').length,
    occupied:snapshot.positions.filter(r=>r.occupancy==='occupied').length,
    review:snapshot.positions.filter(r=>r.occupancy==='review').length
  }
  function changeTab(value:'title'|'position'){setTab(value);setFilter('all');setQuery('');setEditor(null);setMessage('')}
  function auditState(state:WorkforceEvent['before']){
    if(!state)return '—'
    return 'nameAr' in state
      ? `${state.code} · ${lang==='ar'?state.nameAr:state.nameEn} · ${t.grade}: ${state.grade??'—'} · ${state.active?t.active:t.inactive} · ${t.revision} ${state.revision}`
      : `${state.code} · ${state.unitId} · ${state.jobTitleId} · ${state.active?t.active:t.inactive} · ${state.assigned?t.occupied:t.vacant} ${state.assigned?state.assigneeId??t.hidden:''} · ${t.revision} ${state.revision}`
  }
  return <section className="panel" aria-label={t.heading} lang={lang} dir={lang==='ar'?'rtl':'ltr'} aria-busy={loading}>
    <h3>{t.heading}</h3>
    <div className="directory-tabs" aria-label={t.status}>
      <span>{t.titles}: <b>{counts.active}</b></span>
      <span>{t.vacant}: <b data-testid="workforce-vacant">{counts.vacant}</b></span>
      <span>{t.occupied}: <b data-testid="workforce-occupied">{counts.occupied}</b></span>
      <span>{t.review}: <b data-testid="workforce-review">{counts.review}</b></span>
    </div>
    <div className="directory-tabs">
      <button disabled={disabled} aria-pressed={tab==='title'} onClick={()=>changeTab('title')}>{t.titles}</button>
      <button disabled={disabled} aria-pressed={tab==='position'} onClick={()=>changeTab('position')}>{t.positions}</button>
      {snapshot.canManage?<button disabled={disabled} onClick={()=>start(tab==='title'?titleEditor():positionEditor())}>{tab==='title'?t.addTitle:t.addPosition}</button>:<span>{t.readOnly}</span>}
      <button disabled={disabled} onClick={()=>{setEditor(null);setMessage('');setReload(v=>v+1)}}>{t.refresh}</button>
    </div>
    {message&&<p role={error?'alert':'status'}>{message}</p>}
    {editor&&<form onSubmit={save}>
      {editor.kind==='title'&&<>
        <label>{t.code}<input data-testid="job-code" dir="ltr" value={editor.value.code} required maxLength={80} disabled={disabled} onChange={e=>setEditor({...editor,value:{...editor.value,code:e.target.value}})}/></label>
        <label>{t.ar}<input data-testid="job-name-ar" dir="rtl" value={editor.value.nameAr} required maxLength={250} disabled={disabled} onChange={e=>setEditor({...editor,value:{...editor.value,nameAr:e.target.value}})}/></label>
        <label>{t.en}<input data-testid="job-name-en" dir="ltr" value={editor.value.nameEn} required maxLength={250} disabled={disabled} onChange={e=>setEditor({...editor,value:{...editor.value,nameEn:e.target.value}})}/></label>
        <label>{t.grade}<input data-testid="job-grade" value={editor.value.grade??''} maxLength={40} disabled={disabled} onChange={e=>setEditor({...editor,value:{...editor.value,grade:e.target.value||null}})}/></label>
        {editor.id&&<label><input data-testid="job-active" type="checkbox" checked={editor.value.active??true} disabled={disabled} onChange={e=>setEditor({...editor,value:{...editor.value,active:e.target.checked}})}/>{t.active}</label>}
      </>}
      {editor.kind==='position'&&<>
        <label>{t.code}<input data-testid="position-code" dir="ltr" value={editor.value.code} required maxLength={80} disabled={disabled} onChange={e=>setEditor({...editor,value:{...editor.value,code:e.target.value}})}/></label>
        <label>{t.unit}<select data-testid="position-unit" required value={editor.value.unitId} disabled={disabled} onChange={e=>setEditor({...editor,value:{...editor.value,unitId:e.target.value}})}>
          <option value="">{t.select}</option>{snapshot.units.filter(r=>r.active||r.id===editor.value.unitId).map(r=><option key={r.id} value={r.id}>{r.code} — {lang==='ar'?r.nameAr:r.nameEn}</option>)}
        </select></label>
        <label>{t.title}<select data-testid="position-title" required value={editor.value.jobTitleId} disabled={disabled} onChange={e=>setEditor({...editor,value:{...editor.value,jobTitleId:e.target.value}})}>
          <option value="">{t.select}</option>{snapshot.titles.filter(r=>r.active||r.id===editor.value.jobTitleId).map(r=><option key={r.id} value={r.id}>{r.code} — {lang==='ar'?r.nameAr:r.nameEn}</option>)}
        </select></label>
        {editor.id&&<label><input data-testid="position-active" type="checkbox" checked={editor.value.active??true} disabled={disabled} onChange={e=>setEditor({...editor,value:{...editor.value,active:e.target.checked}})}/>{t.active}</label>}
      </>}
      {editor.kind==='assignment'&&<>
        <p>{editor.value.assigned?t.assignNotice:t.releaseNotice}</p>
        {editor.value.assigned&&<>
          <label>{t.member}<input data-testid="position-assignee" dir="ltr" list="workforce-candidates" required pattern="[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}" value={editor.value.assigneeId??''} disabled={disabled} onChange={e=>setEditor({...editor,value:{...editor.value,assigneeId:e.target.value||null}})}/></label>
          <datalist id="workforce-candidates">{snapshot.candidates.map(r=><option key={r.userId} value={r.userId}>{r.subject}</option>)}</datalist>
          {snapshot.candidateTotal>snapshot.candidateLimit&&<p>{t.limited}</p>}
        </>}
      </>}
      <button type="submit" disabled={disabled}>{editor.kind==='assignment'?(editor.value.assigned?t.confirmAssign:t.confirmRelease):t.save}</button>
      <button type="button" disabled={disabled} onClick={()=>{setEditor(null);setMessage('')}}>{t.cancel}</button>
    </form>}
    <label>{t.search}<input value={query} onChange={e=>setQuery(e.target.value)}/></label>
    <label>{t.status}<select value={filter} onChange={e=>setFilter(e.target.value)}>
      {(tab==='title'?['all','active','inactive'] as const:['all','vacant','occupied','review','inactive'] as const).map(v=><option key={v} value={v}>{t[v]}</option>)}
    </select></label>
    {tab==='title'?<div className="table-wrap"><table><thead><tr>{[t.code,t.ar,t.en,t.grade,t.status,t.revision,t.edit].map(x=><th scope="col" key={x}>{x}</th>)}</tr></thead>
      <tbody>{titleRows.map(r=><tr key={r.id} data-testid={'workforce-title-'+r.code}>
        <td dir="ltr">{r.code}</td><td dir="rtl">{r.nameAr}</td><td dir="ltr">{r.nameEn}</td><td>{r.grade??'—'}</td><td>{r.active?t.active:t.inactive}</td><td>{r.revision}</td>
        <td>{snapshot.canManage&&<button disabled={disabled} onClick={()=>start(titleEditor(r))}>{t.edit}</button>}</td>
      </tr>)}</tbody></table>{titleRows.length===0&&<p>{t.none}</p>}</div>:<div className="table-wrap"><table><thead><tr>{[t.code,t.unit,t.title,t.status,t.assignee,t.revision,t.edit].map(x=><th scope="col" key={x}>{x}</th>)}</tr></thead>
      <tbody>{positions.map(r=><tr key={r.id} data-testid={'workforce-position-'+r.code}>
        <td dir="ltr">{r.code}</td><td>{unitName(r.unitId)}</td><td>{titleName(r.jobTitleId)}</td><td>{t[r.occupancy]}</td>
        <td dir="ltr">{r.assigned?r.assigneeId??t.hidden:'—'}</td><td>{r.revision}</td>
        <td>{snapshot.canManage&&<><button disabled={disabled} onClick={()=>start(positionEditor(r))}>{t.edit}</button>
        {(r.active||r.assigned)&&<button disabled={disabled} onClick={()=>start(assignmentEditor(r))}>{r.assigned?t.release:t.assign}</button>}</>}</td>
      </tr>)}</tbody></table>{positions.length===0&&<p>{t.none}</p>}</div>}
    <h4>{t.history} ({snapshot.eventLimit})</h4>
    <div className="table-wrap"><table><thead><tr><th scope="col">{t.status}</th><th scope="col">{t.code}</th><th scope="col">{t.actor}</th><th scope="col">{t.before} / {t.after}</th></tr></thead>
      <tbody>{snapshot.events.map(e=><tr key={e.id} data-testid="workforce-event"><td>{t[e.action]} · {new Date(e.occurredAt).toLocaleString(lang==='ar'?'ar-SA':'en-GB')}</td>
      <td dir="ltr">{e.after.code}</td><td dir="ltr">{e.actorId??t.hidden}</td><td><details><summary>{t.before} / {t.after}</summary><p>{t.before}: {auditState(e.before)}</p><p>{t.after}: {auditState(e.after)}</p></details></td></tr>)}</tbody>
    </table></div>
  </section>
}
