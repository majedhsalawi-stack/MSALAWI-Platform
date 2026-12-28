import {useEffect,useState} from 'react'
import {ApiError,createInstitutionalClient} from './institutionalApi'
import type {ExecutivePeriod,ExecutiveSummary} from './institutionalApi'
import './executiveLeadership.css'

type Client=ReturnType<typeof createInstitutionalClient>
type Lang='ar'|'en'
const words={
  ar:{
    heading:'مركز القيادة المؤسسية', subtitle:'مؤشرات حية للهيكل والاعتمادات', period:'الفترة (بتوقيت UTC)', days:'يومًا', refresh:'تحديث المؤشرات',
    loading:'جارٍ تحديث المؤشرات', error:'تعذر تحميل مؤشرات القيادة. حاول مجددًا.', snapshot:'آخر تحديث', backlog:'الطلبات المفتوحة', awaitingReview:'قيد المراجعة',
    awaitingApproval:'قيد الاعتماد', overdue:'تجاوزت حد المتابعة', ready:'جاهزية المواقع', activeUnits:'الوحدات النشطة', eligibleMembers:'الأعضاء المؤهلون',
    activePositions:'المواقع النشطة', readyPositions:'مواقع ذات شاغل مؤهل', unreadyPositions:'مواقع غير جاهزة', activePolicies:'مسارات مفعلة',
    blockedPolicies:'مسارات غير جاهزة', structure:'جاهزية المؤسسة الآن', flow:'حركة الاعتمادات خلال الفترة', submitted:'طلبات مقدمة', reviewed:'مراجعات',
    approved:'معتمدة', returned:'معادة', rejected:'مرفوضة', closed:'طلبات مغلقة', median:'وسيط الإغلاق بالساعات', samples:'حجم العينة',
    trend:'الحركة اليومية', date:'التاريخ (UTC)', details:'جدول الحركة اليومية', noData:'لا توجد أحداث في الفترة المحددة.', empty:'لا تتوفر عينة إغلاق',
    actions:'أولويات المتابعة', overdueAdvice:'راجع الطلبات المتجاوزة لحد المتابعة في لوحة العمليات.', blockedAdvice:'راجع توزيع المسؤوليات والتفويضات في المسارات غير الجاهزة.',
    positionAdvice:'تحقق من الشواغر أو عدم أهلية الشاغلين والمواقع أو الوحدات غير الجاهزة.', noAlerts:'لم تظهر إشارات متابعة وفق القواعد الثلاث الحالية.',
    threshold:'حد متابعة تجريبي بالساعات', method:'الأحداث من سجل الاعتمادات؛ الأعداد اليومية وفي الفترة حسب UTC. مؤشرات الجاهزية والانتظار لحظة التحديث ولا تتغير بالفترة. الوسيط للطلبات المغلقة ضمن الفترة، وليس التزامًا زمنيًا. الأولويات قواعد إرشادية ولا تصدر قرارات تلقائية.'
  },
  en:{
    heading:'Executive leadership', subtitle:'Live structure and approval indicators', period:'Period (UTC)', days:'days', refresh:'Refresh indicators',
    loading:'Refreshing indicators', error:'Unable to load leadership indicators. Try again.', snapshot:'Last updated', backlog:'Open requests', awaitingReview:'Awaiting review',
    awaitingApproval:'Awaiting approval', overdue:'Beyond monitoring threshold', ready:'Position readiness', activeUnits:'Active units', eligibleMembers:'Eligible members',
    activePositions:'Active positions', readyPositions:'Positions with eligible incumbents', unreadyPositions:'Unready positions', activePolicies:'Active policies',
    blockedPolicies:'Unready policies', structure:'Organization readiness now', flow:'Approval activity in period', submitted:'Submitted requests', reviewed:'Reviews',
    approved:'Approved', returned:'Returned', rejected:'Rejected', closed:'Closed requests', median:'Median closure hours', samples:'Sample size',
    trend:'Daily activity', date:'Date (UTC)', details:'Daily activity table', noData:'No events in the selected period.', empty:'No closure sample',
    actions:'Follow-up priorities', overdueAdvice:'Review aged requests in operations monitoring.', blockedAdvice:'Review responsibilities and delegations in unready policies.',
    positionAdvice:'Review vacancies, incumbent eligibility and unready positions or units.', noAlerts:'No follow-up signals under the three current rules.',
    threshold:'Pilot monitoring threshold (hours)', method:'Activity is sourced from the approval journal; dates and period totals use UTC. Readiness and backlog are current snapshots, independent of period. Median is for requests closed in the window, not an SLA. Priorities are advisory rules and take no automatic actions.'
  }
}
const periods:ExecutivePeriod[]=[7,30,90]
const eventKeys=['submitted','reviewed','approved','returned','rejected'] as const

