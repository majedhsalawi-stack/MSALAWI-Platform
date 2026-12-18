import { useEffect, useRef, useState } from 'react'
import type { FormEvent } from 'react'
import { ApiError, createInstitutionalClient } from './institutionalApi'
import type { Organization, PlatformCapabilities } from './institutionalApi'

type Client = ReturnType<typeof createInstitutionalClient>
type State = { status: 'loading' | 'forbidden' | 'error' } | { status: 'ready'; data: Organization[]; capabilities: PlatformCapabilities }
type Editor = { id: string | null; nameAr: string; nameEn: string }
const noWrites = {canCreate: false, canUpdate: false}
const labels = {
  ar: { title: 'الإدارة المركزية — دليل المؤسسات', count:'عدد المؤسسات', name:'اسم المؤسسة', actions:'الإجراءات',
    add:'إضافة مؤسسة', edit:'تعديل', createTitle:'مؤسسة جديدة', updateTitle:'تعديل المؤسسة', nameAr:'الاسم بالعربية', nameEn:'الاسم بالإنجليزية',
    save:'حفظ', cancel:'إلغاء', saving:'جارٍ الحفظ', saved:'تم حفظ المؤسسة', denied:'تم رفض العملية أو سحب الصلاحية', invalid:'يرجى التحقق من الأسماء', error:'تعذر حفظ المؤسسة؛ تحقق من القائمة قبل إعادة المحاولة' },
  en: { title: 'Control center — organization directory', count:'Organizations', name:'Organization', actions:'Actions',
    add:'Add organization', edit:'Edit', createTitle:'New organization', updateTitle:'Edit organization', nameAr:'Arabic name', nameEn:'English name',
    save:'Save', cancel:'Cancel', saving:'Saving', saved:'Organization saved', denied:'Operation denied or permission removed', invalid:'Check both organization names', error:'Unable to save; check the directory before retrying' }
}

export function PlatformDirectory({client, lang}: {client: Client; lang: 'ar'|'en'}) {
  const [snapshot, setSnapshot] = useState<{client: Client; state: State}>({client, state: {status: 'loading'}})
  const [editor, setEditor] = useState<Editor | null>(null)
  const [revision, setRevision] = useState(0)
  const [busy, setBusy] = useState(false)
  const [feedback, setFeedback] = useState<'saved'|'denied'|'invalid'|'error'|null>(null)
  const mutation = useRef<AbortController | null>(null)
  const t = labels[lang]
  useEffect(() => {
    const controller = new AbortController()
    const publish = (state: State) => { if (!controller.signal.aborted) setSnapshot({client,state}) }
    publish({status:'loading'})
    void (async () => {
      try {
        const data = await client.platformOrganizations(controller.signal)
        // A read-only deployment has no capabilities route; fail closed on any error.
        const capabilities = await client.platformCapabilities(controller.signal).catch(() => noWrites)
        publish({status:'ready',data,capabilities})
      } catch(error) {
        publish({status: error instanceof ApiError && error.status === 403 ? 'forbidden' : 'error'})
      }
    })()
    return () => controller.abort()
  }, [client, revision])
  useEffect(() => () => { mutation.current?.abort() }, [client])

  if (snapshot.client !== client || snapshot.state.status !== 'ready') return null
  const {data: rows, capabilities} = snapshot.state
  const allowed = editor && (editor.id ? capabilities.canUpdate : capabilities.canCreate)

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!editor || busy || !allowed) return
    const names = {nameAr:editor.nameAr.trim(), nameEn:editor.nameEn.trim()}
    if (!names.nameAr || !names.nameEn || names.nameAr.length > 250 || names.nameEn.length > 250) {
      setFeedback('invalid'); return
    }
    const controller = new AbortController()
    mutation.current = controller
    setBusy(true); setFeedback(null)
    try {
      if (editor.id) await client.updatePlatformOrganization(editor.id, names, controller.signal)
      else await client.createPlatformOrganization(names, controller.signal)
      if (controller.signal.aborted) return
      setEditor(null); setFeedback('saved'); setRevision(r => r + 1)
    } catch(error) {
      if (controller.signal.aborted) return
      const status = error instanceof ApiError ? error.status : 0
      setFeedback(status === 403 || status === 401 ? 'denied' : status === 400 ? 'invalid' : 'error')
      // The response might be lost after a committed operation. Never retry automatically.
      setEditor(null); setRevision(r => r + 1)
    } finally {
      if (!controller.signal.aborted) setBusy(false)
      if (mutation.current === controller) mutation.current = null
    }
  }

  return <section className="panel" dir={lang === 'ar' ? 'rtl' : 'ltr'} lang={lang}>
    <h2>{t.title}</h2>
    <div className="platform-directory-toolbar">
      <p>{t.count}: {rows.length}</p>
      {capabilities.canCreate && <button className="language" disabled={busy || !!editor} onClick={() => {setEditor({id:null,nameAr:'',nameEn:''});setFeedback(null)}}>{t.add}</button>}
    </div>
    {feedback && <p role={feedback === 'saved' ? 'status' : 'alert'}>{t[feedback]}</p>}
    {editor && allowed && <form className="organization-editor" onSubmit={submit}>
      <h3>{editor.id ? t.updateTitle : t.createTitle}</h3>
      <label>{t.nameAr}<input dir="rtl" required maxLength={250} value={editor.nameAr} disabled={busy}
        onChange={e => setEditor({...editor,nameAr:e.target.value})}/></label>
      <label>{t.nameEn}<input dir="ltr" required maxLength={250} value={editor.nameEn} disabled={busy}
        onChange={e => setEditor({...editor,nameEn:e.target.value})}/></label>
      <div className="platform-directory-toolbar">
        <button className="language" type="submit" disabled={busy || !editor.nameAr.trim() || !editor.nameEn.trim()}>{busy ? t.saving : t.save}</button>
        <button className="language" type="button" disabled={busy} onClick={() => setEditor(null)}>{t.cancel}</button>
      </div>
    </form>}
    <div className="table-wrap"><table><thead><tr><th scope="col">{t.name}</th>{capabilities.canUpdate && <th scope="col">{t.actions}</th>}</tr></thead>
      <tbody>{rows.map(row => <tr key={row.id}><td>{lang === 'ar' ? row.nameAr : row.nameEn}</td>
        {capabilities.canUpdate && <td><button className="language" disabled={busy || !!editor}
          onClick={() => {setEditor({...row});setFeedback(null)}}>{t.edit}</button></td>}</tr>)}</tbody>
    </table></div>
  </section>
}
