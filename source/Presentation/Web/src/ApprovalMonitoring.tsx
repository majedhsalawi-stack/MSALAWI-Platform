import {useEffect,useRef,useState} from 'react'
import type {FormEvent} from 'react'
import {ApiError,createInstitutionalClient} from './institutionalApi'
import type {ApprovalMonitorSnapshot,ApprovalMonitorScope,ApprovalMonitorRow,ApprovalState,ApprovalDecision,ApprovalDecisionInput} from './institutionalApi'
type Client=ReturnType<typeof createInstitutionalClient>
type Lang='ar'|'en'
const words={
 ar:{heading:'متابعة العمليات والمهام',visibleTotal:'الطلبات المتاحة',awaitingReview:'قيد المراجعة',awaitingApproval:'قيد الاعتماد',approved:'معتمدة',returned:'معادة',rejected:'مرفوضة',overdue:'تجاوزت حد المتابعة',actionable:'مهام تتطلب إجرائي',scope:'نطاق العرض',all:'الكل',mine:'طلباتي',actionableScope:'مهامي',state:'الحالة',search:'بحث بالعنوان أو رمز المسار',apply:'بحث',refresh:'تحديث المتابعة',code:'المسار',subject:'الطلب',age:'عمر المرحلة بالساعات',details:'التفاصيل',decision:'الإجراء',submitted:'قيد المراجعة',reviewed:'قيد الاعتماد',previous:'السابق',next:'التالي',threshold:'حد المتابعة بالساعات',empty:'لا توجد نتائج',review:'إقرار المراجعة',return:'إعادة الطلب',approve:'اعتماد الطلب',reject:'رفض الطلب',note:'الملاحظات',confirm:'تأكيد القرار',cancel:'إلغاء',saved:'تم حفظ القرار',error:'تعذر تنفيذ الإجراء. حدّث البيانات وتحقق من الصلاحية والحالة.',stale:'تغيرت حالة الطلب أو الإصدار، حدّث القائمة.',reviewNote:'ملاحظات المراجعة',decisionNote:'ملاحظات الاعتماد',reason:'السبب إلزامي عند الإعادة أو الرفض.',snapshot:'آخر تحديث'},
 en:{heading:'Operations monitoring',visibleTotal:'Visible requests',awaitingReview:'Awaiting review',awaitingApproval:'Awaiting approval',approved:'Approved',returned:'Returned',rejected:'Rejected',overdue:'Beyond monitoring threshold',actionable:'My actionable tasks',scope:'Scope',all:'All',mine:'My requests',actionableScope:'My tasks',state:'Status',search:'Search subject or policy code',apply:'Search',refresh:'Refresh monitoring',code:'Policy',subject:'Request',age:'Stage age (hours)',details:'Details',decision:'Action',submitted:'Awaiting review',reviewed:'Awaiting approval',previous:'Previous',next:'Next',threshold:'Monitoring threshold (hours)',empty:'No results',review:'Complete review',return:'Return request',approve:'Approve request',reject:'Reject request',note:'Notes',confirm:'Confirm decision',cancel:'Cancel',saved:'Decision saved',error:'Unable to complete action. Refresh and verify permissions and state.',stale:'The request state or revision changed. Refresh the list.',reviewNote:'Review notes',decisionNote:'Approval notes',reason:'A reason is required for return or rejection.',snapshot:'Last updated'}
}
export function ApprovalMonitoring({client,tenant,lang,refreshKey,onChanged}:{client:Client;tenant:string;lang:Lang;refreshKey:number;onChanged:()=>void}){
  const t=words[lang]
  const [data,setData]=useState<ApprovalMonitorSnapshot|null>(null)
  const [scope,setScope]=useState<ApprovalMonitorScope>('all')
  const [state,setState]=useState<'all'|ApprovalState>('all')
  const [draftQuery,setDraftQuery]=useState('')
  const [query,setQuery]=useState('')
  const [offset,setOffset]=useState(0)
  const [reload,setReload]=useState(0)
  const [loading,setLoading]=useState(true)
  const [loadError,setLoadError]=useState(false)
  const [busy,setBusy]=useState(false)
  const [editor,setEditor]=useState<{id:string;input:ApprovalDecisionInput}|null>(null)
  const [message,setMessage]=useState('')
  const [error,setError]=useState(false)
  const pending=useRef<AbortController|null>(null)
  useEffect(()=>{
    const controller=new AbortController()
    setLoading(true);setLoadError(false)
    client.approvalMonitoring(tenant,scope,state,query,offset,controller.signal)
      .then(value=>{if(!controller.signal.aborted)setData(value)})
      .catch(e=>{if(!controller.signal.aborted){setData(null);setLoadError(!(e instanceof ApiError&&[401,403,404].includes(e.status)))}})
      .finally(()=>{if(!controller.signal.aborted)setLoading(false)})
    return ()=>controller.abort()
  },[client,tenant,scope,state,query,offset,refreshKey,reload])
  useEffect(()=>()=>pending.current?.abort(),[client,tenant])
  function begin(r:ApprovalMonitorRow,decision:ApprovalDecision){setEditor({id:r.id,input:{decision,note:'',revision:r.revision}});setMessage('');setError(false)}
  async function decide(e:FormEvent){
    e.preventDefault()
    if(!editor||busy||loading||!data?.canWrite)return
    const controller=new AbortController();pending.current=controller;setBusy(true);setError(false);setMessage('')
    try{
      await client.decideApprovalRequest(tenant,editor.id,editor.input,controller.signal)
      if(!controller.signal.aborted){setEditor(null);setMessage(t.saved);setLoading(true);onChanged()}
    }catch(e){
      if(!controller.signal.aborted){setError(true);setMessage(e instanceof ApiError&&e.status===409?t.stale:t.error)}
    }finally{if(!controller.signal.aborted)setBusy(false)}
  }
  if(!data)return loadError?<section className="panel" aria-label={t.heading}><p role="alert">{t.error}</p><button onClick={()=>setReload(v=>v+1)}>{t.refresh}</button></section>:null
  const disabled=loading||busy
  const actions:Record<ApprovalDecision,string>={reviewed:t.review,returned:t.return,approved:t.approve,rejected:t.reject}
  const metrics=['visibleTotal','awaitingReview','awaitingApproval','approved','returned','rejected','overdue','actionable'] as const
  const states:('all'|ApprovalState)[]=['all','submitted','reviewed','approved','returned','rejected']
  function clear(){setEditor(null);setMessage('');setError(false)}
  return <section className="panel" aria-label={t.heading} aria-busy={loading} lang={lang} dir={lang==='ar'?'rtl':'ltr'}>
    <h3>{t.heading}</h3>
    <div className="directory-tabs">{metrics.map(key=><span key={key}>{t[key]}: <b data-testid={'monitor-'+key}>{data.metrics[key]}</b></span>)}</div>
    <p>{t.threshold}: <b>{data.thresholdHours}</b> · {t.snapshot}: {new Date(data.snapshotAt).toLocaleString(lang==='ar'?'ar-SA':'en-GB')}</p>
    <form onSubmit={e=>{e.preventDefault();clear();setOffset(0);setQuery(draftQuery.trim());setReload(v=>v+1)}}>
      <label>{t.scope}<select data-testid="monitor-scope" value={scope} disabled={disabled} onChange={e=>{clear();setOffset(0);setScope(e.target.value as ApprovalMonitorScope)}}><option value="all">{t.all}</option><option value="mine">{t.mine}</option><option value="actionable">{t.actionableScope}</option></select></label>
      <label>{t.state}<select data-testid="monitor-state" value={state} disabled={disabled} onChange={e=>{clear();setOffset(0);setState(e.target.value as 'all'|ApprovalState)}}>{states.map(s=><option key={s} value={s}>{t[s]}</option>)}</select></label>
      <label>{t.search}<input data-testid="monitor-query" maxLength={160} value={draftQuery} disabled={disabled} onChange={e=>setDraftQuery(e.target.value)}/></label>
      <button type="submit" disabled={disabled}>{t.apply}</button><button type="button" disabled={disabled} onClick={()=>{clear();setReload(v=>v+1)}}>{t.refresh}</button>
    </form>
    {message&&<p role={error?'alert':'status'}>{message}</p>}
    {editor&&<form onSubmit={decide}>
      <p>{actions[editor.input.decision]}</p>
      <label>{t.note}<textarea data-testid="monitor-decision-note" value={editor.input.note} required={['returned','rejected'].includes(editor.input.decision)} minLength={['returned','rejected'].includes(editor.input.decision)?3:0} maxLength={500} disabled={disabled} onChange={e=>setEditor({...editor,input:{...editor.input,note:e.target.value}})}/></label>
      {['returned','rejected'].includes(editor.input.decision)&&<p>{t.reason}</p>}
      <button disabled={disabled} type="submit">{t.confirm}</button><button disabled={disabled} type="button" onClick={()=>setEditor(null)}>{t.cancel}</button>
    </form>}
    <div className="table-wrap"><table><thead><tr>{[t.code,t.subject,t.state,t.age,t.details,t.decision].map(x=><th key={x} scope="col">{x}</th>)}</tr></thead>
      <tbody>{data.rows.map(r=><tr key={r.id} data-testid={'monitor-request-'+r.id}>
        <td dir="ltr">{r.policyCode}</td><td>{r.subject}</td><td>{t[r.state]}</td><td>{r.ageHours??'—'}{r.overdue&&<p>{t.overdue}</p>}</td>
        <td><details><summary>{t.details}</summary><p>{r.details}</p>{r.reviewNote&&<p>{t.reviewNote}: {r.reviewNote}</p>}{r.decisionNote&&<p>{t.decisionNote}: {r.decisionNote}</p>}</details></td>
        <td>{data.canWrite&&r.canReview&&<><button disabled={disabled} onClick={()=>begin(r,'reviewed')}>{t.review}</button><button disabled={disabled} onClick={()=>begin(r,'returned')}>{t.return}</button></>}
        {data.canWrite&&r.canApprove&&<><button disabled={disabled} onClick={()=>begin(r,'approved')}>{t.approve}</button><button disabled={disabled} onClick={()=>begin(r,'rejected')}>{t.reject}</button></>}</td>
      </tr>)}</tbody></table>{data.rows.length===0&&<p>{t.empty}</p>}</div>
    <div className="directory-tabs">
      <button disabled={disabled||offset===0} onClick={()=>{clear();setOffset(v=>Math.max(0,v-data.pageSize))}}>{t.previous}</button>
      <span data-testid="monitor-page">{data.rows.length?data.offset+1:0}–{data.offset+data.rows.length} / {data.filteredTotal}</span>
      <button disabled={disabled||offset+data.pageSize>=data.filteredTotal||offset+data.pageSize>10000} onClick={()=>{clear();setOffset(v=>v+data.pageSize)}}>{t.next}</button>
    </div>
  </section>
}
