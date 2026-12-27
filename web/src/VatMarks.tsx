import { useState } from 'react'
import { get, post } from './api'
import { askForm } from './ask'
import { ErrorBox, ExportButton } from './common'
import { useAction } from './hooks'
import { useFresh } from './fresh'
import { formatDate, formatMoney } from './money'
import { apportionRows, MARK_KIND, type Apportionment, type MarkKind, type VatMarkRow } from './taxbudget'

/** Bảng phân bổ thuế đầu vào dùng chung của lần xem trước: doanh thu chịu thuế, không chịu thuế, tỷ lệ và số không được khấu trừ. */
export function ApportionmentTable({ a }: { a: Apportionment }) {
  return <div className="panel" aria-label="Phân bổ thuế đầu vào dùng chung" style={{ maxWidth: 680 }}>
    <strong>Phân bổ thuế GTGT đầu vào dùng chung {a.annual ? 'cả năm' : 'trong kỳ'}: {formatDate(a.from)} đến {formatDate(a.to)}</strong>
    <table className="grid"><tbody>
      {apportionRows(a).map(([label, value], i) => <tr key={label}><td>{i === 7 ? <b>{label}</b> : label}</td><td className="num">{i === 7 ? <b>{formatMoney(value)}</b> : formatMoney(value)}</td></tr>)}
      <tr><td>Tỷ lệ được khấu trừ</td><td className="num">{formatMoney(a.deductiblePercent)}%</td></tr>
    </tbody></table>
    <p className="muted">{a.note}</p>
    <ExportButton fileName={`Phan_bo_GTGT_dau_vao_${a.from}_${a.to}`} sheet="Phân bổ GTGT" title="Bảng phân bổ thuế GTGT đầu vào dùng chung" subtitle={`Từ ngày ${formatDate(a.from)} đến ngày ${formatDate(a.to)}`}
      columns={[{ header: 'Chỉ tiêu', width: 60 }, { header: 'Số tiền', numeric: true }]} rows={[...apportionRows(a), ['Tỷ lệ được khấu trừ (%)', a.deductiblePercent]]} />
  </div>
}

