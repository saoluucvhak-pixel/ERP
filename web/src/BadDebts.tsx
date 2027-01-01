import { useCallback, useEffect, useState } from 'react'
import { get, post } from './api'
import { AccountSelect, DoneMsg, ErrorBox, ExportButton, Modal, ModalClose } from './common'
import { type Info, voucherLink } from './done'
import { useAction, useCatalog } from './hooks'
import { addMoney, formatDate, formatMoney, mulMoney, parseMoney, parseRate, today } from './money'
import { MoneyInput } from './MoneyInput'
import { QtyInput } from './QtyInput'
import { SmartFilter } from './SmartFilter'
import { useFilterState } from './filterstate'
import { matchesQuery } from './filter'
import { useOpenGuard } from './unsaved'
import { useFresh } from './fresh'

interface Recovery { id: string; date: string; voucherNumber: string; pending: boolean; amount: string; foreignAmount: string | null; note: string | null }
interface Row { writeOffId: string; number: string; partnerId: string; partnerCode: string; partnerName: string; writtenOffOn: string; voucherNumber: string; reason: string; basis: string; documents: string; currency: string | null; foreignAmount: string | null; amount: string; provision: string; expense: string; trackingYears: number | null; trackUntil: string | null; recovered: string; recoveredForeign: string | null; remaining: string; trackingEnded: boolean; recoveries: Recovery[] }

const key = (r: Row) => `${r.writeOffId}|${r.currency ?? ''}`
const money = (v: string | null, currency: string | null) => (v == null ? '' : `${formatMoney(v)}${currency ? ` ${currency}` : ''}`)

