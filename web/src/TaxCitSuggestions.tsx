import { useCallback, useEffect, useState } from 'react'
import { get, post } from './api'
import { askForm, askText } from './ask'
import { ErrorBox, ExportButton } from './common'
import { useAction } from './hooks'
import { useFresh } from './fresh'
import { formatDate, formatMoney, parseMoney } from './money'
import { hasPermission } from './perms'
import { mayTax } from './taxlib'
import { SUGGESTION_SOURCE, type CashThreshold, type CitSuggestions, type NoInvoiceRow } from './taxbudget'

/**
 * Gợi ý khoản điều chỉnh tăng lợi nhuận trước thuế (chỉ tiêu B4): hóa đơn mua trả tiền mặt từ ngưỡng, tiền phạt, chi không có hóa đơn.
 * Chỉ là gợi ý: kế toán chọn từng dòng đưa vào bảng khoản điều chỉnh; phần mềm không tự ghi.
 */
export function CitSuggestionsPanel({ year, onAdded }: { year: number; onAdded: () => void }) {
  const { value, ready, load } = useFresh<CitSuggestions>(String(year))
  const [thresholds, setThresholds] = useState<CashThreshold[]>([])
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  const may = mayTax('tax.prepare', hasPermission)
  const reload = useCallback(() => run(async () => { setThresholds(await get<CashThreshold[]>('/tax/cit-suggestions/thresholds')); await load(() => get<CitSuggestions>(`/tax/cit-suggestions?year=${year}`)) }), [run, load, year])
  useEffect(() => { reload() }, [reload])
  const send = (fn: () => Promise<unknown>, msg: string) => run(async () => { await fn(); setInfo(msg); await reload() }, { exclusive: true })
  const addThreshold = async () => {
    const a = await askForm({ title: 'Ngưỡng thanh toán không dùng tiền mặt', note: 'Hóa đơn mua có tổng thanh toán từ ngưỡng trở lên mà trả bằng tiền mặt thì chi phí không được trừ. Khai mỗi mức theo ngày bắt đầu áp dụng và căn cứ pháp lý; phần mềm không có ngưỡng sẵn.', ok: 'Lưu ngưỡng',
      fields: [{ key: 'from', label: 'Áp dụng từ ngày', type: 'date' }, { key: 'amount', label: 'Số tiền ngưỡng', type: 'money', check: v => (parseMoney(v) === null ? 'Số tiền không hợp lệ.' : null) }, { key: 'basis', label: 'Căn cứ pháp lý' }] })
    if (a) void send(() => post('/tax/cit-suggestions/thresholds', { effectiveFrom: a.from, amount: parseMoney(a.amount), legalBasis: a.basis }), 'Đã khai ngưỡng.')
  }
  const items = value?.items ?? []
  return <section className="panel" aria-label="Gợi ý điều chỉnh B4">
    <h3>Gợi ý khoản điều chỉnh tăng lợi nhuận (chỉ tiêu {value?.indicator ?? 'B4'})</h3>
    <p className="muted">Phần mềm quét hóa đơn mua trả tiền mặt từ ngưỡng, bút toán trên tài khoản tiền phạt, chậm nộp (vai trò TAX_PENALTY_EXPENSE) và khoản chi đã đánh dấu không có hóa đơn. Mỗi dòng chỉ là gợi ý; bấm Đưa vào để thêm thành khoản điều chỉnh, xem lại căn cứ trước khi đưa.</p>
    <ErrorBox error={error} />{info && !error && <div className="msg ok">{info}</div>}
    {value?.notes.map((n, i) => <div key={i} className="msg">{n}</div>)}
    <div className="toolbar">
      <span>Ngưỡng tiền mặt: {thresholds.length === 0 ? <span className="muted">chưa khai</span> : thresholds.map(t => <span key={t.id} className="year-chip" title={t.legalBasis}>{formatMoney(t.amount)} từ {formatDate(t.effectiveFrom)}
        {may && <button className="link" aria-label={`Hủy ngưỡng từ ${formatDate(t.effectiveFrom)}`} disabled={busy} onClick={async () => { const why = await askText('Lý do hủy ngưỡng'); if (why) void send(() => post(`/tax/cit-suggestions/thresholds/${t.id}/void`, { reason: why }), 'Đã hủy ngưỡng.') }}>×</button>}</span>)}</span>
      {may && <button disabled={busy} onClick={addThreshold}>Khai ngưỡng…</button>}
      <ExportButton fileName={`Goi_y_B4_${year}`} sheet="Gợi ý B4" title={`Gợi ý khoản điều chỉnh tăng lợi nhuận năm ${year}`} disabled={!ready}
        columns={[{ header: 'Loại', width: 24 }, { header: 'Chứng từ' }, { header: 'Ngày' }, { header: 'Nội dung', width: 40 }, { header: 'Số tiền', numeric: true }, { header: 'Căn cứ', width: 40 }, { header: 'Đã đưa vào' }]}
        rows={items.map(s => [SUGGESTION_SOURCE[s.source] ?? s.source, s.voucherNumber, s.date, s.description, s.amount, s.basis, s.alreadyAdded ? 'Có' : ''])} />
    </div>
    {value && (items.length === 0 ? <p className="muted">Không có gợi ý nào cho năm {year}.</p> : <div className="scroll"><table className="grid"><thead><tr><th>Loại</th><th>Chứng từ</th><th>Ngày</th><th>Nội dung</th><th className="num">Số tiền</th><th>Căn cứ</th><th /></tr></thead>
      <tbody>{items.map((s, i) => <tr key={i}><td>{SUGGESTION_SOURCE[s.source] ?? s.source}</td><td>{s.voucherNumber}</td><td>{formatDate(s.date)}</td><td style={{ whiteSpace: 'normal' }}>{s.description}</td><td className="num">{formatMoney(s.amount)}</td><td style={{ whiteSpace: 'normal' }}>{s.basis}</td>
        <td>{s.alreadyAdded ? <span className="muted">đã đưa vào</span> : may && <button disabled={busy} onClick={() => send(() => post('/tax/cit/adjustments', { year, indicator: value.indicator, amount: s.amount, description: s.description, legalBasis: s.basis, evidence: s.evidence, voucherId: s.voucherId }), `Đã đưa ${s.voucherNumber} vào khoản điều chỉnh.`).then(onAdded)}>Đưa vào</button>}</td></tr>)}</tbody></table></div>)}
    <NoInvoiceMarks year={year} may={may || hasPermission('voucher.create')} onChanged={reload} />
  </section>
}

