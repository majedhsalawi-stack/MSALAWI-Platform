import { useEffect, useState } from 'react'
import { ApiError, createInstitutionalClient } from './institutionalApi'
import type { GovernanceSnapshot, GovernanceEvent } from './institutionalApi'

type Client=ReturnType<typeof createInstitutionalClient>
const uuid=/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const permissionLabels={
  'organization.read':['الدخول إلى الجهة','Organization access'],
  'organization.units.read':['الهيكل التنظيمي','Organization units'],
  'organization.job_titles.read':['المسميات الوظيفية','Job titles'],
  'organization.positions.read':['المواقع الوظيفية','Positions']
} as Record<string,[string,string]>
const roleKeys:Record<string,GovernanceEvent['role']>={
  'a0120000-0000-4000-8000-000000000012':'manager','a0130000-0000-4000-8000-000000000013':'staff',
  'a0140000-0000-4000-8000-000000000014':'structure','b0140000-0000-4000-8000-000000000014':'workforce'
}
const copy={
  ar:{title:'الرقابة والتدقيق المؤسسي',hint:'عرض لحظي بحسب آخر تحديث للصلاحيات التنظيمية الفعلية وسجل التكليفات في هذه الجهة. لا يشمل الحسابات المركزية أو تفعيل الخصائص المستقلة.',
    snapshot:'آخر تحديث (UTC)',refresh:'تحديث الرقابة',filter:'معرّف عضو الجهة',apply:'بحث بالمعرّف',clear:'إلغاء البحث',memberHistory:'عرض سجل العضو',
    members:'أعضاء الجهة والصلاحيات الفعلية',events:'سجل التفويضات',user:'العضو',status:'حالة الحساب والعضوية',roles:'تكليفات الأدوار',permissions:'الصلاحيات الفعلية',
    active:'نشط',inactive:'غير نشط',suspended:'الحساب معطّل',membershipDisabled:'العضوية معطلة',managerActive:'مدير مكلّف',
    none:'لا توجد صلاحيات فعلية',noRoles:'لا توجد تكليفات',emptyMembers:'لا يوجد أعضاء مطابقون',emptyEvents:'لا توجد أحداث مطابقة',
    time:'وقت الإجراء (UTC)',actor:'منفذ الإجراء',target:'معرّف العضو',role:'الدور',before:'قبل',after:'بعد',membership:'عضوية جديدة',
    central:'الإدارة المركزية',local:'مدير الجهة',manager:'مدير الجهة',staff:'قارئ الجهة العام',structure:'قارئ الهيكل التنظيمي',workforce:'قارئ دليل الوظائف',
    initial:'لا تكليف سابق',yes:'نعم',no:'لا',previous:'السابق',next:'التالي',total:'الإجمالي',error:'تعذر تحميل بيانات الرقابة.',denied:'لم تعد تملك صلاحية عرض الرقابة.'},
  en:{title:'Institutional governance and audit',hint:'Latest refreshed snapshot of effective organizational permissions and institutional assignment history. Central accounts and independent feature gates are excluded.',
    snapshot:'Snapshot time (UTC)',refresh:'Refresh governance',filter:'Organization member ID',apply:'Search by ID',clear:'Clear search',memberHistory:'View member history',
    members:'Members and effective permissions',events:'Assignment audit history',user:'Member',status:'Account and membership',roles:'Role assignments',permissions:'Effective permissions',
    active:'Active',inactive:'Inactive',suspended:'Account suspended',membershipDisabled:'Membership disabled',managerActive:'Designated manager',
    none:'No effective permissions',noRoles:'No role assignments',emptyMembers:'No matching members',emptyEvents:'No matching events',
    time:'Event time (UTC)',actor:'Actor',target:'Member ID',role:'Role',before:'Before',after:'After',membership:'New membership',
    central:'Control center',local:'Organization manager',manager:'Organization manager',staff:'General organization reader',structure:'Structure reader',workforce:'Job directory reader',
    initial:'No prior assignment',yes:'Yes',no:'No',previous:'Previous',next:'Next',total:'Total',error:'Unable to load governance data.',denied:'Governance access is no longer available.'}
}
function utc(value:string) {
  const date=new Date(value)
  return Number.isNaN(date.getTime())?value:date.toISOString().slice(0,19).replace('T',' ')
}

