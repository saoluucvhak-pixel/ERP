import { useCallback, useEffect, useState } from 'react'
import { get, post, put, session } from './api'
import { askForm, askText, askConfirm } from './ask'
import { DoneMsg, ErrorBox, ExportButton, Modal } from './common'
import { useAction } from './hooks'
import type { Done } from './done'
import { useFresh, useResetOnChange } from './fresh'
import { formatDate, formatDateTime, formatMoney, localDay, parseRate, parseSignedMoney, today } from './money'
import { MoneyInput } from './MoneyInput'
import { hasPermission, usePermissions } from './perms'
import { canStep, isTime, mayTax, periodName, TAX_ACTION, TAX_FORMS, TAX_STATUS, taxPeriods, vnMoment } from './taxlib'
import { TaxAppendices, XmlAppendices, type XmlAppendix } from './TaxAppendices'
import { useUnsavedGuard } from './unsaved'

interface Head { id: string; taxType: string; formCode: string; formKey: string; circular: string; periodFrom: string; periodTo: string; unitScope: string; kind: string; supplementNo: number; attempt: number; status: string
  submissionReference: string | null; submittedAt: string | null; preparedByName: string; preparedAt: string; rowVersion: number }
interface Line { code: string; label: string; kind: string; canEdit: boolean; negative: boolean; formula: string | null; formNote: string | null; computed: string | null; amount: string | null; difference: string | null; entered: boolean
  overrideReason: string | null; overrideByName: string | null; sourceNote: string | null; error: string | null }
interface Dossier { head: Head; title: string; formVerified: boolean; useLabel: string; formReason: string | null; formNote: string | null; supplementReason: string | null; note: string | null; previousId: string | null
  reviewedByName: string | null; approvedByName: string | null; receiptReference: string | null; decisionNote: string | null; lines: Line[]; checks: { rule: string; message: string; blocking: boolean; passed: boolean }[]
  blocking: string[]; events: { action: string; reference: string | null; note: string | null; at: string; byName: string }[] }
interface CompareLine { code: string; label: string; before: string | null; after: string | null; difference: string }
interface Compare { previousLabel: string; sameForm: boolean; changes: CompareLine[]; payableBefore: string; payableAfter: string; carryBefore: string | null; carryAfter: string | null; effects: string[] }
interface XmlCompare { main: XmlMain; appendices: XmlAppendix[] }
interface XmlMain { matched: number; differences: { code: string; label: string; draft: string | null; file: string | null; difference: string }[]; warnings: string[] }

const kindName = (h: Head) => (h.kind === 'Original' ? 'Lần đầu' : `Bổ sung lần ${h.supplementNo}`) + (h.attempt > 1 ? `, lập lần ${h.attempt}` : '')
const show = (l: Line, v: string | null) => v === null ? '' : l.kind === 'flag' ? (v === '1' ? 'Có' : 'Không') : l.kind === 'percent' ? `${formatMoney(v)}%` : formatMoney(v)
const nowTime = () => { const d = new Date(); return `${String(d.getHours()).padStart(2, '0')}:${String(d.getMinutes()).padStart(2, '0')}` }

