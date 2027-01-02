import {useEffect,useRef,useState} from 'react'
import type {FormEvent} from 'react'
import {ApiError,createInstitutionalClient} from './institutionalApi'
import type {ApprovalSnapshot,ApprovalPolicyInput,ApprovalPolicy,ApprovalDelegationInput,ApprovalRequestInput,ApprovalRequest,ApprovalDecisionInput,ApprovalDecision} from './institutionalApi'

type Client=ReturnType<typeof createInstitutionalClient>
type Lang='ar'|'en'
type Editor={kind:'policy';value:ApprovalPolicyInput}|{kind:'delegation';value:ApprovalDelegationInput}|{kind:'request';value:ApprovalRequestInput}|{kind:'decision';id:string;value:ApprovalDecisionInput}|{kind:'status';id:string;active:boolean;revision:number}|{kind:'revoke';id:string}
const text={
 ar:{heading:'مسارات الاعتماد المؤسسي',matrix:'مصفوفة المسؤوليات',requests:'الطلبات الإدارية',delegations:'التفويضات المؤقتة',history:'سجل الإجراءات',addPolicy:'إضافة مسار',addDelegation:'إضافة تفويض',submit:'إرسال طلب',refresh:'تحديث الاعتمادات',save:'حفظ',confirm:'تأكيد',cancel:'إلغاء',code:'الرمز',nameAr:'الاسم العربي',nameEn:'الاسم الإنجليزي',requester:'مقدم الطلب',reviewer:'المراجع',approver:'المعتمد',policy:'المسار',stage:'المرحلة',member:'معرف العضو',hours:'مدة التفويض بالساعات (1–168)',review:'المراجعة',approve:'الاعتماد',subject:'عنوان الطلب',details:'تفاصيل إدارية',note:'الملاحظات',status:'الحالة',revision:'الإصدار',active:'نشط',inactive:'متوقف',ready:'جاهز',blocked:'مسؤوليات غير مكتملة',activate:'تفعيل المسار',deactivate:'إيقاف استقبال الطلبات',revoke:'إلغاء التفويض',effective:'ساري',expired:'غير ساري',principal:'المسؤول الأصلي',delegate:'المفوض إليه',until:'ينتهي في',submitted:'قيد المراجعة',reviewed:'قيد الاعتماد',returned:'معاد',approved:'معتمد',rejected:'مرفوض',reviewAction:'إقرار المراجعة',returnAction:'إعادة الطلب',approveAction:'اعتماد الطلب',rejectAction:'رفض الطلب',saved:'تم حفظ الإجراء',invalid:'تحقق من البيانات المطلوبة.',forbidden:'الصلاحية غير متاحة أو تغيرت.',conflict:'تعارض في المسؤوليات أو حالة الطلب أو الإصدار. حدّث البيانات وتحقق قبل المحاولة.',error:'تعذر تنفيذ الإجراء.',empty:'لا توجد سجلات',select:'اختر',limited:'تعرض أحدث 50 طلبًا متاحًا، مع تقديم المهام التي تتطلب إجراء.',policyInfo:'المواقع الثلاثة يجب أن تكون مشغولة بأعضاء مختلفين. تغيير المصفوفة يتطلب مسارًا جديدًا.',delegateInfo:'التفويض لهذه المرحلة فقط، وينتهي تلقائيًا دون منح صلاحيات دخول.',stopInfo:'إيقاف المسار يمنع الطلبات الجديدة فقط؛ تبقى الطلبات السابقة قابلة للإكمال.',requestInfo:'طلبات إدارية تجريبية دون معلومات شخصية حساسة أو معاملات مالية أو طبية.',reason:'السبب إلزامي عند الإعادة أو الرفض.',actor:'المنفذ',policy_created:'إنشاء مسار',policy_status:'تغيير حالة المسار',delegated:'تفويض',revoked:'إلغاء تفويض',before:'قبل',after:'بعد',unavailable:'غير متاح'},
 en:{heading:'Institutional approval workflow',matrix:'Responsibility matrix',requests:'Administrative requests',delegations:'Temporary delegations',history:'Action history',addPolicy:'Add policy',addDelegation:'Add delegation',submit:'Submit request',refresh:'Refresh approvals',save:'Save',confirm:'Confirm',cancel:'Cancel',code:'Code',nameAr:'Arabic name',nameEn:'English name',requester:'Requester',reviewer:'Reviewer',approver:'Approver',policy:'Policy',stage:'Stage',member:'Member ID',hours:'Duration in hours (1–168)',review:'Review',approve:'Approval',subject:'Request subject',details:'Administrative details',note:'Notes',status:'Status',revision:'Revision',active:'Active',inactive:'Stopped',ready:'Ready',blocked:'Responsibilities unavailable',activate:'Enable policy',deactivate:'Stop new requests',revoke:'Revoke delegation',effective:'Effective',expired:'Not effective',principal:'Original incumbent',delegate:'Delegate',until:'Expires at',submitted:'Awaiting review',reviewed:'Awaiting approval',returned:'Returned',approved:'Approved',rejected:'Rejected',reviewAction:'Complete review',returnAction:'Return request',approveAction:'Approve request',rejectAction:'Reject request',saved:'Approval action saved',invalid:'Check required fields.',forbidden:'Access is unavailable or has changed.',conflict:'Responsibility, state or revision conflict. Refresh and verify before retrying.',error:'Unable to complete action.',empty:'No records',select:'Select',limited:'Latest 50 accessible requests; actionable tasks appear first.',policyInfo:'Three distinct occupied positions are required. Replacing responsibilities requires a new policy.',delegateInfo:'Delegation is limited to this stage, expires automatically and grants no sign-in permissions.',stopInfo:'Stopping the policy prevents new requests; existing requests may still be completed.',requestInfo:'Synthetic administrative requests only; no sensitive personal, financial or medical data.',reason:'A reason is required when returning or rejecting.',actor:'Actor',policy_created:'Policy created',policy_status:'Policy status changed',delegated:'Delegated',revoked:'Delegation revoked',before:'Before',after:'After',unavailable:'Unavailable'}
}
export function OrganizationApprovalWorkflow({client,tenant,lang,refreshKey,onChanged}:{client:Client;tenant:string;lang:Lang;refreshKey:number;onChanged:()=>void}) {
  const t=text[lang]
  const [snapshot,setSnapshot]=useState<ApprovalSnapshot|null>(null)
  const [editor,setEditor]=useState<Editor|null>(null)
  const [tab,setTab]=useState<'matrix'|'requests'|'delegations'|'history'>('matrix')
  const [reload,setReload]=useState(0)
  const [loading,setLoading]=useState(true)
  const [busy,setBusy]=useState(false)
  const [message,setMessage]=useState('')
  const [error,setError]=useState(false)
  const [loadError,setLoadError]=useState(false)
  const pending=useRef<AbortController|null>(null)
  useEffect(()=>{
    const controller=new AbortController()
    setLoading(true);setLoadError(false)
    client.approvalWorkflow(tenant,controller.signal).then(result=>{if(!controller.signal.aborted)setSnapshot(result)})
      .catch(e=>{if(!controller.signal.aborted){setSnapshot(null);setLoadError(!(e instanceof ApiError&&[401,403,404].includes(e.status)))}})
      .finally(()=>{if(!controller.signal.aborted)setLoading(false)})
    return ()=>controller.abort()
  },[client,tenant,refreshKey,reload])
  useEffect(()=>()=>pending.current?.abort(),[client,tenant])
  function start(next:Editor){setEditor(next);setMessage('');setError(false)}
  async function save(e:FormEvent){
    e.preventDefault()
    if(!editor||busy||loading||!snapshot?.canWrite)return
    const controller=new AbortController()
    pending.current=controller;setBusy(true);setMessage('');setError(false)
    try{
      switch(editor.kind){
        case 'policy':await client.createApprovalPolicy(tenant,editor.value,controller.signal);break
        case 'delegation':await client.createApprovalDelegation(tenant,editor.value,controller.signal);break
        case 'request':await client.submitApprovalRequest(tenant,editor.value,controller.signal);break
        case 'decision':await client.decideApprovalRequest(tenant,editor.id,editor.value,controller.signal);break
        case 'status':await client.setApprovalPolicyStatus(tenant,editor.id,editor.active,editor.revision,controller.signal);break
        case 'revoke':await client.revokeApprovalDelegation(tenant,editor.id,controller.signal);break
      }
      if(!controller.signal.aborted){
        if(editor.kind==='request'||editor.kind==='decision')setTab('requests')
        setEditor(null);setMessage(t.saved);setLoading(true);onChanged()
      }
    }catch(e){
      if(!controller.signal.aborted){setError(true);setMessage(e instanceof ApiError?e.status===409?t.conflict:e.status===403?t.forbidden:e.status===400?t.invalid:t.error:t.error)}
    }finally{if(!controller.signal.aborted)setBusy(false)}
  }
  if(!snapshot)return loadError?<section className="panel" aria-label={t.heading}><p role="alert">{t.error}</p><button onClick={()=>setReload(v=>v+1)}>{t.refresh}</button></section>:null
  const disabled=busy||loading
  const canWrite=snapshot.canWrite
  const manager=snapshot.isManager
  const policyName=(id:string)=>{const r=snapshot.policies.find(p=>p.id===id);return r?r.code:id}
  const positionName=(id:string)=>snapshot.positions.find(p=>p.id===id)?.code??id
  const time=(value:string)=>new Date(value).toLocaleString(lang==='ar'?'ar-SA':'en-GB')
  const newPolicy=()=>start({kind:'policy',value:{code:'',nameAr:'',nameEn:'',requesterPositionId:'',reviewerPositionId:'',approverPositionId:''}})
  const newRequest=(p:ApprovalPolicy)=>start({kind:'request',value:{policyId:p.id,subject:'',details:''}})
  const decision=(r:ApprovalRequest,d:ApprovalDecision)=>start({kind:'decision',id:r.id,value:{decision:d,note:'',revision:r.revision}})
  const actions:Record<ApprovalDecision,string>={reviewed:t.reviewAction,returned:t.returnAction,approved:t.approveAction,rejected:t.rejectAction}
  const tabKeys:('matrix'|'requests'|'delegations'|'history')[]=manager?['matrix','requests','delegations','history']:['matrix','requests']
  const activeTab=tabKeys.includes(tab)?tab:'matrix'
  return <section className="panel" aria-label={t.heading} aria-busy={loading} lang={lang} dir={lang==='ar'?'rtl':'ltr'}>
    <h3>{t.heading}</h3>
    <div className="directory-tabs">
      {tabKeys.map(key=><button key={key} disabled={disabled} aria-pressed={activeTab===key} onClick={()=>{setTab(key);setEditor(null);setMessage('')}}>{t[key]}</button>)}
      <button disabled={disabled} onClick={()=>{setEditor(null);setMessage('');setReload(v=>v+1)}}>{t.refresh}</button>
    </div>
    {message&&<p role={error?'alert':'status'}>{message}</p>}
    {activeTab==='matrix'&&manager&&canWrite&&<button disabled={disabled} onClick={newPolicy}>{t.addPolicy}</button>}
    {activeTab==='delegations'&&manager&&canWrite&&<button disabled={disabled} onClick={()=>start({kind:'delegation',value:{policyId:'',stage:'review',delegateId:'',hours:24}})}>{t.addDelegation}</button>}
    {editor&&<form onSubmit={save}>
      {editor.kind==='policy'&&<>
        <p>{t.policyInfo}</p>
        <label>{t.code}<input data-testid="approval-policy-code" required maxLength={80} dir="ltr" value={editor.value.code} disabled={disabled} onChange={e=>setEditor({...editor,value:{...editor.value,code:e.target.value}})}/></label>
        <label>{t.nameAr}<input data-testid="approval-policy-ar" required maxLength={250} dir="rtl" value={editor.value.nameAr} disabled={disabled} onChange={e=>setEditor({...editor,value:{...editor.value,nameAr:e.target.value}})}/></label>
        <label>{t.nameEn}<input data-testid="approval-policy-en" required maxLength={250} dir="ltr" value={editor.value.nameEn} disabled={disabled} onChange={e=>setEditor({...editor,value:{...editor.value,nameEn:e.target.value}})}/></label>
        {(['requesterPositionId','reviewerPositionId','approverPositionId'] as const).map((key,i)=><label key={key}>{[t.requester,t.reviewer,t.approver][i]}<select required data-testid={'approval-'+key} value={editor.value[key]} disabled={disabled} onChange={e=>setEditor({...editor,value:{...editor.value,[key]:e.target.value}})}>
          <option value="">{t.select}</option>{snapshot.positions.map(p=><option key={p.id} value={p.id}>{p.code} — {p.assigneeId}</option>)}
        </select></label>)}
      </>}
      {editor.kind==='delegation'&&<>
        <p>{t.delegateInfo}</p>
        <label>{t.policy}<select required data-testid="approval-delegation-policy" value={editor.value.policyId} disabled={disabled} onChange={e=>setEditor({...editor,value:{...editor.value,policyId:e.target.value}})}><option value="">{t.select}</option>{snapshot.policies.map(p=><option key={p.id} value={p.id}>{p.code}</option>)}</select></label>
        <label>{t.stage}<select data-testid="approval-delegation-stage" value={editor.value.stage} disabled={disabled} onChange={e=>setEditor({...editor,value:{...editor.value,stage:e.target.value as 'review'|'approve'}})}><option value="review">{t.review}</option><option value="approve">{t.approve}</option></select></label>
        <label>{t.member}<input data-testid="approval-delegate" required dir="ltr" list="approval-candidates" value={editor.value.delegateId} disabled={disabled} onChange={e=>setEditor({...editor,value:{...editor.value,delegateId:e.target.value}})}/></label>
        <datalist id="approval-candidates">{snapshot.candidates.map(c=><option value={c.userId} key={c.userId}>{c.subject}</option>)}</datalist>
        <label>{t.hours}<input data-testid="approval-hours" required type="number" min={1} max={168} step={1} value={editor.value.hours} disabled={disabled} onChange={e=>setEditor({...editor,value:{...editor.value,hours:Number(e.target.value)}})}/></label>
      </>}
      {editor.kind==='request'&&<>
        <p>{t.requestInfo}</p>
        <label>{t.subject}<input data-testid="approval-request-subject" required maxLength={160} value={editor.value.subject} disabled={disabled} onChange={e=>setEditor({...editor,value:{...editor.value,subject:e.target.value}})}/></label>
        <label>{t.details}<textarea data-testid="approval-request-details" required maxLength={1000} value={editor.value.details} disabled={disabled} onChange={e=>setEditor({...editor,value:{...editor.value,details:e.target.value}})}/></label>
      </>}
      {editor.kind==='decision'&&<>
        <p>{actions[editor.value.decision]}</p>
        <label>{t.note}<textarea data-testid="approval-decision-note" required={['returned','rejected'].includes(editor.value.decision)} minLength={['returned','rejected'].includes(editor.value.decision)?3:0} maxLength={500} value={editor.value.note} disabled={disabled} onChange={e=>setEditor({...editor,value:{...editor.value,note:e.target.value}})}/></label><p>{t.reason}</p>
      </>}
      {editor.kind==='status'&&<p>{editor.active?t.activate:t.stopInfo}</p>}
      {editor.kind==='revoke'&&<p>{t.revoke}</p>}
      <button type="submit" disabled={disabled}>{['decision','status','revoke'].includes(editor.kind)?t.confirm:t.save}</button>
      <button type="button" disabled={disabled} onClick={()=>setEditor(null)}>{t.cancel}</button>
    </form>}
    {activeTab==='matrix'&&<div className="table-wrap"><table>
      <thead><tr>{[t.code,t.policy,t.requester,t.reviewer,t.approver,t.status,t.revision].map(x=><th key={x} scope="col">{x}</th>)}<th scope="col">{t.confirm}</th></tr></thead>
      <tbody>{snapshot.policies.map(p=><tr key={p.id} data-testid={'approval-policy-'+p.code}>
        <td dir="ltr">{p.code}</td><td>{lang==='ar'?p.nameAr:p.nameEn}</td><td>{positionName(p.requesterPositionId)}</td><td>{positionName(p.reviewerPositionId)}</td><td>{positionName(p.approverPositionId)}</td>
        <td>{p.active?(p.ready?t.ready:t.blocked):t.inactive}</td><td>{p.revision}</td><td>
          {canWrite&&p.canSubmit&&<button disabled={disabled} onClick={()=>newRequest(p)}>{t.submit}</button>}
          {canWrite&&manager&&<button disabled={disabled} onClick={()=>start({kind:'status',id:p.id,active:!p.active,revision:p.revision})}>{p.active?t.deactivate:t.activate}</button>}
        </td></tr>)}</tbody></table>{snapshot.policies.length===0&&<p>{t.empty}</p>}</div>}
    {activeTab==='requests'&&<><p>{t.limited} ({snapshot.requests.length}/{snapshot.requestTotal})</p>
      <div className="table-wrap"><table><thead><tr>{[t.policy,t.subject,t.status,t.revision,t.details,t.confirm].map(x=><th key={x} scope="col">{x}</th>)}</tr></thead>
        <tbody>{snapshot.requests.map(r=><tr key={r.id} data-testid={'approval-request-'+r.id}>
          <td>{r.policyCode}</td><td>{r.subject}</td><td>{t[r.state]}</td><td>{r.revision}</td><td><details><summary>{t.details}</summary>
            <p>{r.details}</p><p>{t.requester}: {r.requesterId??t.unavailable} · {time(r.createdAt)}</p>
            {r.reviewedAt&&<p>{t.reviewer}: {r.reviewerId??t.unavailable} · {time(r.reviewedAt)} · {r.reviewNote??'—'}</p>}
            {r.decidedAt&&<p>{t.approver}: {r.approverId??t.unavailable} · {time(r.decidedAt)} · {r.decisionNote??'—'}</p>}
          </details></td><td>
            {canWrite&&r.canReview&&<><button disabled={disabled} onClick={()=>decision(r,'reviewed')}>{t.reviewAction}</button><button disabled={disabled} onClick={()=>decision(r,'returned')}>{t.returnAction}</button></>}
            {canWrite&&r.canApprove&&<><button disabled={disabled} onClick={()=>decision(r,'approved')}>{t.approveAction}</button><button disabled={disabled} onClick={()=>decision(r,'rejected')}>{t.rejectAction}</button></>}
          </td></tr>)}</tbody></table>{snapshot.requests.length===0&&<p>{t.empty}</p>}</div></>}
    {activeTab==='delegations'&&manager&&<div className="table-wrap"><table><thead><tr>{[t.policy,t.stage,t.principal,t.delegate,t.until,t.status,t.confirm].map(x=><th key={x} scope="col">{x}</th>)}</tr></thead>
      <tbody>{snapshot.delegations.map(d=><tr key={d.id} data-testid={'approval-delegation-'+d.id}><td>{policyName(d.policyId)}</td><td>{t[d.stage]}</td><td dir="ltr">{d.principalId??t.unavailable}</td><td dir="ltr">{d.delegateId??t.unavailable}</td><td>{time(d.endsAt)}</td><td>{d.effective?t.effective:t.expired}</td><td>{canWrite&&!d.revokedAt&&<button disabled={disabled} onClick={()=>start({kind:'revoke',id:d.id})}>{t.revoke}</button>}</td></tr>)}</tbody></table>{snapshot.delegations.length===0&&<p>{t.empty}</p>}</div>}
    {activeTab==='history'&&manager&&<div className="table-wrap"><table><thead><tr>{[t.policy,t.status,t.actor,t.before+' / '+t.after].map(x=><th key={x} scope="col">{x}</th>)}</tr></thead>
      <tbody>{snapshot.events.map(e=><tr key={e.id}><td>{policyName(e.policyId)}</td><td>{t[e.action]} · {time(e.occurredAt)}</td><td dir="ltr">{e.actorId??t.unavailable}</td><td><details><summary>{t.before} / {t.after}</summary><pre dir="ltr">{JSON.stringify(e.before,null,2)}</pre><pre dir="ltr">{JSON.stringify(e.after,null,2)}</pre></details></td></tr>)}</tbody></table>{snapshot.events.length===0&&<p>{t.empty}</p>}</div>}
  </section>
}
