import { useState } from 'react'
import { get } from './api'
import { ErrorBox, ExportButton } from './common'
import { fxExport, fxRowVi, type FxExplanation } from './fxreport'
import { useAction } from './hooks'
import { addMoney, formatDate, formatMoney, today } from './money'
import { navStore } from './nav'
import { useFresh } from './fresh'

const open = (id: string | null, number: string | null) => (id ? <button className="link" onClick={() => navStore.go?.('vouchers', undefined, { open: { type: 'voucher', id } })}>{number ?? 'Mở'}</button> : number)

/** Bảng giải trình chênh lệch tỷ giá: đọc từ chứng từ đã ghi sổ, không ghi gì. Đã thực hiện, đánh giá lại, chiết khấu và làm tròn để riêng. */
export function FxExplainPanel() {
  const [from, setFrom] = useState(`${today().slice(0, 4)}-01-01`)
  const [to, setTo] = useState(today())
  const { value: x, ready, load } = useFresh<FxExplanation>(`${from}|${to}`)
  const { busy, error, run } = useAction()
  const out = x && fxExport(x)
  return <section className="panel">
    <h3>Bảng giải trình chênh lệch tỷ giá</h3>
    <div className="toolbar">
      <label>Từ ngày <input type="date" value={from} onChange={e => setFrom(e.target.value)} /></label>
      <label>Đến ngày <input type="date" value={to} onChange={e => setTo(e.target.value)} /></label>
      <button className="primary" disabled={busy || !from || !to} onClick={() => run(() => load(() => get<FxExplanation>(`/fx/explanation?from=${from}&to=${to}`)))}>Lập bảng</button>
      {x && out && <ExportButton disabled={!ready} fileName={`Giai_trinh_ty_gia_${from}_${to}`} sheet="Giải trình tỷ giá" title="Bảng giải trình chênh lệch tỷ giá" subtitle={out.subtitle} warnings={out.warnings}
        columns={out.columns} rows={out.rows} totals={out.totals} sections={out.sections} />}
    </div>
    <ErrorBox error={error} />
    {x && out && <>
      {out.warnings.map(w => <div key={w} className="msg error">{w}</div>)}
      <div className="scroll"><table className="grid"><caption>Tổng hợp theo {x.functionalCurrency}. Chênh lệch ròng {formatMoney(x.net)}.</caption>
        <thead><tr><th>Loại tiền</th><th className="num">Lãi đã thực hiện</th><th className="num">Lỗ đã thực hiện</th><th className="num">Lãi đánh giá lại</th><th className="num">Lỗ đánh giá lại</th><th className="num">Ròng</th></tr></thead>
        <tbody>{x.totals.map(t => <tr key={t.currency}><td>{t.currency}</td><td className="num">{formatMoney(t.realizedGain)}</td><td className="num">{formatMoney(t.realizedLoss)}</td><td className="num">{formatMoney(t.unrealizedGain)}</td><td className="num">{formatMoney(t.unrealizedLoss)}</td>
          <td className="num">{formatMoney(addMoney([t.realizedGain, t.unrealizedGain, neg(t.realizedLoss), neg(t.unrealizedLoss)]))}</td></tr>)}
          <tr style={{ fontWeight: 600 }}><td>Cộng</td><td className="num">{formatMoney(x.realizedGain)}</td><td className="num">{formatMoney(x.realizedLoss)}</td><td className="num">{formatMoney(x.unrealizedGain)}</td><td className="num">{formatMoney(x.unrealizedLoss)}</td><td className="num">{formatMoney(x.net)}</td></tr></tbody></table></div>
      <div className="scroll"><table className="grid"><caption>Chi tiết từng khoản ({x.rows.length} dòng)</caption>
        <thead><tr><th>Loại</th><th>Ngày</th><th>TK</th><th>Đối tượng</th><th>Chứng từ gốc</th><th className="num">Nguyên tệ</th><th className="num">Giá trị trước</th><th className="num">Tỷ giá áp dụng</th><th className="num">Giá trị sau</th><th className="num">Chiết khấu</th><th className="num">Chênh lệch</th><th>Bút toán</th><th>Ghi chú</th></tr></thead>
        <tbody>{x.rows.map((r, i) => <tr key={i}><td>{fxRowVi(r)}</td><td>{formatDate(r.date)}</td><td>{r.accountCode}</td><td>{r.partnerCode}</td><td>{r.originNumber}</td><td className="num">{formatMoney(r.foreign)} {r.currency}</td><td className="num">{formatMoney(r.before)}</td>
          <td className="num">{r.rate === null ? '' : formatMoney(r.rate)}</td><td className="num">{formatMoney(r.after)}</td><td className="num">{r.discount === '0' ? '' : formatMoney(r.discount)}</td><td className="num">{formatMoney(r.difference)}</td><td>{open(r.voucherId, r.voucherNumber)}</td><td>{r.note}</td></tr>)}
          {x.rows.length === 0 && <tr><td colSpan={13} className="muted">Không có thu, chi, bù trừ hay đánh giá lại ngoại tệ trong khoảng ngày này.</td></tr>}</tbody></table></div>
      <div className="scroll"><table className="grid"><caption>Đối chiếu với sổ cái (Có trừ Nợ)</caption>
        <thead><tr><th>Nhóm</th><th>Tài khoản</th><th className="num">Theo bảng này</th><th className="num">Theo sổ cái</th><th className="num">Lệch</th><th className="num">Phát sinh khác</th><th className="num">Đã kết chuyển</th></tr></thead>
        <tbody>{x.checks.map(c => <tr key={c.name}><td>{c.name}</td><td>{c.accounts.join(', ')}</td><td className="num">{formatMoney(c.explained)}</td><td className="num">{formatMoney(c.ledger)}</td><td className="num" style={c.difference === '0' ? undefined : { color: 'var(--danger)', fontWeight: 600 }}>{formatMoney(c.difference)}</td>
          <td className="num">{formatMoney(c.other)}{c.otherEntries.map(e => <div key={e.voucherId}>{open(e.voucherId, e.voucherNumber)} {formatMoney(e.amount)}</div>)}</td><td className="num">{formatMoney(c.closed)}</td></tr>)}</tbody></table></div>
      {x.excluded.length > 0 && <div className="scroll"><table className="grid"><caption>Khoản không đánh giá lại</caption><thead><tr><th>Ngày</th><th>TK</th><th>Đối tượng</th><th>Chứng từ gốc</th><th className="num">Nguyên tệ</th><th className="num">Giá trị ghi sổ</th><th>Lý do</th><th>Người chọn</th></tr></thead>
        <tbody>{x.excluded.map((e, i) => <tr key={i}><td>{formatDate(e.date)}</td><td>{e.accountCode}</td><td>{e.partnerCode}</td><td>{e.originNumber}</td><td className="num">{formatMoney(e.foreign)} {e.currency}</td><td className="num">{formatMoney(e.book)}</td><td>{e.reason}</td><td>{e.by}</td></tr>)}</tbody></table></div>}
      {x.missing.length > 0 && <div className="scroll"><table className="grid"><caption>Khoản chưa đánh giá lại tại ngày {formatDate(x.to)}</caption><thead><tr><th>TK</th><th>Đối tượng</th><th>Chứng từ gốc</th><th className="num">Nguyên tệ</th><th className="num">Giá trị ghi sổ</th></tr></thead>
        <tbody>{x.missing.map((e, i) => <tr key={i}><td>{e.accountCode}</td><td>{e.partnerCode}</td><td>{e.originNumber}</td><td className="num">{formatMoney(e.foreign)} {e.currency}</td><td className="num">{formatMoney(e.book)}</td></tr>)}</tbody></table></div>}
      {x.roundings.length > 0 && <details><summary>Làm tròn ({x.roundings.length} dòng)</summary><div className="scroll"><table className="grid"><thead><tr><th>Bút toán</th><th>Khoản</th><th className="num">Nguyên tệ</th><th className="num">Tỷ giá</th><th className="num">Số ghi sổ</th><th className="num">Làm tròn</th></tr></thead>
        <tbody>{x.roundings.map((e, i) => <tr key={i}><td>{e.voucherNumber}</td><td>{e.item}</td><td className="num">{formatMoney(e.foreign)} {e.currency}</td><td className="num">{formatMoney(e.rate)}</td><td className="num">{formatMoney(e.amount)}</td><td className="num">{formatMoney(e.rounding)}</td></tr>)}</tbody></table></div></details>}
      {x.sources.length > 0 && <div className="scroll"><table className="grid"><caption>Nguồn tỷ giá của các lần đánh giá lại</caption><thead><tr><th>Ngày</th><th>Nguồn</th><th>Tỷ giá</th><th>Bút toán</th></tr></thead>
        <tbody>{x.sources.map((e, i) => <tr key={i}><td>{formatDate(e.date)}</td><td>{e.source}</td><td>{e.rates.map(q => `${q.currency}: ${formatMoney(q.debitBalanceRate)} / ${formatMoney(q.creditBalanceRate)}`).join('; ')}</td><td>{open(e.voucherId, e.voucherNumber)}</td></tr>)}</tbody></table></div>}
    </>}
  </section>
}
const neg = (v: string) => (v.startsWith('-') ? v.slice(1) : v === '0' ? v : `-${v}`)