export function TaxDossiers() {
  usePermissions()
  const [year, setYear] = useState(() => Number(today().slice(0, 4)))
  const [openId, setOpenId] = useState<string | null>(null)
  const [creating, setCreating] = useState<{ supplementOf: Head | null } | null>(null)
  const { value: rows, load } = useFresh<Head[]>(String(year))
  const { busy, error, run } = useAction()
  const reload = useCallback(() => run(() => load(() => get(`/tax/dossiers?year=${year}`))), [run, load, year])
  useEffect(() => { reload() }, [reload])
  const canPrepare = mayTax('tax.prepare', hasPermission)
  if (openId) return <DossierView key={openId} id={openId} onBack={() => { setOpenId(null); reload() }} onSupplement={h => setCreating({ supplementOf: h })} creating={creating && <CreateModal year={year} base={creating.supplementOf} onClose={() => setCreating(null)} onDone={id => { setCreating(null); setOpenId(id) }} />} />
  return <>
    <div className="toolbar">
      <label>Năm của kỳ tính thuế<select value={year} onChange={e => setYear(Number(e.target.value))}>{[1, 0, -1, -2, -3, -4, -5].map(d => Number(today().slice(0, 4)) + d).map(y => <option key={y}>{y}</option>)}</select></label>
      {canPrepare && <button className="primary" disabled={busy} onClick={() => setCreating({ supplementOf: null })}>Lập hồ sơ</button>}
    </div>
    <ErrorBox error={error} />
    {rows && (rows.length === 0 ? <p className="muted">Năm {year} chưa có hồ sơ nào.</p> : <div className="scroll"><table className="grid">
      <thead><tr><th>Mẫu</th><th>Kỳ</th><th>Loại</th><th>Trạng thái</th><th>Mã nộp</th><th>Người lập</th><th /></tr></thead>
      <tbody>{rows.map(r => <tr key={r.id}><td>{r.formCode}<div className="muted">{r.circular}</div></td><td>{periodName(r.periodFrom, r.periodTo)}{r.unitScope && <div className="muted">{r.unitScope}</div>}</td><td>{kindName(r)}</td>
        <td><span className={`badge ${r.status}`}>{TAX_STATUS[r.status]}</span></td><td>{r.submissionReference}</td><td>{r.preparedByName}<div className="muted">{formatDateTime(r.preparedAt)}</div></td>
        <td><button onClick={() => setOpenId(r.id)}>Mở</button></td></tr>)}</tbody></table></div>)}
    {creating && <CreateModal year={year} base={null} onClose={() => setCreating(null)} onDone={id => { setCreating(null); setOpenId(id) }} />}
  </>
}

interface Choice { key: string; circular: string; fit: 'Applies' | 'NeedsReason' | 'NotAllowed'; message: string; isDefault: boolean }

function CreateModal({ year, base, onClose, onDone }: { year: number; base: Head | null; onClose: () => void; onDone: (id: string) => void }) {
  const [code, setCode] = useState<string>(base?.formCode ?? TAX_FORMS[0].code)
  const yearly = TAX_FORMS.find(f => f.code === code)!.yearly
  const periods = taxPeriods(base ? Number(base.periodFrom.slice(0, 4)) : year, yearly)
  const [picked, setPicked] = useState('')
  const period = base ? periods.find(p => p.from === base.periodFrom && p.to === base.periodTo) ?? periods[0] : periods.find(p => p.value === picked) ?? periods[0]
  const [unit, setUnit] = useState(''), [formReason, setFormReason] = useState(''), [reason, setReason] = useState('')
  const [chosen, setChosen] = useState('')
  const { busy, error, run } = useAction()
  const key = `${code}|${period.from}|${period.to}`
  const { value: choices, load } = useFresh<Choice[]>(key)
  useResetOnChange(key, () => setChosen(''))
  useEffect(() => { run(() => load(() => get(`/tax/forms/choices?code=${encodeURIComponent(code)}&from=${period.from}&to=${period.to}`))) }, [run, load, code, period.from, period.to])
  // Khai bổ sung giữ mẫu của hồ sơ trước; còn lại theo mẫu mặc định của kỳ, không có mặc định thì người lập phải chọn.
  const formKey = chosen || (base ? base.formKey : choices?.find(c => c.isDefault)?.key ?? '')
  const pick = choices?.find(c => c.key === formKey)
  const needReason = base ? formKey !== base.formKey : pick?.fit === 'NeedsReason'
  const ready = !!pick && pick.fit !== 'NotAllowed' && (!needReason || !!formReason.trim()) && (!base || !!reason.trim())
  const save = () => { if (ready && !busy) void run(async () => { const d = await post<Dossier>('/tax/dossiers', { formKey, periodFrom: period.from, periodTo: period.to, kind: base ? 'Supplementary' : 'Original', unitScope: base ? base.unitScope : unit || null,
    formReason: formReason || null, supplementReason: reason || null }); onDone(d.head.id) }, { exclusive: true }) }
  return <Modal title={base ? `Khai bổ sung ${base.formCode} ${periodName(base.periodFrom, base.periodTo)}` : 'Lập hồ sơ khai thuế'} busy={busy} onClose={onClose}
    footer={<><button disabled={busy} onClick={onClose}>Đóng</button><button className="primary" disabled={!ready || busy} onClick={save}>Lập bản nháp</button></>}>
    <ErrorBox error={error} />
    <div className="form-grid">
      <label>Tờ khai<select value={code} disabled={!!base} onChange={e => { setCode(e.target.value); setPicked('') }}>{TAX_FORMS.map(f => <option key={f.code} value={f.code}>{f.label}</option>)}</select></label>
      <label>Kỳ tính thuế<select value={period.value} disabled={!!base} onChange={e => setPicked(e.target.value)}>{periods.map(p => <option key={p.value} value={p.value}>{p.label}</option>)}</select></label>
      {!base && <label>Đơn vị khai riêng (để trống nếu khai cho toàn công ty)<input value={unit} maxLength={50} onChange={e => setUnit(e.target.value)} /></label>}
      <label>Mẫu theo văn bản<select value={formKey} onChange={e => setChosen(e.target.value)}><option value="">Chọn mẫu</option>
        {(choices ?? []).map(c => <option key={c.key} value={c.key} disabled={c.fit === 'NotAllowed'}>{c.circular}{c.isDefault ? ' (đúng kỳ)' : ''}</option>)}</select></label>
      {needReason && <label>Căn cứ chọn mẫu này<input value={formReason} maxLength={500} onChange={e => setFormReason(e.target.value)} /></label>}
      {base && <label>Lý do khai bổ sung<input value={reason} maxLength={500} onChange={e => setReason(e.target.value)} /></label>}
    </div>
    {choices && !choices.some(c => c.isDefault) && !base && <p className="msg error">Kỳ này vắt qua hai văn bản nên phần mềm không tự chọn mẫu. Chọn một mẫu và ghi căn cứ.</p>}
    {pick && <p className="muted">{pick.message}</p>}
  </Modal>
}