export function OrganizationGovernance({client,tenant,lang}:{client:Client;tenant:string;lang:'ar'|'en'}){
  const [query,setQuery]=useState({memberId:'',memberOffset:0,eventOffset:0})
  const [input,setInput]=useState('')
  const [revision,setRevision]=useState(0)
  const [data,setData]=useState<{client:Client;tenant:string;state:GovernanceSnapshot}|null>(null)
  const [known,setKnown]=useState(false)
  const [notice,setNotice]=useState<'error'|'denied'|null>(null)
  const t=copy[lang]
  useEffect(()=>{
    const c=new AbortController()
    setData(null);setNotice(null)
    void client.governance(tenant,query.memberId,query.memberOffset,query.eventOffset,c.signal).then(state=>{
      if(!c.signal.aborted){setKnown(true);setData({client,tenant,state})}
    }).catch(error=>{
      if(!c.signal.aborted)setNotice(error instanceof ApiError&&[401,403,404].includes(error.status)?'denied':'error')
    })
    return ()=>c.abort()
  },[client,tenant,query,revision])
  const state=data?.client===client&&data.tenant===tenant?data.state:null
  if(!state&&!known)return null
  function filter(memberId:string){
    setInput(memberId);setQuery({memberId,memberOffset:0,eventOffset:0})
  }
  function page(kind:'memberOffset'|'eventOffset',next:number){
    setQuery(q=>({...q,[kind]:Math.max(0,Math.min(10000,next))}))
  }
  return <section role="region" aria-labelledby="organization-governance-title" className="organization-editor">
    <h3 id="organization-governance-title">{t.title}</h3>
    <p>{t.hint}</p>
    <div className="platform-directory-toolbar">
      <button className="language" type="button" onClick={()=>setRevision(r=>r+1)}>{t.refresh}</button>
      <label>{t.filter}<input data-testid="governance-member-query" dir="ltr" value={input} maxLength={36}
        onChange={e=>setInput(e.target.value)}/></label>
      <button className="language" type="button" disabled={!uuid.test(input)} onClick={()=>filter(input)}>{t.apply}</button>
      {query.memberId&&<button className="language" type="button" onClick={()=>filter('')}>{t.clear}</button>}
    </div>
    {notice&&<p role="alert">{t[notice]}</p>}
    {state&&<>
      <p>{t.snapshot}: <bdi data-testid="governance-snapshot">{utc(state.snapshotAt)}</bdi></p>
      <h4>{t.members} — {t.total}: <bdi>{state.memberTotal}</bdi></h4>
      {state.members.length===0?<p>{t.emptyMembers}</p>:<div className="table-wrap"><table>
        <thead><tr><th scope="col">{t.user}</th><th scope="col">{t.status}</th><th scope="col">{t.roles}</th><th scope="col">{t.permissions}</th></tr></thead>
        <tbody>{state.members.map(member=><tr key={member.userId} data-testid={'governance-member-'+member.userId}>
          <td><bdi>{member.subject}</bdi><p><bdi>{member.userId}</bdi></p>
          <button className="language" type="button" onClick={()=>filter(member.userId)}>{t.memberHistory}</button></td>
          <td>{member.accountSuspended?t.suspended:member.membershipActive?t.active:t.membershipDisabled}
            {member.managerActive&&<p>{t.managerActive}</p>}</td>
          <td>{member.roles.length?member.roles.map(role=><p key={role.roleId}>{roleKeys[role.roleId]?t[roleKeys[role.roleId]]:role.name} — {role.active?t.active:t.inactive}</p>):t.noRoles}</td>
          <td data-testid="governance-effective-permissions">{member.effectivePermissions.length?<ul>{member.effectivePermissions.map(permission=><li key={permission} data-permission={permission}>
            {permissionLabels[permission]?.[lang==='ar'?0:1]??permission}</li>)}</ul>:t.none}</td>
        </tr>)}</tbody>
      </table></div>}
      <div className="platform-directory-toolbar">
        <button className="language" type="button" disabled={state.memberOffset===0} onClick={()=>page('memberOffset',state.memberOffset-state.pageSize)}>{t.previous}</button>
        <button className="language" type="button" disabled={state.memberOffset+state.pageSize>=state.memberTotal||state.memberOffset+state.pageSize>10000}
          onClick={()=>page('memberOffset',state.memberOffset+state.pageSize)}>{t.next}</button>
      </div>
      <h4>{t.events} — {t.total}: <bdi>{state.eventTotal}</bdi></h4>
      {state.events.length===0?<p>{t.emptyEvents}</p>:<div className="table-wrap"><table data-testid="governance-events">
        <thead><tr><th scope="col">{t.time}</th><th scope="col">{t.actor}</th><th scope="col">{t.target}</th><th scope="col">{t.role}</th>
          <th scope="col">{t.before}</th><th scope="col">{t.after}</th><th scope="col">{t.membership}</th></tr></thead>
        <tbody>{state.events.map(event=><tr key={event.role+'-'+event.id} data-testid="governance-event">
          <td><bdi>{utc(event.occurredAt)}</bdi></td><td>{event.actorScope==='central'?t.central:t.local}{event.actorId&&<p><bdi>{event.actorId}</bdi></p>}</td>
          <td><bdi>{event.targetId}</bdi></td><td>{t[event.role]}</td>
          <td>{event.oldActive===null?t.initial:event.oldActive?t.active:t.inactive}</td><td>{event.newActive?t.active:t.inactive}</td><td>{event.membershipCreated?t.yes:t.no}</td>
        </tr>)}</tbody>
      </table></div>}
      <div className="platform-directory-toolbar">
        <button className="language" type="button" disabled={state.eventOffset===0} onClick={()=>page('eventOffset',state.eventOffset-state.pageSize)}>{t.previous}</button>
        <button className="language" type="button" disabled={state.eventOffset+state.pageSize>=state.eventTotal||state.eventOffset+state.pageSize>10000}
          onClick={()=>page('eventOffset',state.eventOffset+state.pageSize)}>{t.next}</button>
      </div>
    </>}
  </section>
}