/** Sổ theo dõi nợ khó đòi đã xử lý: chỉ gồm phiếu xóa nợ có chứng từ đã ghi sổ, số đã thu lại và thời hạn còn theo dõi. */
export function BadDebts() {
  const { accounts } = useCatalog()
  const [asOf, setAsOf] = useState(today())
  // Số liệu, tên tệp, tiêu đề xuất gắn với đúng một lần tải theo ngày: đổi ngày thì bỏ số cũ, phản hồi (kể cả lỗi) của ngày cũ về muộn bị bỏ.
  const { value: seen, ready, load: fetchRows } = useFresh<{ asOf: string; rows: Row[] }>(asOf)
  const rows = seen?.rows ?? []
  const [f, pf, cf] = useFilterState('bad-debts')
  const [form, setForm] = useState<{ row: Row; date: string; amount: string; rate: string; cash: string; functional: boolean; income: string; note: string } | null>(null)
  const [info, setInfo] = useState<Info>(null)
  const { busy, error, run } = useAction()
  const dirty = useOpenGuard(form && { ...form, row: undefined }, form ? key(form.row) : null)
  const load = useCallback(() => run(() => fetchRows(async () => ({ asOf, rows: await get<Row[]>(`/sales-approvals/bad-debts?asOf=${asOf}`) }))), [run, fetchRows, asOf])
  useEffect(() => { load() }, [load])
  const shown = rows.filter(r => (!f.chip || (f.chip === 'ended') === r.trackingEnded) && matchesQuery(`${r.number} ${r.partnerCode} ${r.partnerName} ${r.voucherNumber} ${r.documents} ${r.reason} ${r.basis}`, r.amount, f.q))
  const until = (r: Row) => (r.trackUntil ? `${formatDate(r.trackUntil)}${r.trackingEnded ? ' (đã hết)' : ''}` : 'Không thời hạn')
  const save = () => run(async () => {
    if (!form) return
    const amount = parseMoney(form.amount), currency = form.row.currency, rate = currency ? parseRate(form.rate) : null
    if (!amount || amount === '0') throw new Error('Nhập số tiền thu lại.')
    if (currency && (!rate || rate === '0')) throw new Error(`Nhập tỷ giá ${currency} tại ngày thu.`)
    if (!form.cash) throw new Error('Chọn tài khoản tiền.')
    const v = await post<{ id: string; number: string }>(`/sales-approvals/write-offs/${form.row.writeOffId}/recoveries`, { date: form.date, cashAccountId: form.cash, amount: currency ? '0' : amount, currency, foreignAmount: currency ? amount : null, exchangeRate: rate, receivedInFunctional: form.functional, incomeAccountId: form.income || null, note: form.note || null })
    setForm(null); setInfo({ text: `Đã lập chứng từ thu lại nợ ${v.number} (nháp). Duyệt và ghi sổ ở màn Chứng từ; số đã thu chỉ tăng khi chứng từ ghi sổ.`, links: [voucherLink(v.id, v.number)] }); await load()
  })
  return (
    <>
      <div className="toolbar"><label>Tính đến ngày<input type="date" value={asOf} onChange={e => setAsOf(e.target.value)} /></label>
        <ExportButton fileName={`No_kho_doi_da_xu_ly_${seen?.asOf ?? asOf}`} sheet="Nợ đã xử lý" title="Sổ theo dõi nợ khó đòi đã xử lý" subtitle={`Tính đến ngày ${formatDate(seen?.asOf ?? asOf)}`} disabled={!ready || shown.length === 0}
          columns={[{ header: 'Số phiếu', width: 14 }, { header: 'Ngày xóa', width: 12 }, { header: 'Khách hàng', width: 34 }, { header: 'Chứng từ gốc', width: 24 }, { header: 'Lý do', width: 30 }, { header: 'Căn cứ', width: 30 }, { header: 'Loại tiền', width: 10 }, { header: 'Nguyên tệ', numeric: true, width: 16 }, { header: 'Số đã xóa', numeric: true, width: 18 }, { header: 'Bù dự phòng', numeric: true, width: 18 }, { header: 'Ghi chi phí', numeric: true, width: 18 }, { header: 'Đã thu lại', numeric: true, width: 18 }, { header: 'Còn theo dõi', numeric: true, width: 18 }, { header: 'Theo dõi đến', width: 16 }]}
          rows={shown.map(r => [r.number, formatDate(r.writtenOffOn), `${r.partnerCode} – ${r.partnerName}`, r.documents, r.reason, r.basis, r.currency ?? 'VND', r.foreignAmount, r.amount, r.provision, r.expense, r.recovered, r.remaining, until(r)])} /></div>
      <ErrorBox error={error} />
      {!error && <DoneMsg done={info} />}
      <SmartFilter label="Nợ khó đòi đã xử lý" state={f} patch={pf} clear={cf} shown={shown.length} total={rows.length} placeholder="Tìm số phiếu, khách hàng, chứng từ, lý do, số tiền"
        chips={[{ key: 'open', label: 'Còn theo dõi', count: rows.filter(r => !r.trackingEnded).length }, { key: 'ended', label: 'Hết thời hạn', count: rows.filter(r => r.trackingEnded).length }]} />
      <div className="scroll"><table className="grid" aria-label="Sổ theo dõi nợ khó đòi đã xử lý">
        <thead><tr><th>Số phiếu</th><th>Khách hàng</th><th>Chứng từ gốc</th><th>Lý do / căn cứ</th><th className="num">Số đã xóa</th><th className="num">Bù dự phòng</th><th className="num">Đã thu lại</th><th className="num">Còn theo dõi</th><th>Theo dõi đến</th><th /></tr></thead>
        <tbody>{shown.map(r => <tr key={key(r)}><td>{r.number}<div className="muted">{formatDate(r.writtenOffOn)} · {r.voucherNumber}</div></td><td>{r.partnerCode} – {r.partnerName}</td><td>{r.documents}</td><td>{r.reason}<div className="muted">{r.basis}</div></td>
          <td className="num">{formatMoney(r.amount)}{r.currency && <div className="muted">{money(r.foreignAmount, r.currency)}</div>}</td><td className="num">{r.provision === '0' ? '' : formatMoney(r.provision)}</td>
          <td className="num">{r.recovered === '0' ? '' : formatMoney(r.recovered)}{r.recoveries.map(x => <div key={x.id} className="muted">{formatDate(x.date)} · {x.voucherNumber}: {money(x.foreignAmount ?? x.amount, x.foreignAmount && r.currency)}{x.pending && ' (chờ ghi sổ)'}</div>)}</td>
          <td className="num">{money(r.remaining, r.currency)}</td><td>{until(r)}</td>
          <td>{r.remaining !== '0' && <button disabled={busy} onClick={() => setForm({ row: r, date: today(), amount: '', rate: '', cash: '', functional: false, income: '', note: '' })}>Thu lại nợ</button>}</td></tr>)}
          {shown.length === 0 && !busy && !error && <tr><td colSpan={10} className="muted">{seen ? 'Chưa có khoản nợ khó đòi nào đã xử lý.' : 'Chưa có số liệu của ngày này.'}</td></tr>}</tbody>
        {shown.length > 0 && <tfoot><tr><td colSpan={4}>Cộng (tiền hạch toán)</td><td className="num">{formatMoney(addMoney(shown.map(r => r.amount)))}</td><td className="num">{formatMoney(addMoney(shown.map(r => r.provision)))}</td><td className="num">{formatMoney(addMoney(shown.map(r => r.recovered)))}</td><td colSpan={3} /></tr></tfoot>}
      </table></div>
      {form && <Modal title={`Thu lại nợ ${form.row.number}`} onClose={() => setForm(null)} busy={busy} dirty={dirty} footer={<><ModalClose disabled={busy} /><button className="primary" disabled={busy} onClick={save}>Lập chứng từ thu</button></>}>
        <ErrorBox error={error} />
        <p>{form.row.partnerCode} – {form.row.partnerName}, còn theo dõi <b>{money(form.row.remaining, form.row.currency)}</b>.</p>
        <div className="form-row">
          <label>Ngày thu<input type="date" value={form.date} onChange={e => setForm({ ...form, date: e.target.value })} /></label>
          <label>Số thu ({form.row.currency ?? 'VND'})<MoneyInput value={form.amount} onChange={e => setForm({ ...form, amount: e.target.value })} /></label>
          {form.row.currency && <label>Tỷ giá<QtyInput className="num" size={10} value={form.rate} onChange={e => setForm({ ...form, rate: e.target.value })} /></label>}
          <label>Tài khoản tiền<AccountSelect accounts={accounts} value={form.cash} onChange={cash => setForm(s => s && { ...s, cash })} filter={a => a.cashKind === 'Cash' || a.cashKind === 'Bank'} /></label>
          <label>Tài khoản thu nhập<AccountSelect accounts={accounts} value={form.income} onChange={income => setForm(s => s && { ...s, income })} /></label>
        </div>
        {form.row.currency && <><label className="check"><input type="checkbox" checked={form.functional} onChange={e => setForm({ ...form, functional: e.target.checked })} /> Khách trả bằng VND</label>
          {parseMoney(form.amount) && parseRate(form.rate) && <p className="muted">Quy đổi: {formatMoney(mulMoney([parseMoney(form.amount)!, parseRate(form.rate)!], 0))} VND.</p>}</>}
        <label style={{ display: 'block' }}>Ghi chú<input style={{ width: '100%' }} value={form.note} onChange={e => setForm({ ...form, note: e.target.value })} /></label>
        <p className="muted">Để trống tài khoản thu nhập thì lấy theo vai trò "Thu nhập từ nợ khó đòi đã xử lý" ở Thiết lập.</p>
      </Modal>}
    </>
  )
}