function DossierView({ id, onBack, onSupplement, creating }: { id: string; onBack: () => void; onSupplement: (h: Head) => void; creating: React.ReactNode }) {
  const [d, setD] = useState<Dossier | null>(null)
  const [edits, setEdits] = useState<Record<string, { amount: string; reason: string }>>({})
  const [compare, setCompare] = useState<Compare | null>(null)
  const [changed, setChanged] = useState<CompareLine[] | null>(null)
  const [xml, setXml] = useState<XmlCompare | null>(null)
  const [done, setDone] = useState<Done | null>(null)
  const { busy, error, run } = useAction()
  const dirty = Object.keys(edits).length > 0
  useUnsavedGuard(dirty)
  const take = useCallback(async (next: Dossier) => {
    setD(next); setEdits({}); setXml(null); setChanged(null)
    setCompare(next.previousId ? await get<Compare | null>(`/tax/dossiers/${next.head.id}/compare`) : null)
  }, [])
  const load = useCallback(() => run(async () => take(await get(`/tax/dossiers/${id}`))), [run, take, id])
  useEffect(() => { load() }, [load])
  if (!d) return <><div className="toolbar"><button onClick={onBack}>← Danh sách hồ sơ</button></div><ErrorBox error={error} /></>
  const h = d.head, may = (s: Parameters<typeof canStep>[0]) => canStep(s, h.status, hasPermission)
  const step = (path: string, text: string, extra: object = {}) => run(async () => { setDone(null); await take(await post(`/tax/dossiers/${id}/${path}`, { rowVersion: h.rowVersion, ...extra })); setDone({ text }) }, { exclusive: true })
  const value = (l: Line) => edits[l.code]?.amount ?? (l.entered || l.amount !== null ? (l.amount === null ? '' : l.kind === 'flag' ? l.amount : formatMoney(l.amount)) : '')
  const parse = (l: Line, t: string) => l.kind === 'percent' ? parseRate(t) : parseSignedMoney(t)
  const wrong = d.lines.filter(l => edits[l.code] && edits[l.code].amount.trim() !== '' && parse(l, edits[l.code].amount) === null)
  const change = (l: Line, patch: Partial<{ amount: string; reason: string }>) => setEdits(e => ({ ...e, [l.code]: { amount: e[l.code]?.amount ?? value(l), reason: e[l.code]?.reason ?? l.overrideReason ?? '', ...patch } }))
  const save = () => run(async () => {
    const entries = Object.entries(edits).map(([code, e]) => ({ code, amount: e.amount.trim() === '' ? null : parse(d.lines.find(l => l.code === code)!, e.amount), reason: e.reason || null }))
    setDone(null); await take(await put(`/tax/dossiers/${id}`, { rowVersion: h.rowVersion, entries, note: null })); setDone({ text: 'Đã lưu và tính lại theo số mới nhất trên sổ.' })
  }, { exclusive: true })
  const result = async (title: string, label: string, note?: string) => askForm({ title, note, fields: [{ key: 'ref', label }, { key: 'date', label: 'Ngày', type: 'date', initial: today() }, { key: 'time', label: 'Giờ (giờ Việt Nam)', initial: nowTime(), check: v => isTime(v) ? null : 'Ghi giờ dạng 08:30.' }] })
  const editable = may('save')
  return <>
    <div className="toolbar"><button onClick={async () => { if (!dirty || await askConfirm('Rời hồ sơ?', 'Có số chưa lưu. Rời hồ sơ sẽ mất các số đó.', 'Rời hồ sơ', true)) onBack() }}>← Danh sách hồ sơ</button><h3>{d.title}</h3><span className={`badge ${h.status}`}>{TAX_STATUS[h.status]}</span></div>
    <div className={`msg ${d.formVerified ? 'ok' : 'error'}`} role="note"><b>{d.useLabel}</b></div>
    <ErrorBox error={error} /><DoneMsg done={done} />
    <section className="panel">
      <div>{h.formCode} theo {h.circular} · {periodName(h.periodFrom, h.periodTo)} · {kindName(h)}{h.unitScope && ` · đơn vị ${h.unitScope}`} · bản số {h.rowVersion}</div>
      <div className="muted">Lập: {h.preparedByName}, {formatDateTime(h.preparedAt)}{d.reviewedByName && ` · Soát: ${d.reviewedByName}`}{d.approvedByName && ` · Duyệt: ${d.approvedByName}`}{h.submissionReference && ` · Mã nộp: ${h.submissionReference}, ${formatDateTime(h.submittedAt)}`}{d.receiptReference && ` · Tiếp nhận: ${d.receiptReference}`}{d.decisionNote && ` · Kết quả: ${d.decisionNote}`}</div>
      {d.formReason && <div className="muted">Căn cứ chọn mẫu: {d.formReason}</div>}{d.supplementReason && <div className="muted">Lý do khai bổ sung: {d.supplementReason}</div>}{d.formNote && <div className="muted">{d.formNote}</div>}
      <div className="toolbar">
        {editable && <button className="primary" disabled={busy || wrong.length > 0} onClick={save}>{dirty ? 'Lưu và tính lại' : 'Tính lại từ sổ'}</button>}
        {may('review') && <button disabled={busy || dirty || d.blocking.length > 0} onClick={() => step('review', 'Đã soát hồ sơ.')}>Soát xong</button>}
        {may('approve') && <button className="primary" disabled={busy || d.blocking.length > 0} onClick={() => step('approve', 'Đã duyệt hồ sơ.')}>Duyệt</button>}
        {may('return') && <button disabled={busy} onClick={async () => { const reason = await askText('Lý do trả lại'); if (reason) step('return', 'Đã trả hồ sơ về người lập.', { reason }) }}>Trả lại…</button>}
        {may('submit') && <button disabled={busy} onClick={async () => { const a = await result('Ghi nhận đã nộp', 'Mã giao dịch nộp hồ sơ', 'Phần mềm không gửi hồ sơ. Chỉ ghi lại việc đã nộp ở cổng của cơ quan thuế. Sau bước này hồ sơ không sửa được nữa.'); if (a) step('submitted', 'Đã ghi nhận nộp. Hồ sơ đã khóa.', { reference: a.ref, at: vnMoment(a.date, a.time) }) }}>Ghi nhận đã nộp…</button>}
        {may('receive') && <button disabled={busy} onClick={async () => { const a = await result('Ghi nhận tiếp nhận', 'Số thông báo tiếp nhận'); if (a) step('received', 'Đã ghi nhận tiếp nhận.', { reference: a.ref, at: vnMoment(a.date, a.time) }) }}>Ghi nhận tiếp nhận…</button>}
        {may('decide') && ([[true, 'Được chấp nhận…'], [false, 'Không được chấp nhận…']] as const).map(([accepted, text]) => <button key={text} disabled={busy} onClick={async () => {
          const a = await result(text.replace('…', ''), accepted ? 'Số thông báo chấp nhận' : 'Lý do không được chấp nhận'); if (a) step('decision', 'Đã ghi kết quả.', { accepted, note: a.ref, at: vnMoment(a.date, a.time) }) }}>{text}</button>)}
        {may('ledger') && <button disabled={busy} onClick={async () => { const a = await askForm({ title: 'Đưa số phải nộp vào sổ nghĩa vụ', note: h.kind === 'Original' ? undefined : 'Hồ sơ bổ sung chỉ ghi phần chênh so với hồ sơ trước, vào đúng nghĩa vụ của hồ sơ trước.',
          fields: [{ key: 'authority', label: 'Cơ quan thuế quản lý' }, { key: 'due', label: 'Hạn nộp', type: 'date', optional: true }] })
          if (a) run(async () => { await post(`/tax/dossiers/${id}/obligation`, { authority: a.authority, code: null, dueDate: a.due || null }); setDone({ text: 'Đã đưa vào sổ nghĩa vụ thuế.' }) }) }}>Đưa vào sổ nghĩa vụ…</button>}
        {may('supplement') && <button disabled={busy} onClick={() => onSupplement(h)}>Lập khai bổ sung…</button>}
        {may('cancel') && <button disabled={busy} onClick={async () => { const reason = await askText('Lý do hủy hồ sơ'); if (reason) step('cancel', 'Đã hủy hồ sơ.', { reason }) }}>Hủy hồ sơ…</button>}
        {h.status !== 'Cancelled' && <button disabled={busy} onClick={() => run(async () => setChanged(await get(`/tax/dossiers/${id}/books`)))}>So với sổ hiện nay</button>}
        <label>So với tệp XML của phần mềm kê khai<input type="file" accept=".xml" disabled={busy} onChange={e => { const f = e.target.files?.[0]; e.target.value = ''; if (f) run(async () => setXml(await post(`/tax/dossiers/${id}/compare-xml`, { xml: await f.text() }))) }} /></label>
        {may('export') && <ExportButton fileName={`Du_thao_${h.formCode.replace(/\W/g, '_')}_${h.periodFrom}_${h.periodTo}`} sheet="Dự thảo tờ khai" title={d.title} disabled={busy || dirty}
          subtitle={`${d.useLabel}. ${h.formCode} theo ${h.circular}, ${periodName(h.periodFrom, h.periodTo)}, ${kindName(h)}, bản số ${h.rowVersion}`} columns={EXPORT_COLUMNS} rows={exportRows(d)}
          fetchRows={async () => exportRows(await post<Dossier>(`/tax/dossiers/${id}/export`))} />}
      </div>
    </section>
    {d.blocking.length > 0 && <div className="msg error" role="alert"><b>Chưa soát được vì còn {d.blocking.length} điểm:</b><ul>{d.blocking.map(b => <li key={b}>{b}</li>)}</ul></div>}
    {d.checks.filter(c => !c.passed && !c.blocking).map(c => <div key={c.rule} className="msg">Nên xem lại: {c.message}</div>)}
    {changed && <Changes title={changed.length === 0 ? 'Số trên sổ không đổi so với lúc lập.' : ['Submitted', 'Received', 'Accepted'].includes(h.status) ? 'Số trên sổ đã đổi sau khi nộp. Xem có phải khai bổ sung không.' : 'Số trên sổ đã đổi. Trả về bản nháp (nếu đã soát) rồi tính lại.'} rows={changed} before="Trên hồ sơ" after="Sổ hiện nay" />}
    {compare && <section className="panel" aria-label="So với hồ sơ trước"><h3>So với {compare.previousLabel.toLowerCase()}</h3>
      <ul>{compare.effects.map(e => <li key={e}>{e}</li>)}</ul>
      {compare.sameForm ? compare.changes.length > 0 && <Changes title="Chỉ tiêu thay đổi" rows={compare.changes} before="Hồ sơ trước" after="Hồ sơ này" /> : <p className="muted">Hai hồ sơ dùng hai mẫu khác nhau nên không so từng mã; chỉ so số phải nộp và số chuyển kỳ sau.</p>}</section>}
    {xml && <section className="panel" aria-label="So với tệp XML"><h3>{xml.main.differences.length === 0 ? `Khớp ${xml.main.matched} chỉ tiêu.` : `${xml.main.differences.length} chỉ tiêu lệch, ${xml.main.matched} chỉ tiêu khớp`}</h3>
      <ul>{xml.main.warnings.map(w => <li key={w}>{w}</li>)}</ul>
      {xml.main.differences.length > 0 && <Changes title="Chỉ tiêu lệch" rows={xml.main.differences.map(x => ({ code: x.code, label: x.label, before: x.draft, after: x.file, difference: x.difference }))} before="Dự thảo" after="Tệp XML" />}
      <XmlAppendices rows={xml.appendices} /></section>}
    <div className="scroll"><table className="grid">
      <thead><tr><th>Mã</th><th>Chỉ tiêu</th><th className="num">Số tính được</th><th className="num">Số trên hồ sơ</th><th>Lý do, nguồn</th></tr></thead>
      <tbody>{d.lines.map(l => { const e = edits[l.code], reasonNeeded = l.computed !== null || !!l.sourceNote; return <tr key={l.code}>
        <td>[{l.code}]</td><td style={{ whiteSpace: 'normal', minWidth: 220 }}>{l.label}{l.formNote && <div className="muted">{l.formNote}</div>}</td>
        <td className="num">{show(l, l.computed)}</td>
        <td className="num">{!editable || !l.canEdit ? <b>{show(l, l.amount)}</b> : l.kind === 'flag' ? <input type="checkbox" aria-label={`Chỉ tiêu ${l.code}`} checked={(e?.amount ?? l.amount) === '1'} onChange={x => change(l, { amount: x.target.checked ? '1' : '0' })} />
          : <MoneyInput signed aria-label={`Chỉ tiêu ${l.code}`} aria-invalid={wrong.includes(l)} value={value(l)} onChange={x => change(l, { amount: x.target.value })} style={{ width: 150 }} />}
          {l.difference && l.difference !== '0' && <div className="muted">chênh {formatMoney(l.difference)}</div>}</td>
        <td style={{ whiteSpace: 'normal', minWidth: 200 }}>{editable && l.canEdit && (e || l.entered) && reasonNeeded ? <input aria-label={`Lý do ${l.code}`} placeholder="Lý do nhập khác số tính được" value={e?.reason ?? l.overrideReason ?? ''} maxLength={500} onChange={x => change(l, { reason: x.target.value })} /> : l.overrideReason}
          {l.overrideByName && <div className="muted">{l.overrideByName} nhập</div>}{l.sourceNote && <div className="muted">{l.sourceNote}</div>}{l.formula && <div className="muted">{l.canEdit ? 'Đề xuất ' : ''}{l.formula}</div>}{l.error && <div style={{ color: 'var(--danger)' }}>{l.error}</div>}</td></tr> })}</tbody></table></div>
    <TaxAppendices id={id} version={h.rowVersion} canExport={may('export')} head={`${periodName(h.periodFrom, h.periodTo)}, ${kindName(h)}, bản số ${h.rowVersion}`} />
    <Receipts id={id} canAdd={mayTax('tax.result', hasPermission) || mayTax('tax.prepare', hasPermission)} />
    <section className="panel"><h3>Nhật ký hồ sơ</h3><div className="scroll"><table className="grid"><thead><tr><th>Lúc</th><th>Việc</th><th>Người</th><th>Tham chiếu, ghi chú</th></tr></thead>
      <tbody>{d.events.map((e, i) => <tr key={i}><td>{formatDateTime(e.at)}</td><td>{TAX_ACTION[e.action] ?? e.action}</td><td>{e.byName}</td><td style={{ whiteSpace: 'normal', overflowWrap: 'anywhere' }}>{[e.reference, e.note].filter(Boolean).join(' · ')}</td></tr>)}</tbody></table></div></section>
    {creating}
  </>
}