/** Đánh dấu dòng thuế đầu vào đã ghi sổ là dùng chung hoặc chỉ cho hoạt động không chịu thuế. Không sửa sổ cái: dấu cũ được gỡ và giữ dấu vết. */
export function VatInputMarks({ from: initialFrom, to: initialTo, onChanged }: { from: string; to: string; onChanged: () => void }) {
  const [from, setFrom] = useState(initialFrom)
  const [to, setTo] = useState(initialTo)
  const [picked, setPicked] = useState<Set<string>>(new Set())
  const { value: rows, ready, load: fetchRows } = useFresh<VatMarkRow[]>(`${from}|${to}`)
  const { busy, error, run } = useAction()
  const q = new URLSearchParams({ from, to })
  const load = () => run(async () => { setPicked(new Set()); await fetchRows(() => get<VatMarkRow[]>(`/vat/input-lines?${q}`)) })
  const mark = async (kind: MarkKind | null) => {
    const a = await askForm({ title: kind ? `Đánh dấu ${picked.size} dòng: ${MARK_KIND[kind]}` : `Gỡ dấu ${picked.size} dòng (khấu trừ toàn bộ)`, fields: [{ key: 'note', label: 'Ghi chú (căn cứ, mục đích sử dụng)', optional: true }], ok: kind ? 'Đánh dấu' : 'Gỡ dấu' })
    if (!a) return
    await run(async () => { await post('/vat/input-lines/mark', { lineIds: [...picked], kind, note: a.note || null }); onChanged(); await fetchRows(() => get<VatMarkRow[]>(`/vat/input-lines?${q}`)); setPicked(new Set()) }, { exclusive: true })
  }
  const all = rows ?? []
  const toggle = (id: string) => setPicked(p => { const n = new Set(p); if (n.has(id)) n.delete(id); else n.add(id); return n })
  return <section className="panel" aria-label="Đánh dấu thuế đầu vào">
    <h3>Đánh dấu thuế GTGT đầu vào dùng chung</h3>
    <p className="muted">Khi trong kỳ vừa có doanh thu chịu thuế (gồm 0%) vừa có doanh thu không chịu thuế, đánh dấu các dòng thuế đầu vào dùng chung cho cả hai hoạt động. Phần không được khấu trừ = thuế dùng chung × (1 − tỷ lệ) cộng thuế chỉ dùng cho hoạt động không chịu thuế, kết chuyển vào tài khoản của vai trò VAT_NON_DEDUCTIBLE_EXPENSE trên chứng từ khấu trừ cuối kỳ. Dòng không đánh dấu được khấu trừ toàn bộ.</p>
    <ErrorBox error={error} />
    <div className="toolbar">
      <label>Từ ngày<input type="date" value={from} onChange={e => setFrom(e.target.value)} /></label>
      <label>Đến ngày<input type="date" value={to} onChange={e => setTo(e.target.value)} /></label>
      <button disabled={busy} onClick={load}>Xem dòng thuế đầu vào</button>
      <button disabled={busy || picked.size === 0} onClick={() => mark('SharedInputVat')}>Đánh dấu dùng chung</button>
      <button disabled={busy || picked.size === 0} onClick={() => mark('ExemptInputVat')}>Đánh dấu chỉ cho không chịu thuế</button>
      <button disabled={busy || picked.size === 0} onClick={() => mark(null)}>Gỡ dấu</button>
      <ExportButton fileName={`Dau_thue_dau_vao_${from}_${to}`} sheet="Thuế đầu vào" title="Dòng thuế GTGT đầu vào và dấu phân bổ" subtitle={`Từ ngày ${formatDate(from)} đến ngày ${formatDate(to)}`} disabled={!ready}
        columns={[{ header: 'Chứng từ' }, { header: 'Ngày' }, { header: 'TK' }, { header: 'Đối tượng', width: 30 }, { header: 'Diễn giải', width: 40 }, { header: 'Thuế', numeric: true }, { header: 'Dấu', width: 30 }]}
        rows={all.map(r => [r.voucherNumber, r.postingDate, r.accountCode, r.partner ?? '', r.description ?? '', r.amount, r.kind ? MARK_KIND[r.kind] : 'Khấu trừ toàn bộ'])} />
    </div>
    {rows && (all.length === 0 ? <p className="muted">Chưa có dòng thuế đầu vào đã ghi sổ trong khoảng này.</p> : <div className="scroll"><table className="grid">
      <thead><tr><th><input type="checkbox" aria-label="Chọn tất cả" checked={picked.size === all.length} onChange={e => setPicked(e.target.checked ? new Set(all.map(r => r.journalLineId)) : new Set())} /></th><th>Chứng từ</th><th>Ngày</th><th>TK</th><th>Đối tượng</th><th>Diễn giải</th><th className="num">Thuế</th><th>Dấu</th></tr></thead>
      <tbody>{all.map(r => <tr key={r.journalLineId}><td><input type="checkbox" aria-label={`Chọn ${r.voucherNumber}`} checked={picked.has(r.journalLineId)} onChange={() => toggle(r.journalLineId)} /></td>
        <td>{r.voucherNumber}</td><td>{formatDate(r.postingDate)}</td><td>{r.accountCode}</td><td>{r.partner}</td><td style={{ whiteSpace: 'normal' }}>{r.description}</td><td className="num">{formatMoney(r.amount)}</td>
        <td style={{ whiteSpace: 'normal' }}>{r.kind ? MARK_KIND[r.kind] : <span className="muted">khấu trừ toàn bộ</span>}{r.note && <div className="muted">{r.note}</div>}</td></tr>)}</tbody>
    </table></div>)}
  </section>
}
