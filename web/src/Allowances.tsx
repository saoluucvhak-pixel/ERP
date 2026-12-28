import { useCallback, useEffect, useMemo, useState } from 'react'
import { get, post } from './api'
import { askForm } from './ask'
import { AccountSelect, DoneMsg, ErrorBox, ExportButton, Modal } from './common'
import { type Info, voucherLink } from './done'
import { useFresh, useResetOnChange } from './fresh'
import { useAction, useCatalog } from './hooks'
import { STATUS_VI } from './labels'
import { formatDate, formatMoney, optionalRate, parseMoney, parseWholeNumber, today } from './money'
import { PriceInput } from './MoneyInput'
import { intentTab } from './opentarget'
import { QtyInput } from './QtyInput'
import { confirmLeave, useDraftGuard, useUnsavedGuard } from './unsaved'

type Kind = 'Receivable' | 'Inventory'
interface Line { lineNo: number; journalLineId: string | null; voucherNumber: string | null; dueDate: string | null; partnerCode: string | null; partnerName: string | null; itemId: string | null; itemCode: string | null; itemName: string | null; unit: string | null; quantity: string | null; amount: string; overdueMonths: number | null; percent: string | null; netRealizable: string | null; required: string; previousRequired: string; evidence: string | null }
interface Preview { kind: Kind; asOf: string; provisionAccountCode: string; expenseAccountId: string; expenseAccountCode: string; required: string; existing: string; difference: string; lines: Line[]; problems: string[]; notes: string[]; fingerprint: string }
interface Run { id: string; number: string; kind: Kind; asOf: string; required: string; existing: string; difference: string; voucherId: string; voucherNumber: string; voucherStatus: string; note: string | null }
interface Policy { id: string; effectiveFrom: string; brackets: { fromMonths: number; percent: string }[]; basis: string; superseded: boolean }

const change = (v: string) => (v === '0' ? 'Không thay đổi' : v.startsWith('-') ? `Hoàn nhập ${formatMoney(v.slice(1))}` : `Trích thêm ${formatMoney(v)}`)

/** Dự phòng nợ phải thu khó đòi và dự phòng giảm giá hàng tồn kho: tính số cần có tại một ngày, so với sổ, lập chứng từ trích thêm hoặc hoàn nhập phần chênh lệch. */
export function AllowancesView() {
  const [tab, show] = useState(() => intentTab(['Receivable', 'Inventory', 'policy'], 'Receivable'))
  const go = async (t: typeof tab) => { if (t !== tab && await confirmLeave()) show(t) }
  return (
    <>
      <div className="toolbar"><h2>Dự phòng</h2>
        <button className={tab === 'Receivable' ? 'primary' : ''} onClick={() => go('Receivable')}>Nợ phải thu khó đòi</button>
        <button className={tab === 'Inventory' ? 'primary' : ''} onClick={() => go('Inventory')}>Giảm giá hàng tồn kho</button>
        <button className={tab === 'policy' ? 'primary' : ''} onClick={() => go('policy')}>Bậc trích theo tuổi nợ</button></div>
      {tab === 'policy' ? <Policies /> : <Compute key={tab} kind={tab as Kind} />}
    </>
  )
}

