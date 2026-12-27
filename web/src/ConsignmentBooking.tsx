import { useCallback, useEffect, useState } from 'react'
import { get, post } from './api'
import { askText } from './ask'
import { AccountSelect, DoneMsg, ErrorBox, Modal, ModalClose, PartnerSelect } from './common'
import { type ConsignmentGoods, type ConsignmentPreview, type ConsignmentStep, isInvoiceStep, issuesInvoice, STEP_VI, stepBody, type StepForm, type StepRow } from './consignment'
import { type Info, voucherLink } from './done'
import { useAction, useCatalog } from './hooks'
import { STATUS_VI } from './labels'
import { formatDate, formatMoney, parseMoney } from './money'
import { navStore } from './nav'
import { hasPermission } from './perms'
import { QtyInput } from './QtyInput'
import type { RecordRow } from './recordforms'

type Document = NonNullable<StepRow['document']>
const openDocument = (d: Document, step: ConsignmentStep) => {
  if (d.type === 'voucher') { const l = voucherLink(d.id); navStore.go?.(l.screen, undefined, l.intent) } else navStore.go?.('trade', step === 'Commission' ? 'Purchase' : 'Sales', { open: { type: 'invoice', id: d.id } })
}

/** Các việc hạch toán của một bảng 01-BH đã chốt: xem trước rồi lập hóa đơn hoặc chứng từ nháp cho từng việc, hủy hạch toán, mở chứng từ đã lập. */
export function ConsignmentBooking({ record, onClose }: { record: RecordRow; onClose: () => void }) {
  const [rows, setRows] = useState<StepRow[] | null>(null), [step, setStep] = useState<ConsignmentStep | null>(null), [info, setInfo] = useState<Info>(null)
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => setRows(await get<StepRow[]>(`/form-records/${record.id}/consignment`))), [run, record.id])
  useEffect(() => { void load() }, [load])
  const undo = async (r: StepRow) => {
    const d = r.document!, reason = await askText(`Lý do hủy hạch toán ${STEP_VI[r.step].label.toLowerCase()} (${d.status === 'Posted' ? 'đảo' : 'hủy'} chứng từ ${d.number}):`)
    if (reason) await run(async () => { await post(`/form-records/${record.id}/consignment/undo`, { step: r.step, reason }); setInfo(`Đã hủy hạch toán ${d.number}.`); await load() }, { exclusive: true })
  }
  return <Modal title={`Hạch toán bảng ${record.number}, ${record.partnerName ?? ''}`} onClose={onClose} busy={busy} quick={!step} footer={<ModalClose disabled={busy} />}>
    <p className="muted">Mỗi việc lập một bản nháp; người có quyền duyệt rồi mới ghi sổ. Việc nào chưa cần thì để lại, lập sau.</p>
    <ErrorBox error={error} />
    {!error && <DoneMsg done={info} />}
    <div className="scroll"><table className="grid"><thead><tr><th>Việc</th><th className="num">Số tiền trên bảng</th><th>Đã lập</th><th /></tr></thead>
      <tbody>{rows?.map(r => <tr key={r.step}><td>{STEP_VI[r.step].label}<br /><span className="muted">{STEP_VI[r.step].entry}</span></td><td className="num">{r.amount == null ? '' : formatMoney(r.amount)}</td>
        <td>{r.document ? <><button className="link" onClick={() => openDocument(r.document!, r.step)}>{r.document.number}</button> {STATUS_VI[r.document.status] ?? r.document.status}</> : 'Chưa lập'}</td>
        <td>{!r.document && (isInvoiceStep(r.step) || hasPermission('voucher.create')) && <button disabled={busy || step === r.step} onClick={() => { setInfo(null); setStep(r.step) }}>Lập nháp</button>}
          {r.document?.type === 'voucher' && <button disabled={busy} onClick={() => undo(r)}>Hủy hạch toán</button>}</td></tr>)}</tbody></table></div>
    {step && <StepEditor key={step} record={record} step={step} onCancel={() => setStep(null)} onDone={d => { setStep(null); setInfo(`Đã lập ${d.type === 'invoice' ? 'hóa đơn' : 'chứng từ'} nháp ${d.number}. Bấm vào số để mở, duyệt và ghi sổ.`); void load() }} />}
  </Modal>
}

