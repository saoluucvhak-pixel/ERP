import { useCallback, useEffect, useState } from 'react'
import { get, post } from './api'
import { askForm, askText } from './ask'
import { ErrorBox, ExportButton } from './common'
import { useAction } from './hooks'
import { useFresh } from './fresh'
import { formatDate, formatMoney, parseMoney } from './money'
import { hasPermission } from './perms'
import { mayTax } from './taxlib'
import { MoneyInput } from './MoneyInput'
import { SUGGESTION_SOURCE, type CashThreshold, type CitSuggestions, type InterestCapRule, type InterestCapSheet, type NoInvoiceRow, type RelatedPartyYear } from './taxbudget'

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
    {value && (items.length === 0 ? <p className="muted">Không có gợi ý nào cho năm {year}.</p> : <div className="scroll"><table className="grid"><thead><tr><th>Loại</th><th>Chỉ tiêu</th><th>Chứng từ</th><th>Ngày</th><th>Nội dung</th><th className="num">Số tiền</th><th>Căn cứ</th><th /></tr></thead>
      <tbody>{items.map((s, i) => <tr key={i}><td>{SUGGESTION_SOURCE[s.source] ?? s.source}</td><td>{s.indicator ?? value.indicator}</td><td>{s.voucherNumber}</td><td>{formatDate(s.date)}</td><td style={{ whiteSpace: 'normal' }}>{s.description}</td><td className="num">{formatMoney(s.amount)}</td><td style={{ whiteSpace: 'normal' }}>{s.basis}</td>
        <td>{s.alreadyAdded ? <span className="muted">đã đưa vào</span> : may && <button disabled={busy} onClick={() => send(() => post('/tax/cit/adjustments', { year, indicator: s.indicator ?? value.indicator, amount: s.amount, description: s.description, legalBasis: s.basis, evidence: s.evidence, voucherId: s.voucherId }), `Đã đưa ${s.voucherNumber} vào khoản điều chỉnh.`).then(onAdded)}>Đưa vào</button>}</td></tr>)}</tbody></table></div>)}
    <InterestCapPanel year={year} may={may} onChanged={reload} />
    <NoInvoiceMarks year={year} may={may || hasPermission('voucher.create')} onChanged={reload} />
  </section>
}

/**
 * Trần chi phí lãi vay được trừ của doanh nghiệp có giao dịch liên kết: người dùng khai từng năm có giao dịch liên kết hay không; có thì trần áp cho toàn bộ chi phí lãi vay thuần (kể cả vay ngân hàng).
 * Tỷ lệ trần trên EBITDA và số năm chuyển phần vượt trần khai theo thời kỳ, kèm căn cứ pháp lý. EBITDA = lợi nhuận thuần từ hoạt động kinh doanh (mã 30) + lãi vay thuần + khấu hao.
 * Bảng tính EBITDA chỉ để đối chiếu; khoản vượt trần (B4), khoản chuyển tiếp (B11) hiện ở bảng gợi ý phía trên để kế toán tự đưa vào.
 */