function Compute({ kind }: { kind: Kind }) {
  const { accounts } = useCatalog()
  const debt = kind === 'Receivable'
  const [asOf, setAsOf] = useState(today())
  const [expense, setExpense] = useState('')
  const [note, setNote] = useState('')
  const [special, setSpecial] = useState<Record<string, { percent: string; reason: string }>>({})
  const [values, setValues] = useState<Record<string, { value: string; evidence: string }>>({})
  const [runs, setRuns] = useState<Run[]>([])
  const [detail, setDetail] = useState<{ row: Run; lines: Line[] } | null>(null)
  const [info, setInfo] = useState<Info>(null)
  const { busy, error, run } = useAction()
  const input = useMemo(() => ({ kind, asOf, expenseAccountId: expense || null, note: note || null, overrides: Object.entries(special).map(([journalLineId, s]) => ({ journalLineId, percent: s.percent, reason: s.reason })), values }), [kind, asOf, expense, note, special, values])
  const key = JSON.stringify(input)
  const { value: seen, ready, load: fetchPreview } = useFresh<Preview>(key)
  const [last, setLast] = useState<Preview | null>(null)   // bảng để nhập giá trị thuần, tỷ lệ riêng vẫn hiện sau khi đổi ô nhập; số chỉ dùng được khi tính lại
  useUnsavedGuard(Object.keys(special).length + Object.keys(values).length > 0)
  useResetOnChange(asOf, () => { setLast(null); setSpecial({}) })
  const loadRuns = useCallback(() => run(async () => setRuns(await get<Run[]>(`/allowances/runs?kind=${kind}`))), [run, kind])
  useEffect(() => { loadRuns() }, [loadRuns])
  const body = () => ({ kind, asOf, expenseAccountId: input.expenseAccountId, note: input.note, overrides: input.overrides,
    netRealizable: Object.entries(values).filter(([, v]) => v.value.trim()).map(([itemId, v]) => { const unitValue = parseMoney(v.value); if (unitValue === null) throw new Error(`Giá trị thuần "${v.value}" không hợp lệ.`); return { itemId, unitValue, evidence: v.evidence } }) })
  const preview = () => run(async () => { setInfo(null); setLast(await fetchPreview(() => post<Preview>('/allowances/preview', body())) ?? null) })
  const create = () => run(async () => {
    const v = await post<{ id: string; number: string }>('/allowances/voucher', { ...body(), fingerprint: seen!.fingerprint })
    setSpecial({}); setValues({}); setNote(''); setLast(null)
    setInfo({ text: `Đã lập chứng từ dự phòng ${v.number} (nháp). Duyệt và ghi sổ ở màn Chứng từ.`, links: [voucherLink(v.id, v.number)] })
    setRuns(await get<Run[]>(`/allowances/runs?kind=${kind}`))
  })
  const setRate = async (l: Line) => {
    const id = l.journalLineId!, old = special[id]
    const a = await askForm({ title: `Tỷ lệ riêng cho ${l.voucherNumber}`, note: `${l.partnerCode} – ${l.partnerName}, còn nợ ${formatMoney(l.amount)}. Dùng khi khách phá sản, bỏ trốn, mất khả năng thanh toán, hoặc khoản nợ có bảo đảm.`, fields: [{ key: 'percent', label: 'Tỷ lệ trích (%)', type: 'quantity', initial: old ? formatMoney(old.percent) : '' }, { key: 'reason', label: 'Lý do, căn cứ', initial: old?.reason ?? '' }] })
    if (!a) return
    run(async () => { const percent = optionalRate(a.percent, 'Tỷ lệ trích'); if (percent === null) throw new Error('Nhập tỷ lệ trích.'); setSpecial(s => ({ ...s, [id]: { percent, reason: a.reason } })) })
  }
  const lines = last?.lines ?? [], cols = debt ? 8 : 9
  const head = debt ? ['Khách hàng', 'Chứng từ', 'Hạn', 'Số tháng quá hạn', 'Còn nợ', 'Tỷ lệ %', 'Cần trích', 'Lần trước'] : ['Vật tư', 'ĐVT', 'Tồn', 'Giá gốc', 'Giá trị thuần một đơn vị', 'Chứng cứ', 'Giá trị thuần', 'Cần trích', 'Lần trước']
  return (
    <>
      <div className="toolbar">
        <label>Tính đến ngày<input type="date" value={asOf} onChange={e => setAsOf(e.target.value)} /></label>
        <label>Tài khoản chi phí<AccountSelect accounts={accounts} value={expense} onChange={setExpense} /></label>
        <label>Ghi chú<input value={note} onChange={e => setNote(e.target.value)} /></label>
        <button className="primary" disabled={busy || !asOf} onClick={preview}>Tính dự phòng</button>
        {last && <ExportButton fileName={`${debt ? 'Du_phong_no_kho_doi' : 'Du_phong_giam_gia_hang'}_${asOf}`} sheet="Dự phòng" title={debt ? 'Bảng tính dự phòng nợ phải thu khó đòi' : 'Bảng tính dự phòng giảm giá hàng tồn kho'} subtitle={`Đến ngày ${formatDate(asOf)}`} disabled={!ready}
          columns={head.map((header, i) => ({ header, width: i ? 16 : 34, numeric: debt ? i > 2 : [2, 3, 4, 6, 7, 8].includes(i) }))}
          rows={lines.map(l => debt ? [`${l.partnerCode} – ${l.partnerName}`, l.voucherNumber, formatDate(l.dueDate), l.overdueMonths === null ? null : String(l.overdueMonths), l.amount, l.percent, l.required, l.previousRequired]
            : [`${l.itemCode} – ${l.itemName}`, l.unit, l.quantity, l.amount, parseMoney(values[l.itemId!]?.value ?? ''), l.evidence, l.netRealizable, l.required, l.previousRequired])} />}
      </div>
      <p className="muted">Để trống tài khoản chi phí thì lấy theo vai trò đã khai ở Thiết lập. {debt ? 'Tỷ lệ lấy theo bậc trích đang áp dụng ở ngày tính; khoản chưa có hạn thanh toán chỉ trích khi khai tỷ lệ riêng.' : 'Chỉ trích mặt hàng có giá trị thuần có thể thực hiện được thấp hơn giá gốc.'}</p>
      <ErrorBox error={error} />
      {!error && <DoneMsg done={info} />}
      {last && !ready && <div className="msg error">Đã đổi điều kiện hoặc số nhập: bấm "Tính dự phòng" để tính lại trước khi lập chứng từ.</div>}
      {last && <div className="panel">
        {ready && <p>Cần có <b>{formatMoney(last.required)}</b> · Đang có trên TK {last.provisionAccountCode} <b>{formatMoney(last.existing)}</b> · <b>{change(last.difference)}</b> (TK chi phí {last.expenseAccountCode})</p>}
        {ready && last.problems.map(p => <div key={p} className="msg error">{p}</div>)}
        {ready && last.notes.map(n => <p key={n} className="muted">{n}</p>)}
        <div className="scroll"><table className="grid">
          <thead><tr>{head.map((h, i) => <th key={h} className={(debt ? i > 2 : [2, 3, 4, 6, 7, 8].includes(i)) ? 'num' : undefined}>{h}</th>)}</tr></thead>
          <tbody>{lines.map(l => debt ? <tr key={l.journalLineId}><td>{l.partnerCode} – {l.partnerName}</td><td>{l.voucherNumber}</td><td>{l.dueDate ? formatDate(l.dueDate) : 'chưa có hạn'}</td><td className="num">{l.overdueMonths ?? ''}</td><td className="num">{formatMoney(l.amount)}</td>
            <td className="num">{formatMoney((special[l.journalLineId!] ?? l).percent)} <button className="link" disabled={busy} onClick={() => setRate(l)}>Tỷ lệ riêng</button>{special[l.journalLineId!] && <div className="muted">{special[l.journalLineId!].reason} <button className="link" onClick={() => setSpecial(s => { const n = { ...s }; delete n[l.journalLineId!]; return n })}>Bỏ</button></div>}</td>
            <td className="num">{ready ? formatMoney(l.required) : ''}</td><td className="num">{l.previousRequired === '0' ? '' : formatMoney(l.previousRequired)}</td></tr>
            : <tr key={l.itemId}><td>{l.itemCode} – {l.itemName}</td><td>{l.unit}</td><td className="num">{formatMoney(l.quantity)}</td><td className="num">{formatMoney(l.amount)}</td>
              <td className="num"><PriceInput size={12} aria-label={`Giá trị thuần ${l.itemCode}`} value={values[l.itemId!]?.value ?? ''} onChange={e => setValues(v => ({ ...v, [l.itemId!]: { evidence: v[l.itemId!]?.evidence ?? '', value: e.target.value } }))} /></td>
              <td><input aria-label={`Chứng cứ ${l.itemCode}`} value={values[l.itemId!]?.evidence ?? ''} placeholder="báo giá, hợp đồng bán…" onChange={e => setValues(v => ({ ...v, [l.itemId!]: { value: v[l.itemId!]?.value ?? '', evidence: e.target.value } }))} /></td>
              <td className="num">{ready ? formatMoney(l.netRealizable) : ''}</td><td className="num">{ready ? formatMoney(l.required) : ''}</td><td className="num">{l.previousRequired === '0' ? '' : formatMoney(l.previousRequired)}</td></tr>)}
            {lines.length === 0 && <tr><td colSpan={cols} className="muted">{debt ? 'Không có khoản phải thu nào còn mở.' : 'Không có hàng tồn kho.'}</td></tr>}</tbody>
        </table></div>
        <button className="primary" disabled={busy || !ready || !seen || seen.problems.length > 0 || seen.difference === '0'} onClick={create}>Lập chứng từ dự phòng</button>
      </div>}
      <section className="panel" aria-label="Các lần trích dự phòng"><h3>Các lần trích, hoàn nhập đã lập</h3>
        <div className="scroll"><table className="grid"><thead><tr><th>Số</th><th>Đến ngày</th><th className="num">Cần có</th><th className="num">Đã có</th><th>Kết quả</th><th>Chứng từ</th><th /></tr></thead>
          <tbody>{runs.map(r => <tr key={r.id}><td>{r.number}</td><td>{formatDate(r.asOf)}</td><td className="num">{formatMoney(r.required)}</td><td className="num">{formatMoney(r.existing)}</td><td>{change(r.difference)}</td><td>{r.voucherNumber} ({STATUS_VI[r.voucherStatus] ?? r.voucherStatus})</td>
            <td><button disabled={busy} onClick={() => run(async () => setDetail(await get<{ row: Run; lines: Line[] }>(`/allowances/runs/${r.id}`)))}>Chi tiết</button></td></tr>)}
            {runs.length === 0 && !busy && !error && <tr><td colSpan={7} className="muted">Chưa có lần trích dự phòng nào.</td></tr>}</tbody></table></div></section>
      {detail && <Modal title={`Dự phòng ${detail.row.number}`} onClose={() => setDetail(null)} footer={<button onClick={() => setDetail(null)}>Đóng</button>}>
        <p>Đến ngày {formatDate(detail.row.asOf)} · {change(detail.row.difference)} · Chứng từ {detail.row.voucherNumber}{detail.row.note && ` · ${detail.row.note}`}</p>
        <div className="scroll"><table className="grid"><thead><tr><th>{debt ? 'Khách hàng' : 'Vật tư'}</th><th>{debt ? 'Chứng từ' : 'Tồn'}</th><th className="num">{debt ? 'Còn nợ' : 'Giá gốc'}</th><th className="num">{debt ? 'Tỷ lệ %' : 'Giá trị thuần'}</th><th className="num">Cần trích</th><th>Căn cứ</th></tr></thead>
          <tbody>{detail.lines.map(l => <tr key={l.lineNo}><td>{l.partnerCode ?? l.itemCode} – {l.partnerName ?? l.itemName}</td><td>{debt ? l.voucherNumber : `${formatMoney(l.quantity)} ${l.unit ?? ''}`}</td><td className="num">{formatMoney(l.amount)}</td><td className="num">{formatMoney(debt ? l.percent : l.netRealizable)}</td><td className="num">{formatMoney(l.required)}</td>
            <td>{l.evidence ?? (l.overdueMonths === null ? '' : `quá hạn ${l.overdueMonths} tháng`)}</td></tr>)}</tbody></table></div>
      </Modal>}
    </>
  )
}

