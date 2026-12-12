import { useEffect, useState } from 'react'
import { ApiError, createInstitutionalClient } from './institutionalApi'
import type { Organization } from './institutionalApi'

type Client = ReturnType<typeof createInstitutionalClient>
type State = { status: 'loading' | 'forbidden' | 'error' } | { status: 'ready'; data: Organization[] }
export function PlatformDirectory({client, lang}: {client: Client; lang: 'ar'|'en'}) {
  const [snapshot, setSnapshot] = useState<{client: Client; state: State}>({client, state: {status: 'loading'}})
  useEffect(() => {
    const controller = new AbortController()
    const publish = (state: State) => { if (!controller.signal.aborted) setSnapshot({client,state}) }
    publish({status:'loading'})
    client.platformOrganizations(controller.signal).then(data => publish({status:'ready',data}))
      .catch(error => publish({status: error instanceof ApiError && error.status === 403 ? 'forbidden' : 'error'}))
    return () => controller.abort()
  }, [client])
  if (snapshot.client !== client || snapshot.state.status !== 'ready') return null
  const rows = snapshot.state.data
  return <section className="panel" dir={lang === 'ar' ? 'rtl' : 'ltr'}>
    <h2>{lang === 'ar' ? 'الإدارة المركزية — دليل المؤسسات' : 'Control center — organization directory'}</h2>
    <p>{lang === 'ar' ? 'عدد المؤسسات' : 'Organizations'}: {rows.length}</p>
    <table><thead><tr><th scope="col">{lang === 'ar' ? 'اسم المؤسسة' : 'Organization'}</th></tr></thead>
      <tbody>{rows.map(row => <tr key={row.id}><td>{lang === 'ar' ? row.nameAr : row.nameEn}</td></tr>)}</tbody></table>
  </section>
}