const EXPORT_COLUMNS = [{ header: 'Mã', width: 8 }, { header: 'Chỉ tiêu', width: 60 }, { header: 'Số tính được', numeric: true, width: 18 }, { header: 'Số trên hồ sơ', numeric: true, width: 18 }, { header: 'Lý do nhập khác', width: 30 }, { header: 'Nguồn', width: 50 }]
const exportRows = (d: Dossier) => [['', `${d.useLabel}. ${TAX_STATUS[d.head.status]}, bản số ${d.head.rowVersion}`, null, null, null, null], ...d.lines.map(l => [`[${l.code}]`, l.label, l.computed, l.amount, l.overrideReason, l.sourceNote])]

function Changes({ title, rows, before, after }: { title: string; rows: CompareLine[]; before: string; after: string }) {
  return <section className="panel" aria-label={title}><p><b>{title}</b></p>{rows.length > 0 && <div className="scroll"><table className="grid"><thead><tr><th>Mã</th><th>Chỉ tiêu</th><th className="num">{before}</th><th className="num">{after}</th><th className="num">Chênh</th></tr></thead>
    <tbody>{rows.map(r => <tr key={r.code}><td>[{r.code}]</td><td style={{ whiteSpace: 'normal' }}>{r.label}</td><td className="num">{r.before === null ? 'chưa có' : formatMoney(r.before)}</td><td className="num">{r.after === null ? 'chưa có' : formatMoney(r.after)}</td><td className="num">{formatMoney(r.difference)}</td></tr>)}</tbody></table></div>}</section>
}

