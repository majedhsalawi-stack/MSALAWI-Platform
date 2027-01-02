import { useEffect, useRef, useState } from 'react'
import type { FormEvent } from 'react'
import { ApiError, createInstitutionalClient } from './institutionalApi'
import type { ManagedUnit, UnitManagementInput, UnitManagementSnapshot } from './institutionalApi'

type Client = ReturnType<typeof createInstitutionalClient>
type Language = 'ar'|'en'
const types = ['administration','department','section','unit','branch','office','committee','division','team']
const typesAr = ['إدارة','قسم','شعبة','وحدة','فرع','مكتب','لجنة','قطاع','فريق']
const copy = {
  ar: { title:'إدارة الهيكل التنظيمي', add:'إضافة وحدة', edit:'تعديل الوحدة', refresh:'تحديث الوحدات', save:'حفظ الوحدة', create:'إنشاء الوحدة', cancel:'إلغاء', code:'الرمز', ar:'الاسم العربي', en:'الاسم الإنجليزي', type:'نوع الوحدة', parent:'الوحدة الأم', root:'وحدة رئيسية', status:'نشطة', inactive:'غير نشطة', revision:'الإصدار', saved:'تم حفظ الوحدة', conflict:'تعارض في الإصدار أو الرمز أو الارتباط. حدّث البيانات وتحقق من الوحدات والوظائف المرتبطة قبل المحاولة.', error:'تعذر تنفيذ الإجراء', invalid:'تحقق من الحقول المطلوبة', readOnly:'عرض فقط', history:'آخر التعديلات', before:'قبل', after:'بعد', created:'إنشاء', updated:'تعديل', hidden:'غير متاح', empty:'لا توجد وحدات', actor:'المنفذ' },
  en: { title:'Organization unit management', add:'Add unit', edit:'Edit unit', refresh:'Refresh units', save:'Save unit', create:'Create unit', cancel:'Cancel', code:'Code', ar:'Arabic name', en:'English name', type:'Unit type', parent:'Parent unit', root:'Root unit', status:'Active', inactive:'Inactive', revision:'Revision', saved:'Unit saved', conflict:'Revision, code or hierarchy conflict. Refresh and check related units and positions before retrying.', error:'Unable to complete action', invalid:'Check required fields', readOnly:'Read only', history:'Recent changes', before:'Before', after:'After', created:'Created', updated:'Updated', hidden:'Unavailable', empty:'No units', actor:'Actor' }
}
const blank = ():UnitManagementInput => ({parentId:null,code:'',nameAr:'',nameEn:'',unitType:'department',active:true})
export function OrganizationUnitManager({client,tenant,lang,onChanged}:{client:Client;tenant:string;lang:Language;onChanged:()=>void}) {
  const t=copy[lang]
  const [snapshot,setSnapshot]=useState<UnitManagementSnapshot|null>(null)
  const [draft,setDraft]=useState<UnitManagementInput|null>(null)
  const [editing,setEditing]=useState<string|null>(null)
  const [busy,setBusy]=useState(false)
  const [message,setMessage]=useState('')
  const [reload,setReload]=useState(0)
  const pending=useRef<AbortController|null>(null)
  useEffect(()=>{
    const controller=new AbortController()
    client.unitManagement(tenant,controller.signal).then(data=>{
      if(!controller.signal.aborted)setSnapshot(data)
    }).catch(()=>{if(!controller.signal.aborted)setSnapshot(null)})
    return ()=>controller.abort()
  },[client,tenant,reload])
  useEffect(()=>()=>pending.current?.abort(),[client,tenant])
  function begin(unit?:ManagedUnit) {
    setMessage('');setEditing(unit?.id??null)
    setDraft(unit ? {parentId:unit.parentId,code:unit.code,nameAr:unit.nameAr,nameEn:unit.nameEn,unitType:unit.unitType,active:unit.active,revision:unit.revision}:blank())
  }
  function patch(update:Partial<UnitManagementInput>){setDraft(value=>value?{...value,...update}:value)}
  async function save(event:FormEvent) {
    event.preventDefault()
    if(!draft||busy||!snapshot?.canManage)return
    const controller=new AbortController()
    pending.current=controller;setBusy(true);setMessage('')
    try {
      if(editing)await client.updateUnit(tenant,editing,draft,controller.signal)
      else await client.createUnit(tenant,draft,controller.signal)
      if(!controller.signal.aborted){
        setDraft(null);setEditing(null);setMessage(t.saved);setReload(v=>v+1);onChanged()
      }
    } catch(error) {
      if(!controller.signal.aborted)setMessage(error instanceof ApiError&&error.status===409?t.conflict:error instanceof ApiError&&error.status===400?t.invalid:t.error)
    } finally {
      if(!controller.signal.aborted)setBusy(false)
    }
  }
  if(!snapshot)return null
  const typeLabel=(type:string)=>lang==='ar'&&types.includes(type)?typesAr[types.indexOf(type)]:type
  const unitName=(id:string|null)=>id?snapshot.units.find(u=>u.id===id)?.code??t.hidden:t.root
  const excluded=new Set<string>()
  if(editing){
    excluded.add(editing)
    for(let i=0;i<snapshot.units.length;i++){
      let changed=false
      for(const unit of snapshot.units)if(unit.parentId&&excluded.has(unit.parentId)&&!excluded.has(unit.id)){excluded.add(unit.id);changed=true}
      if(!changed)break
    }
  }
  return <section className="panel" aria-label={t.title} lang={lang} dir={lang==='ar'?'rtl':'ltr'}>
    <h3>{t.title}</h3>
    <div className="directory-tabs">
      {snapshot.canManage?<button disabled={busy} onClick={()=>begin()}>{t.add}</button>:<span>{t.readOnly}</span>}
      <button disabled={busy} onClick={()=>{setDraft(null);setEditing(null);setMessage('');setReload(v=>v+1)}}>{t.refresh}</button>
    </div>
    {message&&<p role="status">{message}</p>}
    {draft&&<form onSubmit={save}>
      <label>{t.code}<input data-testid="unit-code" dir="ltr" required maxLength={80} pattern="[A-Za-z0-9][A-Za-z0-9._-]*" value={draft.code} disabled={busy} onChange={e=>patch({code:e.target.value})}/></label>
      <label>{t.ar}<input data-testid="unit-name-ar" dir="rtl" required maxLength={250} value={draft.nameAr} disabled={busy} onChange={e=>patch({nameAr:e.target.value})}/></label>
      <label>{t.en}<input data-testid="unit-name-en" dir="ltr" required maxLength={250} value={draft.nameEn} disabled={busy} onChange={e=>patch({nameEn:e.target.value})}/></label>
      <label>{t.type}<select data-testid="unit-type" value={draft.unitType} disabled={busy} onChange={e=>patch({unitType:e.target.value})}>
        {!types.includes(draft.unitType)&&<option value={draft.unitType}>{draft.unitType}</option>}
        {types.map(type=><option key={type} value={type}>{typeLabel(type)}</option>)}
      </select></label>
      <label>{t.parent}<select data-testid="unit-parent" value={draft.parentId??''} disabled={busy} onChange={e=>patch({parentId:e.target.value||null})}>
        <option value="">{t.root}</option>
        {snapshot.units.filter(u=>!excluded.has(u.id)&&(u.active||u.id===draft.parentId)).map(u=><option key={u.id} value={u.id}>{u.code} — {lang==='ar'?u.nameAr:u.nameEn}</option>)}
      </select></label>
      {editing&&<label><input data-testid="unit-active" type="checkbox" checked={draft.active??true} disabled={busy} onChange={e=>patch({active:e.target.checked})}/>{t.status}</label>}
      <button type="submit" disabled={busy}>{editing?t.save:t.create}</button>
      <button type="button" disabled={busy} onClick={()=>{setDraft(null);setEditing(null);setMessage('')}}>{t.cancel}</button>
    </form>}
    {snapshot.units.length===0?<p>{t.empty}</p>:<div className="table-wrap"><table>
      <thead><tr>{[t.code,t.ar,t.en,t.type,t.parent,t.status,t.revision].map(x=><th key={x} scope="col">{x}</th>)}{snapshot.canManage&&<th scope="col">{t.edit}</th>}</tr></thead>
      <tbody>{snapshot.units.map(u=><tr key={u.id} data-testid={'managed-unit-'+u.code}>
        <td dir="ltr">{u.code}</td><td dir="rtl">{u.nameAr}</td><td dir="ltr">{u.nameEn}</td><td>{typeLabel(u.unitType)}</td><td dir="ltr">{unitName(u.parentId)}</td><td>{u.active?t.status:t.inactive}</td><td>{u.revision}</td>
        {snapshot.canManage&&<td><button disabled={busy} onClick={()=>begin(u)}>{t.edit}</button></td>}
      </tr>)}</tbody></table></div>}
    <h4>{t.history} ({snapshot.eventLimit})</h4>
    <div className="table-wrap"><table><tbody>{snapshot.events.map(e=><tr key={e.id}>
      <td>{new Date(e.occurredAt).toLocaleString(lang==='ar'?'ar-SA':'en-GB')}</td><td dir="ltr">{e.after.code}</td><td>{t[e.action]}</td>
      <td>{t.actor}: <span dir="ltr">{e.actorId??t.hidden}</span></td><td><details><summary>{t.before} / {t.after}</summary>
      <pre dir="ltr">{JSON.stringify(e.before,null,2)}</pre><pre dir="ltr">{JSON.stringify(e.after,null,2)}</pre></details></td>
    </tr>)}</tbody></table></div>
  </section>
}