function StepEditor({ record, step, onDone, onCancel }: { record: RecordRow; step: ConsignmentStep; onDone: (d: Document) => void; onCancel: () => void }) {
  const invoice = isInvoiceStep(step), mayAwait = issuesInvoice(step), { postable, partners } = useCatalog()
  const [f, setF] = useState<StepForm>({ date: record.periodTo ?? record.recordDate, vatRate: '', included: false, series: '', no: '', invoiceDate: '', dueDate: '', awaitIssue: false, accountId: '', customerId: '' })
  const [seen, setSeen] = useState<{ key: string; data: ConsignmentPreview } | null>(null)
  const { busy, error, setError, run } = useAction()
  const rate = f.vatRate.trim() ? parseMoney(f.vatRate) : null, body = stepBody(step, f, rate), key = JSON.stringify(body), view = seen?.key === key ? seen.data : null
  const put = (patch: Partial<StepForm>) => setF(x => ({ ...x, ...patch }))
  const account = postable.find(a => a.id === f.accountId)
  const preview = () => run(async () => {
    if (f.vatRate.trim() && rate === null) { setError(new Error('Thuế suất chưa đọc được.')); return }
    setSeen({ key, data: await post<ConsignmentPreview>(`/form-records/${record.id}/consignment/preview`, body) })
  }, { exclusive: true })
  const save = () => run(async () => { if (view && !view.problems.length) onDone(await post<Document>(`/form-records/${record.id}/consignment`, { input: { ...body, fingerprint: view.fingerprint }, rowVersion: record.rowVersion })) }, { exclusive: true })
  return <section data-section="consignment-step">
    <h4>{STEP_VI[step].label}</h4>
    <div className="form-row">
      <label>Ngày hạch toán <input type="date" aria-label="Ngày hạch toán" value={f.date} onChange={e => put({ date: e.target.value })} /></label>
      {invoice && <><label>Thuế suất GTGT (%) <QtyInput aria-label="Thuế suất GTGT" value={f.vatRate} placeholder="Trống: không chịu thuế" onChange={e => put({ vatRate: e.target.value })} /></label>
        <label><input type="checkbox" checked={f.included} onChange={e => put({ included: e.target.checked })} /> Số tiền trên bảng đã gồm thuế</label></>}
      {step === 'Collection' && <><label>Tài khoản nhận tiền <AccountSelect accounts={postable} value={f.accountId} onChange={accountId => put({ accountId, customerId: '' })} ariaLabel="Tài khoản nhận tiền" /></label>
        {account?.requiresPartner && <label>Khách hàng <PartnerSelect partners={partners} value={f.customerId} onChange={customerId => put({ customerId })} ariaLabel="Khách hàng" /></label>}</>}
      {step !== 'CostOfSale' && <label>Hạn thanh toán <input type="date" aria-label="Hạn thanh toán" value={f.dueDate} onChange={e => put({ dueDate: e.target.value })} /></label>}
    </div>
    {invoice && <div className="form-row">
      {mayAwait && <label><input type="checkbox" checked={f.awaitIssue} onChange={e => put({ awaitIssue: e.target.checked })} /> Lấy số khi phát hành hóa đơn điện tử</label>}
      {!(mayAwait && f.awaitIssue) && <><label>Ký hiệu hóa đơn <input aria-label="Ký hiệu hóa đơn" value={f.series} onChange={e => put({ series: e.target.value })} /></label><label>Số hóa đơn <input aria-label="Số hóa đơn" value={f.no} onChange={e => put({ no: e.target.value })} /></label></>}
      <label>Ngày hóa đơn <input type="date" aria-label="Ngày hóa đơn" value={f.invoiceDate} onChange={e => put({ invoiceDate: e.target.value })} /></label></div>}
    <ErrorBox error={error} />
    <div className="form-row"><button disabled={busy} onClick={preview}>Xem trước</button><button className="primary" disabled={busy || !view || view.problems.length > 0} onClick={save}>Lập bản nháp</button><button disabled={busy} onClick={onCancel}>Thôi</button></div>
    {view && <>
      {view.problems.length > 0 && <div className="msg error" role="alert">Chưa lập được:<ul>{view.problems.map(p => <li key={p}>{p}</li>)}</ul></div>}
      {invoice && view.problems.length === 0 && <p>Tiền hàng <b>{formatMoney(view.net)}</b>, thuế GTGT <b>{formatMoney(view.vat)}</b></p>}
      {view.goods.length > 0 && <div className="scroll"><table className="grid"><thead><tr><th>Hàng</th><th className="num">Đang gửi</th><th className="num">Giá trị</th><th className="num">Đã bán</th><th className="num">Giá vốn</th><th className="num">Còn gửi</th></tr></thead>
        <tbody>{view.goods.map(g => <tr key={g.code}><td>{g.code} {g.name} ({g.unit})</td><td className="num">{formatMoney(g.onHand)}</td><td className="num">{formatMoney(g.onHandValue)}</td><td className="num">{formatMoney(g.sold)}</td><td className="num">{formatMoney(g.cost)}</td><td className="num">{formatMoney(g.left)}</td></tr>)}</tbody></table></div>}
      {view.lines.length > 0 && <table className="grid"><thead><tr><th>Tài khoản</th><th>Diễn giải</th><th className="num">Nợ</th><th className="num">Có</th></tr></thead>
        <tbody>{view.lines.map((l, i) => <tr key={i}><td>{l.accountCode} {l.accountName}</td><td>{l.description}</td><td className="num">{l.side === 'D' ? formatMoney(l.amount) : ''}</td><td className="num">{l.side === 'C' ? formatMoney(l.amount) : ''}</td></tr>)}</tbody></table>}
      {view.notes.map(n => <p key={n} className="muted">{n}</p>)}</>}
  </section>
}