function InterestCapPanel({ year, may, onChanged }: { year: number; may: boolean; onChanged: () => void }) {
  const [open, setOpen] = useState(false)
  const [rules, setRules] = useState<InterestCapRule[]>([])
  const [declared, setDeclared] = useState<RelatedPartyYear[]>([])
  const [profit, setProfit] = useState('')          // số đã bấm Tính
  const [typing, setTyping] = useState('')
  const { value, load } = useFresh<InterestCapSheet>(`${year}|${profit}`)
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  const show = useCallback(() => run(async () => {
    setRules(await get<InterestCapRule[]>('/tax/cit-suggestions/interest-cap/rules'))
    setDeclared(await get<RelatedPartyYear[]>('/tax/cit-suggestions/interest-cap/related-party'))
    const typed = profit.trim() ? parseMoney(profit) : null
    if (profit.trim() && typed === null) throw new Error('Lợi nhuận thuần từ hoạt động kinh doanh không hợp lệ.')
    await load(() => get<InterestCapSheet>(`/tax/cit-suggestions/interest-cap?year=${year}${typed !== null ? `&profit=${typed}` : ''}`))
  }), [run, load, year, profit])
  useEffect(() => { if (open) show() }, [open, show])
  const send = (fn: () => Promise<unknown>, msg: string) => run(async () => { await fn(); setInfo(msg); onChanged(); await show() }, { exclusive: true })
  const addRule = async () => {
    const a = await askForm({ title: 'Trần chi phí lãi vay', note: 'Tỷ lệ tổng chi phí lãi vay thuần được trừ trên EBITDA và số năm được chuyển phần vượt trần sang năm sau, theo quy định về giao dịch liên kết của thời kỳ áp dụng. Phần mềm không có tỷ lệ sẵn: khai đúng theo văn bản và ghi căn cứ.', ok: 'Lưu trần',
      fields: [{ key: 'from', label: 'Áp dụng từ ngày', type: 'date' }, { key: 'cap', label: 'Tỷ lệ trần trên EBITDA (%)', type: 'quantity', check: v => (parseMoney(v) === null ? 'Tỷ lệ không hợp lệ.' : null) },
        { key: 'years', label: 'Số năm được chuyển phần vượt trần', check: v => (/^\d+$/.test(v.trim()) ? null : 'Nhập số nguyên từ 0.') }, { key: 'basis', label: 'Căn cứ pháp lý' }] })
    if (a) void send(() => post('/tax/cit-suggestions/interest-cap/rules', { effectiveFrom: a.from, capPercent: parseMoney(a.cap), carryForwardYears: Number(a.years.trim()), legalBasis: a.basis }), 'Đã khai trần lãi vay.')
  }
  const declare = async (has: boolean) => {
    const a = await askForm({ title: has ? `Năm ${year} có giao dịch liên kết` : `Năm ${year} không có giao dịch liên kết`,
      note: has ? 'Có giao dịch liên kết (mua bán, vay mượn, cung cấp dịch vụ với bên liên kết, kể cả trong nhóm công ty) thì trần áp cho toàn bộ chi phí lãi vay thuần của năm, kể cả vay ngân hàng. Khai sai thì hủy rồi khai lại.'
        : 'Không áp trần chi phí lãi vay cho năm này. Khai sai thì hủy rồi khai lại.', ok: 'Lưu lời khai',
      fields: [{ key: 'basis', label: has ? 'Căn cứ (các bên liên kết, loại giao dịch)' : 'Căn cứ (vì sao không có giao dịch liên kết)' }] })
    if (a) void send(() => post('/tax/cit-suggestions/interest-cap/related-party', { year, hasRelatedParty: has, basis: a.basis }), 'Đã khai giao dịch liên kết.')
  }
  if (!open) return <button onClick={() => setOpen(true)}>Trần chi phí lãi vay (doanh nghiệp có giao dịch liên kết)…</button>
  const v = value
  const mine = declared.find(d => d.year === year)
  return <div className="panel" aria-label="Trần chi phí lãi vay">
    <div className="toolbar"><strong>Trần chi phí lãi vay năm {year}</strong>
      <label>Lợi nhuận thuần từ hoạt động kinh doanh (khi báo cáo kết quả kinh doanh chưa tính được) <MoneyInput signed aria-label="Lợi nhuận thuần từ hoạt động kinh doanh nhập tay" value={typing} onChange={e => setTyping(e.target.value)} /></label>
      <button disabled={busy} onClick={() => { if (typing === profit) show(); else setProfit(typing) }}>Tính</button>{may && <button disabled={busy} onClick={addRule}>Khai trần…</button>}<button onClick={() => setOpen(false)}>Đóng</button></div>
    <ErrorBox error={error} />{info && !error && <div className="msg ok">{info}</div>}
    <div>Giao dịch liên kết năm {year}: {!mine ? <span className="muted">chưa khai</span> : <span className="year-chip" title={mine.basis}>{mine.hasRelatedParty ? 'có, áp trần cho toàn bộ lãi vay' : 'không, không áp trần'}
      {may && <button className="link" aria-label={`Hủy lời khai giao dịch liên kết năm ${year}`} disabled={busy} onClick={async () => { const why = await askText('Lý do hủy lời khai giao dịch liên kết'); if (why) void send(() => post(`/tax/cit-suggestions/interest-cap/related-party/${mine.id}/void`, { reason: why }), 'Đã hủy lời khai.') }}>×</button>}</span>}
      {may && !mine && <><button disabled={busy} onClick={() => declare(true)}>Khai có giao dịch liên kết…</button><button disabled={busy} onClick={() => declare(false)}>Khai không có…</button></>}</div>
    <div>Trần đã khai: {rules.length === 0 ? <span className="muted">chưa khai</span> : rules.map(r => <span key={r.id} className="year-chip" title={r.legalBasis}>{formatMoney(r.capPercent)}%, chuyển {r.carryForwardYears} năm, từ {formatDate(r.effectiveFrom)}
      {may && <button className="link" aria-label={`Hủy trần từ ${formatDate(r.effectiveFrom)}`} disabled={busy} onClick={async () => { const why = await askText('Lý do hủy trần lãi vay'); if (why) void send(() => post(`/tax/cit-suggestions/interest-cap/rules/${r.id}/void`, { reason: why }), 'Đã hủy trần.') }}>×</button>}</span>)}</div>
    {v && <>
      {v.notes.map((n, i) => <div key={i} className="msg">{n}</div>)}
      <table className="grid"><tbody>
        <tr><td>Lợi nhuận thuần từ hoạt động kinh doanh (mã 30, không gồm thu nhập khác, chi phí khác)</td><td className="num">{v.operatingProfit === null ? <span className="muted">chưa có</span> : formatMoney(v.operatingProfit)}</td><td className="muted" style={{ whiteSpace: 'normal' }}>{v.profitNote}</td></tr>
        <tr><td>Chi phí lãi vay (không gồm phần vốn hóa)</td><td className="num">{formatMoney(v.interestExpense)}</td><td /></tr>
        <tr><td>Trừ lãi tiền gửi, lãi cho vay</td><td className="num">{formatMoney(v.interestIncome)}</td><td /></tr>
        <tr><td>Chi phí lãi vay thuần</td><td className="num">{formatMoney(v.netInterest)}</td><td /></tr>
        <tr><td>Cộng khấu hao</td><td className="num">{formatMoney(v.depreciation)}</td><td /></tr>
        <tr><td><b>EBITDA</b></td><td className="num"><b>{v.ebitda === null ? '' : formatMoney(v.ebitda)}</b></td><td /></tr>
        <tr><td>Trần được trừ{v.capPercent ? ` (${formatMoney(v.capPercent)}%)` : ''}</td><td className="num">{v.cap === null ? '' : formatMoney(v.cap)}</td><td className="muted">{v.legalBasis}</td></tr>
        <tr><td>Vượt trần (chỉ tiêu B4)</td><td className="num">{v.excess === null ? '' : formatMoney(v.excess)}</td><td /></tr>
        <tr><td>Còn dưới trần (để chuyển phần vượt trần năm trước, chỉ tiêu B11)</td><td className="num">{v.room === null ? '' : formatMoney(v.room)}</td><td /></tr>
      </tbody></table>
      {v.carried.length > 0 && <div className="scroll"><table className="grid"><thead><tr><th>Năm vượt trần</th><th className="num">Số vượt trần</th><th className="num">Đã chuyển</th><th className="num">Còn lại</th><th>Được chuyển đến hết năm</th><th className="num">Gợi ý chuyển năm {year}</th></tr></thead>
        <tbody>{v.carried.map(c => <tr key={c.fromYear}><td>{c.fromYear}</td><td className="num">{formatMoney(c.excess)}</td><td className="num">{formatMoney(c.used)}</td><td className="num">{formatMoney(c.remaining)}</td><td>{c.lastYear}</td><td className="num">{formatMoney(c.suggestedUse)}</td></tr>)}</tbody></table></div>}
    </>}
  </div>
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