interface Receipt { id: string; fileName: string; contentType: string; caption: string | null; uploadedAt: string }
/** Biên lai, thông báo của cơ quan thuế (PDF hoặc ảnh). Là chứng cứ nên không xóa. */
function Receipts({ id, canAdd }: { id: string; canAdd: boolean }) {
  const [list, setList] = useState<Receipt[]>([])
  const { busy, error, run } = useAction()
  const headers = () => ({ 'X-Device': 'web', ...(session.token ? { Authorization: `Bearer ${session.token}` } : {}), ...(session.companyId ? { 'X-Company-Id': session.companyId } : {}) })
  const load = useCallback(() => run(async () => setList(await get(`/attachments/tax_dossier/${id}`))), [run, id])
  useEffect(() => { load() }, [load])
  const add = async (f: File) => {
    const caption = await askText('Đây là giấy tờ gì', 'Thông báo tiếp nhận')
    if (caption) run(async () => {
      const r = await fetch(`/api/attachments/tax_dossier/${id}?${new URLSearchParams({ fileName: f.name, caption, uploadId: crypto.randomUUID() })}`, { method: 'POST', headers: { ...headers(), 'Content-Type': f.type || 'application/octet-stream' }, body: f })
      if (!r.ok) throw new Error((await r.json().catch(() => null))?.message ?? `Gửi tệp không được (mã ${r.status}).`)
      setList(await get(`/attachments/tax_dossier/${id}`))
    })
  }
  const download = (a: Receipt) => run(async () => {
    const r = await fetch(`/api/attachments/file/${a.id}`, { headers: headers() })
    if (!r.ok) throw new Error('Không tải được tệp.')
    const url = URL.createObjectURL(await r.blob()), link = document.createElement('a')
    link.href = url; link.download = a.fileName; link.click(); URL.revokeObjectURL(url)
  })
  return <section className="panel"><h3>Biên lai và thông báo của cơ quan thuế</h3><ErrorBox error={error} />
    {list.length === 0 ? <p className="muted">Chưa có tệp nào.</p> : <ul>{list.map(a => <li key={a.id}><button className="link" disabled={busy} onClick={() => download(a)}>{a.caption ?? a.fileName}</button> <span className="muted">{a.fileName}, {formatDate(localDay(a.uploadedAt))}</span></li>)}</ul>}
    {canAdd && <label>Đính kèm tệp PDF hoặc ảnh (tối đa 8 MB)<input type="file" accept=".pdf,image/jpeg,image/png,image/webp" disabled={busy} onChange={e => { const f = e.target.files?.[0]; e.target.value = ''; if (f) void add(f) }} /></label>}</section>
}