const BLANK = { from: `${today().slice(0, 4)}-01-01`, basis: '', brackets: [{ months: '', percent: '' }] }

/** Bậc trích do công ty khai theo quy định đang áp dụng; phần mềm không điền sẵn tỷ lệ. Đổi bậc là thêm bản mới, bản cũ giữ nguyên. */
function Policies() {
  const [rows, setRows] = useState<Policy[]>([])
  const [form, setForm] = useState(BLANK)
  const [info, setInfo] = useState('')
  const [, markSaved] = useDraftGuard(form)
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => setRows(await get<Policy[]>('/allowances/policies'))), [run])
  useEffect(() => { load() }, [load])
  const upd = (i: number, p: Partial<{ months: string; percent: string }>) => setForm(f => ({ ...f, brackets: f.brackets.map((b, j) => (j === i ? { ...b, ...p } : b)) }))
  const save = () => run(async () => {
    const brackets = form.brackets.filter(b => b.months.trim() || b.percent.trim()).map(b => {
      const fromMonths = parseWholeNumber(b.months), percent = optionalRate(b.percent, 'Tỷ lệ trích')
      if (fromMonths === null || percent === null) throw new Error('Mỗi bậc cần số tháng quá hạn (số nguyên) và tỷ lệ trích.')
      return { fromMonths, percent }
    })
    await post('/allowances/policies', { effectiveFrom: form.from, basis: form.basis, brackets })
    setForm(BLANK); markSaved(BLANK); await load(); setInfo('Đã lưu bậc trích dự phòng.')
  })
  return (
    <>
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok">{info}</div>}
      <div className="panel">
        <div className="form-row"><label>Áp dụng từ ngày<input type="date" value={form.from} onChange={e => setForm({ ...form, from: e.target.value })} /></label>
          <label style={{ flex: 1, minWidth: 240 }}>Căn cứ (văn bản, quyết định của công ty)<input value={form.basis} onChange={e => setForm({ ...form, basis: e.target.value })} /></label></div>
        <table className="grid"><thead><tr><th className="num">Quá hạn từ (tháng)</th><th className="num">Tỷ lệ trích (%)</th><th /></tr></thead>
          <tbody>{form.brackets.map((b, i) => <tr key={i}><td className="num"><input className="num" inputMode="numeric" size={6} aria-label={`Số tháng bậc ${i + 1}`} value={b.months} onChange={e => upd(i, { months: e.target.value })} /></td>
            <td className="num"><QtyInput className="num" size={6} aria-label={`Tỷ lệ bậc ${i + 1}`} value={b.percent} onChange={e => upd(i, { percent: e.target.value })} /></td>
            <td>{form.brackets.length > 1 && <button onClick={() => setForm({ ...form, brackets: form.brackets.filter((_, j) => j !== i) })}>Bỏ</button>}</td></tr>)}</tbody></table>
        <div className="toolbar"><button onClick={() => setForm({ ...form, brackets: [...form.brackets, { months: '', percent: '' }] })}>Thêm bậc</button><button className="primary" disabled={busy} onClick={save}>Lưu bậc trích</button></div>
      </div>
      <table className="grid"><thead><tr><th>Áp dụng từ</th><th>Các bậc</th><th>Căn cứ</th><th>Trạng thái</th></tr></thead>
        <tbody>{rows.map(p => <tr key={p.id}><td>{formatDate(p.effectiveFrom)}</td><td>{p.brackets.map(b => <div key={b.fromMonths}>Từ {b.fromMonths} tháng: {formatMoney(b.percent)}%</div>)}</td><td>{p.basis}</td><td>{p.superseded ? 'Đã thay bằng bản khai sau cùng ngày' : 'Đang dùng cho kỳ từ ngày áp dụng'}</td></tr>)}
          {rows.length === 0 && !busy && !error && <tr><td colSpan={4} className="muted">Chưa khai bậc trích. Khai theo quy định công ty đang áp dụng trước khi tính dự phòng nợ phải thu.</td></tr>}</tbody></table>
    </>
  )
}
