import { useMemo, useState } from 'react'
import { createInstitutionalClient } from './institutionalApi'
import { PlatformDirectory } from './PlatformDirectory'
import { PlatformUsers } from './PlatformUsers'
import { PlatformManagers } from './PlatformManagers'
import { InstitutionalWorkspace } from './InstitutionalWorkspace'

export type Session = { status: 'loading' | 'anonymous' | 'error' } |
  { status: 'authenticated'; sessionId: string; getAccessToken: () => Promise<string> }

type Props = { session: Session; signIn: () => void; signOut: () => void }
const copy = {
  ar: { title: 'بوابة الدخول المؤسسية', loading: 'جارٍ التحقق من الجلسة', anonymous: 'سجل الدخول للوصول إلى مؤسساتك', error: 'تعذر التحقق من الجلسة', login: 'تسجيل الدخول', logout: 'تسجيل الخروج' },
  en: { title: 'Institutional sign-in', loading: 'Checking session', anonymous: 'Sign in to access your organizations', error: 'Unable to verify session', login: 'Sign in', logout: 'Sign out' }
}

function AuthenticatedWorkspace({session, lang}: {session: Extract<Session, {status: 'authenticated'}>; lang: 'ar'|'en'}) {
  const client = useMemo(() => createInstitutionalClient(session.getAccessToken), [session.sessionId, session.getAccessToken])
  return <><InstitutionalWorkspace client={client} lang={lang}/><PlatformDirectory client={client} lang={lang}/><PlatformUsers client={client} lang={lang}/><PlatformManagers client={client} lang={lang}/></>
}

// Provider-neutral shell. Only a trusted OIDC adapter may supply authenticated state.
// Server-side token validation and permissions remain authoritative.
export function SessionPortal({session, signIn, signOut}: Props) {
  const [lang, setLang] = useState<'ar'|'en'>('ar')
  const t = copy[lang]
  return <main className="content" dir={lang === 'ar' ? 'rtl' : 'ltr'} lang={lang}>
    <header><strong>MSALAWI</strong><button className="language" onClick={() => setLang(lang === 'ar' ? 'en' : 'ar')}>{lang === 'ar' ? 'English' : 'العربية'}</button></header>
    <section className="heading"><h1>{t.title}</h1></section>
    {session.status === 'authenticated' ? <>
      <button className="language" onClick={signOut}>{t.logout}</button>
      <AuthenticatedWorkspace key={session.sessionId} session={session} lang={lang}/>
    </> : <section className="panel">
      <p role="status">{t[session.status]}</p>
      {session.status !== 'loading' && <button className="language" onClick={signIn}>{t.login}</button>}
    </section>}
  </main>
}
