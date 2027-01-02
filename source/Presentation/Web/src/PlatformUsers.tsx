import { useEffect, useRef, useState } from 'react'
import type { FormEvent } from 'react'
import { ApiError, createInstitutionalClient } from './institutionalApi'
import type { PlatformUser, PlatformUserCapabilities } from './institutionalApi'

type Client = ReturnType<typeof createInstitutionalClient>
type Snapshot = { client: Client; users: PlatformUser[]; capabilities: PlatformUserCapabilities }
const noWrites = {canCreate:false,canSetStatus:false}
const copy = {
  ar: {title:'الإدارة المركزية — حسابات المستخدمين', subject:'معرّف الهوية لدى المزود (sub)', accountId:'معرّف الحساب للتفويض', status:'الحالة', actions:'الإجراءات',
    active:'مفعّل', suspended:'معطّل', protected:'حساب محمي', register:'تسجيل مستخدم', verify:'تأكيد التحقق من المعرّف لدى مزود الهوية المعتمد', verified:'تم تأكيد المعرّف',
    hint:'يبدأ الحساب معطّلًا دون عضويات أو صلاحيات. لا تُنشئ هذه العملية حسابًا لدى مزود الهوية.',
    suspend:'تعطيل الحساب', enable:'تفعيل الحساب', suspendHint:'سيُرفض الوصول إلى بيانات المنصة في الطلبات التالية.', enableHint:'ستعود الصلاحيات الممنوحة سابقًا فقط.',
    confirm:'تأكيد', cancel:'إلغاء', saved:'تم تحديث الحساب', denied:'تم رفض العملية أو الحساب مسجل مسبقًا', error:'تعذر حفظ التغيير؛ تحقق من القائمة قبل المحاولة'},
  en: {title:'Control center — user accounts', subject:'Provider subject (sub)', accountId:'Account ID for delegation', status:'Status', actions:'Actions',
    active:'Enabled', suspended:'Suspended', protected:'Protected account', register:'Register user', verify:'Confirm verified provider subject', verified:'Provider subject confirmed',
    hint:'The account starts suspended, with no memberships or permissions. This does not create an identity-provider account.',
    suspend:'Suspend account', enable:'Enable account', suspendHint:'Subsequent requests for platform data will be denied.', enableHint:'Only previously granted access will be restored.',
    confirm:'Confirm', cancel:'Cancel', saved:'Account updated', denied:'Operation denied or account already registered', error:'Unable to save; check the directory before retrying'}
}
export function PlatformUsers({client,lang}:{client:Client;lang:'ar'|'en'}) {
  const [snapshot,setSnapshot] = useState<Snapshot|null>(null)
  const [revision,setRevision] = useState(0)
  const [registering,setRegistering] = useState(false)
  const [subject,setSubject] = useState('')
  const [verified,setVerified] = useState(false)
  const [pending,setPending] = useState<PlatformUser|null>(null)
  const [busy,setBusy] = useState(false)
  const [feedback,setFeedback] = useState<'saved'|'denied'|'error'|null>(null)
  const mutation = useRef<AbortController|null>(null)
  const t = copy[lang]
  useEffect(() => {
    const controller = new AbortController()
    setSnapshot(null)
    void (async () => {
      try {
        const users = await client.platformUsers(controller.signal)
        const capabilities = await client.platformUserCapabilities(controller.signal).catch(() => noWrites)
        if (!controller.signal.aborted) setSnapshot({client,users,capabilities})
      } catch { if (!controller.signal.aborted) setSnapshot(null) }
    })()
    return () => controller.abort()
  },[client,revision])
  useEffect(() => {
    setRegistering(false);setPending(null);setSubject('');setVerified(false);setBusy(false);setFeedback(null)
    return () => { mutation.current?.abort(); mutation.current=null }
  },[client])
  if (!snapshot || snapshot.client !== client) return null
  const {users,capabilities} = snapshot
  async function mutate(event:FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (busy || mutation.current) return
    if (registering ? (!capabilities.canCreate || !verified || !/^[!-~]{1,255}$/.test(subject))
      : (!pending || pending.protected || !capabilities.canSetStatus)) return
    const controller = new AbortController()
    mutation.current=controller;setBusy(true);setFeedback(null)
    try {
      if (registering) await client.registerPlatformUser(subject,controller.signal)
      else if (pending) await client.setPlatformUserStatus(pending.id,!pending.suspended,controller.signal)
      if (!controller.signal.aborted) setFeedback('saved')
    } catch(error) {
      if (!controller.signal.aborted) setFeedback(error instanceof ApiError && [401,403].includes(error.status) ? 'denied' : 'error')
    } finally {
      if (!controller.signal.aborted) {
        setBusy(false);setRegistering(false);setPending(null);setSubject('');setVerified(false);setRevision(r=>r+1)
      }
      if (mutation.current===controller) mutation.current=null
    }
  }
  const blocked=busy||registering||!!pending
  function cancel() {setRegistering(false);setPending(null);setSubject('');setVerified(false)}
  return <section className="panel" role="region" aria-labelledby="platform-users-heading" dir={lang==='ar'?'rtl':'ltr'} lang={lang}>
    <h2 id="platform-users-heading">{t.title}</h2>
    {capabilities.canCreate && <button className="language" data-testid="register-platform-user" type="button" disabled={blocked} onClick={()=>{setRegistering(true);setFeedback(null)}}>{t.register}</button>}
    {feedback && <p role={feedback==='saved'?'status':'alert'}>{t[feedback]}</p>}
    {registering && capabilities.canCreate && <form className="organization-editor" data-testid="platform-user-registration" aria-label={t.register} onSubmit={mutate}>
      <p>{t.hint}</p><label>{t.subject}<input data-testid="provider-subject" dir="ltr" value={subject} maxLength={255} required disabled={busy} onChange={e=>{setSubject(e.target.value);setVerified(false)}}/></label>
      <button data-testid="verify-provider-subject" className="language identity-verification" type="button"
        aria-pressed={verified} disabled={busy||!/^[!-~]{1,255}$/.test(subject)} onClick={()=>setVerified(v=>!v)}>
        {verified?t.verified:t.verify}
      </button>
      <div className="platform-directory-toolbar"><button data-testid="submit-user-registration" className="language" type="submit" disabled={busy||!verified||!/^[!-~]{1,255}$/.test(subject)}>{t.confirm}</button>
      <button className="language" type="button" disabled={busy} onClick={cancel}>{t.cancel}</button></div>
    </form>}
    {pending && capabilities.canSetStatus && <form className="organization-editor" aria-label={pending.suspended?t.enable:t.suspend} onSubmit={mutate}>
      <h3>{pending.suspended?t.enable:t.suspend} — <bdi>{pending.subject}</bdi></h3>
      <p>{pending.suspended?t.enableHint:t.suspendHint}</p>
      <div className="platform-directory-toolbar"><button className="language" type="submit" disabled={busy}>{t.confirm}</button>
      <button className="language" type="button" disabled={busy} onClick={cancel}>{t.cancel}</button></div>
    </form>}
    <div className="table-wrap"><table><thead><tr><th scope="col">{t.subject}</th><th scope="col">{t.accountId}</th><th scope="col">{t.status}</th><th scope="col">{t.actions}</th></tr></thead>
      <tbody>{users.map(user=><tr key={user.id}><td><bdi>{user.subject}</bdi></td><td>{!user.protected&&!user.suspended?<bdi data-testid={'delegation-id-'+user.id}>{user.id}</bdi>:'—'}</td><td>{user.suspended?t.suspended:t.active}</td><td>
        {user.protected?t.protected:capabilities.canSetStatus&&<button className="language" disabled={blocked} onClick={()=>{setPending(user);setFeedback(null)}}>{user.suspended?t.enable:t.suspend}</button>}
      </td></tr>)}</tbody></table></div>
  </section>
}