/** Đánh dấu khoản chi không có hóa đơn hợp lệ trên dòng sổ cái đã ghi. Dòng sổ cái không đổi; dấu gỡ được, có dấu vết. */
function NoInvoiceMarks({ year, may, onChanged }: { year: number; may: boolean; onChanged: () => void }) {
  const [open, setOpen] = useState(false)
  const [markedOnly, setMarkedOnly] = useState(false)
  const { value, load } = useFresh<NoInvoiceRow[]>(`${year}|${markedOnly}`)
  const { busy, error, run } = useAction()
  const q = new URLSearchParams({ from: `${year}-01-01`, to: `${year}-12-31`, markedOnly: String(markedOnly) })
  const show = () => void run(() => load(() => get<NoInvoiceRow[]>(`/tax/cit-suggestions/no-invoice?${q}`)))
  const mark = async (r: NoInvoiceRow, marked: boolean) => {
    const note = marked ? await askText('Ghi chú (vì sao không có hóa đơn hợp lệ)', '', { optional: true }) : ''
    if (note === null) return
    void run(async () => { await post('/tax/cit-suggestions/no-invoice', { journalLineId: r.journalLineId, marked, note: note || null }); onChanged(); await load(() => get<NoInvoiceRow[]>(`/tax/cit-suggestions/no-invoice?${q}`)) }, { exclusive: true })
  }
  if (!open) return <button onClick={() => { setOpen(true); show() }}>Đánh dấu khoản chi không có hóa đơn…</button>
  return <div className="panel" aria-label="Khoản chi không có hóa đơn">
    <div className="toolbar"><strong>Dòng chi phí năm {year}</strong><label><input type="checkbox" checked={markedOnly} onChange={e => setMarkedOnly(e.target.checked)} /> Chỉ dòng đã đánh dấu</label><button disabled={busy} onClick={show}>Xem</button><button onClick={() => setOpen(false)}>Đóng</button></div>
    <ErrorBox error={error} />
    {value && <div className="scroll"><table className="grid"><thead><tr><th>Chứng từ</th><th>Ngày</th><th>Tài khoản</th><th>Đối tượng</th><th>Diễn giải</th><th className="num">Số tiền</th><th /></tr></thead>
      <tbody>{value.map(r => <tr key={r.journalLineId}><td>{r.voucherNumber}</td><td>{formatDate(r.postingDate)}</td><td>{r.accountCode}</td><td>{r.partner}</td><td style={{ whiteSpace: 'normal' }}>{r.description}{r.note && <div className="muted">{r.note}</div>}</td><td className="num">{formatMoney(r.amount)}</td>
        <td>{may && <button disabled={busy} onClick={() => mark(r, !r.markId)}>{r.markId ? 'Gỡ dấu' : 'Đánh dấu không có hóa đơn'}</button>}</td></tr>)}
        {value.length === 0 && <tr><td colSpan={7} className="muted">Không có dòng nào.</td></tr>}</tbody></table></div>}
  </div>
}