/** Hàng của công ty đang ở các đại lý tại một ngày, theo phiếu kho và các bảng đã ghi giá vốn. */
export function ConsignmentGoodsPanel({ asOf }: { asOf: string }) {
  const [data, setData] = useState<ConsignmentGoods | null>(null), { error, run } = useAction()
  useEffect(() => { let live = true; void run(async () => { const d = await get<ConsignmentGoods>(`/form-records/consignment/goods?asOf=${asOf}`); if (live) setData(d) }); return () => { live = false } }, [run, asOf])
  return <section className="panel" data-section="consignment-goods"><h3>Hàng đang gửi đại lý đến {formatDate(asOf)}</h3>
    <p className="muted">Gửi hàng: lập phiếu xuất kho, đối tượng là đại lý, tài khoản đối ứng là tài khoản hàng gửi đi bán (157). Đại lý trả lại: phiếu nhập kho cùng đối ứng. <button className="link" onClick={() => navStore.go?.('stock', undefined, { stockTab: 'docs', stockType: 'Issue' })}>Lập phiếu xuất kho</button></p>
    <ErrorBox error={error} />
    {data && !error && <><div className="scroll"><table className="grid"><thead><tr><th>Đại lý</th><th>Hàng</th><th className="num">Đã gửi</th><th className="num">Trả lại</th><th className="num">Đã bán</th><th className="num">Còn gửi</th><th className="num">Giá trị</th></tr></thead>
      <tbody>{data.rows.map(r => <tr key={r.partnerId + r.itemId}><td>{r.partnerCode} {r.partnerName}</td><td>{r.itemCode} {r.itemName} ({r.unit})</td><td className="num">{formatMoney(r.sent)}</td><td className="num">{formatMoney(r.returned)}</td><td className="num">{formatMoney(r.sold)}</td><td className="num">{formatMoney(r.quantity)}</td><td className="num">{r.value == null ? 'Chờ tính giá' : formatMoney(r.value)}</td></tr>)}
        {data.rows.length === 0 && <tr><td colSpan={7} className="muted">Chưa có hàng gửi đại lý.</td></tr>}</tbody></table></div>
      {data.difference != null && Number(data.difference) !== 0 && <p className="msg error">Số dư sổ cái tài khoản {data.accountCode} là {formatMoney(data.ledgerBalance)}, lệch {formatMoney(data.difference)} so với bảng này: có bút toán ghi thẳng vào tài khoản, không qua phiếu kho.</p>}</>}
  </section>
}
