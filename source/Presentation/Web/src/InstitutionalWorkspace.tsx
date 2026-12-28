import { useState } from 'react'
import { OrganizationStaff } from './OrganizationStaff'
import { OrganizationRoleProfiles } from './OrganizationRoleProfiles'
import { OrganizationUnitManager } from './OrganizationUnitManager'
import { GovernanceDecisionRegister } from './GovernanceDecisionRegister'
import { ExecutiveLeadership } from './ExecutiveLeadership'
import { ApprovalMonitoring } from './ApprovalMonitoring'
import { OrganizationApprovalWorkflow } from './OrganizationApprovalWorkflow'
import { OrganizationWorkforceManager } from './OrganizationWorkforceManager'
import { OrganizationGovernance } from './OrganizationGovernance'
import { createInstitutionalClient } from './institutionalApi'
import { useOrganizations, useDirectory } from './useInstitutionalData'

type Client = ReturnType<typeof createInstitutionalClient>
type Resource = 'units' | 'jobTitles' | 'positions'
type Language = 'ar' | 'en'
const labels = {
  ar: { organizations: 'المؤسسات المتاحة', select: 'اختر المؤسسة', units: 'الهيكل التنظيمي', jobTitles: 'المسميات الوظيفية', positions: 'المواقع الوظيفية', loading: 'جارٍ التحميل', unauthorized: 'انتهت الجلسة أو يلزم تسجيل الدخول', forbidden: 'لا تملك صلاحية الوصول', error: 'تعذر تحميل البيانات', empty: 'لا توجد بيانات', code: 'الرمز', name: 'الاسم', status: 'الحالة', active: 'نشط', inactive: 'غير نشط' },
  en: { organizations: 'Available organizations', select: 'Select organization', units: 'Organization units', jobTitles: 'Job titles', positions: 'Positions', loading: 'Loading', unauthorized: 'Session expired or sign-in required', forbidden: 'Access denied', error: 'Unable to load data', empty: 'No records', code: 'Code', name: 'Name', status: 'Status', active: 'Active', inactive: 'Inactive' }
}
const resources: Resource[] = ['units', 'jobTitles', 'positions']

function Directory({client, tenant, resource, lang}: {client: Client; tenant: string; resource: Resource; lang: Language}) {
  const state = useDirectory(client, tenant, resource)
  const t = labels[lang]
  if (state.status !== 'ready') return <p role="status">{t[state.status]}</p>
  if (!state.data.length) return <p>{t.empty}</p>
  return <div className="table-wrap"><table>
    <thead><tr><th scope="col">{t.code}</th><th scope="col">{t.name}</th><th scope="col">{t.status}</th></tr></thead>
    <tbody>{state.data.map(row => <tr key={row.id}><td dir="ltr">{row.code}</td>
      <td>{'titleAr' in row ? (lang === 'ar' ? row.titleAr : row.titleEn) : (lang === 'ar' ? row.nameAr : row.nameEn)}</td>
      <td>{row.active ? t.active : t.inactive}</td></tr>)}</tbody>
  </table></div>
}

export function InstitutionalWorkspace({client, lang}: {client: Client; lang: Language}) {
  const state = useOrganizations(client)
  const [selection, setSelection] = useState<{client: Client; id: string} | null>(null)
  const [directoryRevision, setDirectoryRevision] = useState(0)
  const [resource, setResource] = useState<Resource>('units')
  const t = labels[lang]
  if (state.status !== 'ready') return <p role="status">{t[state.status]}</p>
  if (!state.data.length) return <p>{t.empty}</p>
  const tenant = selection?.client === client && state.data.some(x => x.id === selection.id) ? selection.id : ''
  return <section className="panel" dir={lang === 'ar' ? 'rtl' : 'ltr'} lang={lang}>
    <h2>{t.organizations}</h2>
    <label>{t.select} <select data-testid="workspace-organization" value={tenant} onChange={e => setSelection({client, id: e.target.value})}>
      <option value="">{t.select}</option>
      {state.data.map(org => <option key={org.id} value={org.id}>{lang === 'ar' ? org.nameAr : org.nameEn}</option>)}
    </select></label>
    {tenant && <>
      <ExecutiveLeadership key={"executive-"+tenant} client={client} tenant={tenant} lang={lang} refreshKey={directoryRevision}/>
      <div className="directory-tabs">{resources.map(r => <button key={r} aria-pressed={r === resource} onClick={() => setResource(r)}>{t[r]}</button>)}</div>
      <Directory key={tenant+':'+directoryRevision} client={client} tenant={tenant} resource={resource} lang={lang}/>
      <OrganizationUnitManager key={"units-"+tenant} client={client} tenant={tenant} lang={lang} onChanged={()=>setDirectoryRevision(v=>v+1)}/>
      <OrganizationWorkforceManager key={"workforce-"+tenant} client={client} tenant={tenant} lang={lang} refreshKey={directoryRevision} onChanged={()=>setDirectoryRevision(v=>v+1)}/>
      <OrganizationApprovalWorkflow key={"approvals-"+tenant} client={client} tenant={tenant} lang={lang} refreshKey={directoryRevision} onChanged={()=>setDirectoryRevision(v=>v+1)}/>
      <ApprovalMonitoring key={"monitor-"+tenant} client={client} tenant={tenant} lang={lang} refreshKey={directoryRevision} onChanged={()=>setDirectoryRevision(v=>v+1)}/>
      <OrganizationStaff key={tenant} client={client} tenant={tenant} lang={lang}/>
      <OrganizationRoleProfiles key={"profiles-"+tenant} client={client} tenant={tenant} lang={lang}/>
      <GovernanceDecisionRegister key={"register-"+tenant} client={client} tenant={tenant} lang={lang}/>
      <OrganizationGovernance key={"governance-"+tenant} client={client} tenant={tenant} lang={lang}/>
    </>}
  </section>
}
