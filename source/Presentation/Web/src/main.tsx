import React, { useState } from 'react'
import { createRoot } from 'react-dom/client'
import './styles.css'
import { readIdentityConfiguration } from './identityConfiguration'
import { createIdentityManager } from './identityManager'
import { OidcSessionApp, createSessionBootstrap } from './OidcSessionApp'

const copy = {
  ar: { brand: 'الإدارة المؤسسية', preview: 'بيئة عرض تجريبية — لا تتصل ببيانات حقيقية', nav: ['نظرة عامة','الهيكل التنظيمي','المسميات الوظيفية','المواقع الوظيفية','الحوكمة'], welcome: 'مرحبًا بك في MSALAWI', desc: 'مساحة عمل موحدة لإدارة مؤسستك', org: 'المؤسسة التجريبية', columns: ['الرمز','الاسم','الحالة'], active: 'نشط', pending: 'هذه الوحدة لم تُربط بالخادم بعد.', metrics: ['الوحدات التنظيمية','المسميات الوظيفية','المواقع الوظيفية'], names: ['الإدارة التنفيذية','إدارة المشاريع','الإدارة المالية'], titles: ['مدير تنفيذي','مدير مشاريع','محاسب'], positions: ['موقع المدير التنفيذي','موقع مدير المشاريع','موقع المحاسب'], overview: 'دليل المؤسسة', note: 'جميع البيانات المعروضة افتراضية.' },
  en: { brand: 'Institutional management', preview: 'Demo workspace — not connected to live data', nav: ['Overview','Organization structure','Job titles','Positions','Governance'], welcome: 'Welcome to MSALAWI', desc: 'One workspace for your organization', org: 'Demo organization', columns: ['Code','Name','Status'], active: 'Active', pending: 'This module is not connected to the server yet.', metrics: ['Organization units','Job titles','Positions'], names: ['Executive office','Projects department','Finance department'], titles: ['Executive director','Projects manager','Accountant'], positions: ['Executive director seat','Projects manager seat','Accountant seat'], overview: 'Organization directory', note: 'All displayed data is fictional.' }
}

function App() {
  const [lang, setLang] = useState<'ar'|'en'>('ar')
  const [page, setPage] = useState(0)
  const t = copy[lang]
  const rows = page === 2 ? t.titles : page === 3 ? t.positions : t.names
  return (
    <div className="workspace" dir={lang === 'ar' ? 'rtl' : 'ltr'} lang={lang}>
      <aside className="sidebar">
        <div className="brand">MSALAWI <small>{t.brand}</small></div>
        <nav aria-label={t.brand}>{t.nav.map((name, i) =>
          <button key={i} className={page === i ? 'selected' : ''} aria-current={page === i ? 'page' : undefined} onClick={() => setPage(i)}>{name}</button>
        )}</nav>
      </aside>
      <main className="content">
        <header><span>{t.org}</span><button className="language" onClick={() => setLang(lang === 'ar' ? 'en' : 'ar')}>{lang === 'ar' ? 'English' : 'العربية'}</button></header>
        <p className="notice" role="status">{t.preview}</p>
        <section className="heading"><h1>{page === 0 ? t.welcome : t.nav[page]}</h1><p>{t.desc}</p></section>
        {page === 0 && <div className="metrics">{t.metrics.map((name, i) => <button key={name} onClick={() => setPage(i + 1)}><span>{name}</span><strong>3</strong></button>)}</div>}
        <section className="panel">
          <h2>{page === 0 ? t.overview : t.nav[page]}</h2>
          {page === 4 ? <p>{t.pending}</p> : <div className="table-wrap"><table><thead><tr>{t.columns.map(x => <th key={x} scope="col">{x}</th>)}</tr></thead><tbody>{rows.map((name,i) => <tr key={i}><td dir="ltr">{['OU','OU','JT','PS'][page]}-00{i+1}</td><td>{name}</td><td>{t.active}</td></tr>)}</tbody></table></div>}
          <p className="footnote">{t.note}</p>
        </section>
      </main>
    </div>
  )
}

function entryPoint() {
  const mode = import.meta.env.VITE_WORKSPACE_MODE
  if (mode === 'demo' || (mode === undefined && import.meta.env.DEV)) {
    if (window.location.pathname === '/auth/callback') return <ConfigurationError/>
    return <App/>
  }
  if (mode !== 'live') return <ConfigurationError/>
  try {
    const config = readIdentityConfiguration(import.meta.env, window.location.origin)
    const manager = createIdentityManager(config)
    const bootstrap = createSessionBootstrap(manager)()
    return <OidcSessionApp manager={manager} bootstrap={bootstrap}/>
  } catch {
    return <ConfigurationError/>
  }
}

function ConfigurationError() {
  return <main className="content" dir="rtl" lang="ar">
    <section className="panel"><h1>MSALAWI</h1>
      <p role="alert">بيئة التشغيل غير مهيأة. يرجى التواصل مع مسؤول المنصة.</p>
      <p lang="en" dir="ltr">Workspace configuration is unavailable. Contact the platform administrator.</p>
    </section>
  </main>
}

const entry = entryPoint()
createRoot(document.getElementById('root')!).render(<React.StrictMode>{entry}</React.StrictMode>)