export function ExecutiveLeadership({client,tenant,lang,refreshKey}:{client:Client;tenant:string;lang:Lang;refreshKey:number}){
  const t=words[lang]
  const [days,setDays]=useState<ExecutivePeriod>(30)
  const [reload,setReload]=useState(0)
  const [result,setResult]=useState<{key:string;client:Client;data:ExecutiveSummary}|null>(null)
  const [status,setStatus]=useState<'loading'|'ready'|'hidden'|'error'>('loading')
  const key=tenant+':'+days+':'+refreshKey+':'+reload
  useEffect(()=>{
    const abort=new AbortController()
    setStatus('loading')
    client.executiveSummary(tenant,days,abort.signal)
      .then(data=>{if(!abort.signal.aborted){setResult({key,client,data});setStatus('ready')}})
      .catch(error=>{if(!abort.signal.aborted){setResult(null);setStatus(error instanceof ApiError&&[401,403,404].includes(error.status)?'hidden':'error')}})
    return ()=>abort.abort()
  },[client,tenant,days,refreshKey,reload,key])
  if(status==='hidden')return null
  const authorized=result?.client===client
  const data=authorized&&result?.key===key?result.data:null
  // Hide until authorized rather than revealing the manager-only section to ordinary staff.
  if(!data&&status!=='error'&&!authorized)return null
  if(!data&&status!=='error')return <section className="panel executive" aria-label={t.heading} aria-busy="true" lang={lang} dir={lang==='ar'?'rtl':'ltr'}><h3>{t.heading}</h3><p role="status">{t.loading}</p></section>
  if(!data)return <section className="panel executive" aria-label={t.heading}><h3>{t.heading}</h3><p role="alert">{t.error}</p><button onClick={()=>setReload(x=>x+1)}>{t.refresh}</button></section>
  const org=data.organization,q=data.queue,history=data.period
  const closed=history.approved+history.returned+history.rejected
  const readiness=org.activePositions===0?null:Math.round(org.readyPositions/org.activePositions*100)
  const max=Math.max(1,...data.daily.flatMap(d=>[d.submitted,d.approved+d.returned+d.rejected]))
  const fmt=(n:number)=>new Intl.NumberFormat(lang==='ar'?'ar-SA':'en-GB',{numberingSystem:'latn',maximumFractionDigits:1}).format(n)
  const priorities=[
    {key:'overdue',count:q.overdue,description:t.overdueAdvice},
    {key:'blocked',count:org.blockedPolicies,description:t.blockedAdvice},
    {key:'position',count:org.unreadyPositions,description:t.positionAdvice}
  ].filter(x=>x.count>0)
  const summary=[
    {key:'backlog',label:t.backlog,value:fmt(q.awaitingReview+q.awaitingApproval),detail:t.awaitingReview+' '+fmt(q.awaitingReview)+' · '+t.awaitingApproval+' '+fmt(q.awaitingApproval)},
    {key:'overdue',label:t.overdue,value:fmt(q.overdue),detail:t.threshold+': '+fmt(data.thresholdHours)},
    {key:'closed',label:t.closed,value:fmt(closed),detail:t.approved+' '+fmt(history.approved)+' · '+t.returned+' '+fmt(history.returned)+' · '+t.rejected+' '+fmt(history.rejected)},
    {key:'readiness',label:t.ready,value:readiness===null?'—':fmt(readiness)+'%',detail:fmt(org.readyPositions)+' / '+fmt(org.activePositions)}
  ]
  const metrics=['activeUnits','eligibleMembers','activePositions','readyPositions','unreadyPositions','activePolicies','blockedPolicies'] as const
  return <section className="panel executive" aria-label={t.heading} lang={lang} dir={lang==='ar'?'rtl':'ltr'} data-testid="executive-summary">
    <div className="executive-header"><div><h3>{t.heading}</h3><p>{t.subtitle}</p></div>
      <div className="executive-controls"><label>{t.period}<select data-testid="executive-period" value={days} onChange={e=>setDays(Number(e.target.value) as ExecutivePeriod)}>{periods.map(d=><option value={d} key={d}>{d} {t.days}</option>)}</select></label>
        <button onClick={()=>setReload(x=>x+1)}>{t.refresh}</button></div></div>
    <p className="executive-snapshot">{t.snapshot}: <bdi>{new Date(data.snapshotAt).toLocaleString(lang==='ar'?'ar-SA':'en-GB',{numberingSystem:'latn'})}</bdi></p>
    <div className="executive-cards">{summary.map(x=><div className="executive-card" key={x.key}><span>{x.label}</span><strong data-testid={'executive-'+x.key} dir="ltr">{x.value}</strong><small>{x.detail}</small></div>)}</div>
    <div className="executive-grid">
      <section className="executive-section"><h4>{t.structure}</h4><dl>{metrics.map(k=><div key={k}><dt>{t[k]}</dt><dd data-testid={'executive-'+k} dir="ltr">{fmt(org[k])}</dd></div>)}</dl></section>
      <section className="executive-section"><h4>{t.actions}</h4>{priorities.length?<ul className="executive-priorities">{priorities.map(x=><li key={x.key}><b dir="ltr">{fmt(x.count)}</b> {x.description}</li>)}</ul>:<p>{t.noAlerts}</p>}
        <h4>{t.flow}</h4><dl>{eventKeys.map(k=><div key={k}><dt>{t[k]}</dt><dd data-testid={'executive-period-'+k} dir="ltr">{fmt(history[k])}</dd></div>)}<div><dt>{t.median}</dt><dd data-testid="executive-median" dir="ltr">{history.medianClosureHours===null?'—':fmt(history.medianClosureHours)}</dd></div><div><dt>{t.samples}</dt><dd dir="ltr">{fmt(history.closedSample)}</dd></div></dl>
      </section>
    </div>
    <section className="executive-section"><h4>{t.trend}</h4>
      <div className="executive-legend"><span><i className="executive-in"/> {t.submitted}</span><span><i className="executive-out"/> {t.closed}</span></div>
      {history.submitted+closed===0?<p>{t.noData}</p>:<div className="executive-chart" aria-hidden="true" dir="ltr">{data.daily.map(d=><div key={d.date} className="executive-day" title={d.date+': '+t.submitted+' '+d.submitted+' / '+t.closed+' '+(d.approved+d.returned+d.rejected)}>
        <span className="executive-in" style={{height:(100*d.submitted/max)+'%'}}/><span className="executive-out" style={{height:(100*(d.approved+d.returned+d.rejected)/max)+'%'}}/></div>)}</div>}
      <details><summary>{t.details}</summary><div className="table-wrap"><table data-testid="executive-daily"><thead><tr><th scope="col">{t.date}</th>{eventKeys.map(k=><th scope="col" key={k}>{t[k]}</th>)}</tr></thead><tbody>{data.daily.map(d=><tr key={d.date}><th scope="row" dir="ltr">{d.date}</th>{eventKeys.map(k=><td key={k} dir="ltr">{fmt(d[k])}</td>)}</tr>)}</tbody></table></div></details>
    </section><p className="executive-method">{t.method}</p>
  </section>
}
