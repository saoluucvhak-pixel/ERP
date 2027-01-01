import { useCallback, useEffect, useState, type ReactNode } from 'react'
import { get, post, put } from './api'
import { askText } from './ask'
import { DoneMsg, ErrorBox, PartnerSelect } from './common'
import { PURCHASE_REQUEST_STATUS_VI } from './labels'
import { FormButtons } from './FormPrint'
import { loadFormPrint } from './printdata'
import { purchaseRequestForm } from './voucherform'
import { CostCenterSelect } from './CostCenterSelect'
import { useCostCenters } from './costcenters'
import type { Info } from './done'
import { useAction } from './hooks'
import { ItemSelect } from './ItemSelect'
import { formatDate, formatMoney, optionalRate, parseMoney, today } from './money'
import { isBlankLine, requestLines, type RequestField } from './purchaserequestlines'
import { MoneyInput } from './MoneyInput'
import { navStore } from './nav'
import { focusRowProps, useOpenTarget } from './opentarget'
import { QtyInput } from './QtyInput'
import { SmartFilter } from './SmartFilter'
import { useListFilter } from './serverlist'
import { confirmDiscard, useOpenGuard } from './unsaved'
import { who } from './approval'

type Status = 'Draft' | 'Submitted' | 'Approved' | 'Closed' | 'Cancelled'
interface ReqLine { lineNo: number; lineId: string; itemId: string; itemCode: string; itemName: string; unit: string; quantity: string; estimatedPrice: string | null; suggestedPartnerId: string | null
  suggestedPartnerName: string | null; note: string | null; ordered: string; received: string; invoiced: string; remaining: string }
interface ReqOrder { orderId: string; number: string; status: 'Draft' | 'Confirmed' | 'Closed' | 'Cancelled'; orderDate: string; partnerId: string; partnerName: string }
interface ReqInvoice { invoiceId: string; number: string; invoiceSeries: string; invoiceNo: string; total: string; settled: string; open: string; dueDate: string | null }
export interface PurchaseRequest { id: string; number: string; requestDate: string; neededDate: string; department: string | null; costCenterId: string | null; costCenterName: string | null; reason: string
  status: Status; progress: 'None' | 'Partial' | 'Full'; rejectNote: string | null; approvalNote: string | null; closeReason: string | null; createdByName: string | null; approvedByName: string | null
  estimatedTotal: string; rowVersion: number; lines: ReqLine[]; orders: ReqOrder[]; invoices: ReqInvoice[] }
interface ItemRef { id: string; code: string; name: string; unit: string; isActive: boolean; isService: boolean }
export interface SupplierRef { id: string; code: string; name: string; supplierStatus: 'Approved' | 'Pending' | 'Blocked' }
/** Dòng lập sẵn từ danh mục cần đặt hàng. */
export interface RequestPrefill { itemId: string; quantity: string; price: string }

interface FormLine { itemId: string; qty: string; price: string; partnerId: string; note: string }
interface Form { id: string | null; rowVersion: number; requestDate: string; neededDate: string; department: string; costCenterId: string; reason: string; lines: FormLine[] }

const STATUS_VI: Record<Status, string> = PURCHASE_REQUEST_STATUS_VI
const PROGRESS_VI = { None: 'chưa đặt', Partial: 'đặt một phần', Full: 'đã đặt đủ' } as const
const ORDER_VI = { Draft: 'nháp', Confirmed: 'đã xác nhận', Closed: 'đã đóng', Cancelled: 'đã hủy' } as const
const emptyLine = (): FormLine => ({ itemId: '', qty: '', price: '', partnerId: '', note: '' })
const blank = (): Form => ({ id: null, rowVersion: 0, requestDate: today(), neededDate: today(), department: '', costCenterId: '', reason: '', lines: [emptyLine()] })
const statusText = (r: PurchaseRequest) => r.status === 'Approved' || r.status === 'Closed' ? `${STATUS_VI[r.status]}, ${PROGRESS_VI[r.progress]}` : STATUS_VI[r.status]

/**
 * Đề nghị mua vật tư, hàng hóa (khâu 1 của chu trình mua hàng → thanh toán): lập, gửi duyệt, duyệt hoặc từ chối (về nháp kèm lý do), lập đơn mua nháp từng phần, đóng phần còn lại.
 * Không ghi Nhật ký. Mỗi dòng hiện đã đặt, đã nhập kho, đã lập hóa đơn; hóa đơn của các đơn hiện số đã trả, còn nợ.
 */
export function PurchaseRequestPanel({ suppliers, prefill, onChanged, onCount }:
  { suppliers: SupplierRef[]; prefill: RequestPrefill[] | null; onChanged: () => void; onCount?: (waiting: number) => void }) {
  const openId = useOpenTarget('purchaseRequest')
  const centers = useCostCenters()
  const [list, setList] = useState<PurchaseRequest[]>([])
  const [items, setItems] = useState<ItemRef[]>([])
  const [form, setForm] = useState<Form | null>(null)
  // Ô cần sửa của lần lưu vừa bị chặn: "dòng:ô". Sửa đúng dòng đó thì bỏ đánh dấu của dòng.
  const [badCells, setBadCells] = useState<Set<string>>(new Set())
  const [open, setOpen] = useState<string | null>(openId ?? null)
  const [order, setOrder] = useState<{ partnerId: string; lines: Record<number, { qty: string; price: string; vat: string }> } | null>(null)
  // Biểu mẫu đang gõ dở thì hỏi trước khi đóng, mở bản khác hay nhận dòng lập sẵn; `formSeq` đổi mỗi lần mở để bản mới là mốc so sánh mới.
  const [formSeq, setFormSeq] = useState(0)
  const formDirty = useOpenGuard(form, form ? `${form.id ?? 'new'}:${formSeq}` : null)
  const orderDirty = useOpenGuard(order, order ? open : null)
  const openForm = async (next: Form | null) => { if (!await confirmDiscard(formDirty)) return; setFormSeq(n => n + 1); setForm(next); setBadCells(new Set()) }
  const leaveOrder = async () => confirmDiscard(orderDirty)
  const [info, setInfo] = useState<Info>(null)
  const { busy, error, run, setError } = useAction()

  const load = useCallback(() => run(async () => {
    const rows = await get<PurchaseRequest[]>('/cycles/procurement/requests')
    setList(rows); onCount?.(rows.filter(r => r.status === 'Submitted' || r.status === 'Approved' && r.progress !== 'Full').length)
    setItems((await get<ItemRef[]>('/items')).filter(i => i.isActive && !i.isService))
  }), [run, onCount])
  useEffect(() => { load() }, [load])
  // Dòng chọn ở danh mục cần đặt hàng: mở sẵn đề nghị mới gồm các dòng đó (mỗi lần bấm là một mảng mới).
  const [seen, setSeen] = useState(prefill)
  const [incoming, setIncoming] = useState<Form | null>(null)
  if (prefill !== seen) {
    setSeen(prefill)
    if (prefill?.length) setIncoming({ ...blank(), lines: prefill.map(p => ({ itemId: p.itemId, qty: p.quantity, price: p.price, partnerId: '', note: '' })) })
  }
  // Đang gõ dở đề nghị khác thì hỏi trước khi thay bằng các dòng lập sẵn.
  // oxlint-disable-next-line react-hooks/exhaustive-deps -- chỉ chạy khi có dòng lập sẵn mới
  useEffect(() => { if (incoming) { setIncoming(null); void openForm(incoming) } }, [incoming])

  const shown = useListFilter('purchase-requests', list, {
    text: r => `${r.number} ${r.department ?? ''} ${r.costCenterName ?? ''} ${r.reason} ${r.lines.map(l => `${l.itemCode} ${l.itemName}`).join(' ')} ${r.orders.map(o => o.number).join(' ')}`,
    amount: r => r.estimatedTotal, date: r => r.requestDate, selects: { status: (r, v) => r.status === v },
  }, { keep: r => r.id === openId })

  const done = (text: string, fn: () => Promise<unknown>) => run(async () => { await fn(); setInfo(text); await load(); onChanged() })
  const rv = (r: PurchaseRequest) => `?rowVersion=${r.rowVersion}`
  const withReason = async (r: PurchaseRequest, q: string, path: string, text: string) => {
    const reason = await askText(q)
    if (reason) done(text, () => post(`/cycles/procurement/requests/${r.id}/${path}${rv(r)}`, { reason }))
  }

  const bad = (row: number, field: RequestField) => badCells.has(`${row}:${field}`)
  const save = () => {
    if (!form) return
    const { lines, problems } = requestLines(form.lines)
    setBadCells(new Set(problems.map(p => `${p.row}:${p.field}`)))
    if (problems.length) { setError(new Error(problems.map(p => p.message).join(' '))); return }
    const body = {
      requestDate: form.requestDate, neededDate: form.neededDate, reason: form.reason, department: form.department || null, costCenterId: form.costCenterId || null, lines,
    }
    run(async () => {
      const r = form.id ? await put<PurchaseRequest>(`/cycles/procurement/requests/${form.id}?rowVersion=${form.rowVersion}`, body) : await post<PurchaseRequest>('/cycles/procurement/requests', body)
      setForm(null); setOpen(r.id); setInfo(`Đã lưu đề nghị ${r.number} (nháp). Bấm "Gửi duyệt" khi đã đủ.`); await load(); onChanged()
    })
  }

  const edit = (r: PurchaseRequest) => openForm({
    id: r.id, rowVersion: r.rowVersion, requestDate: r.requestDate, neededDate: r.neededDate, department: r.department ?? '', costCenterId: r.costCenterId ?? '', reason: r.reason,
    lines: r.lines.map(l => ({ itemId: l.itemId, qty: formatMoney(l.quantity), price: formatMoney(l.estimatedPrice), partnerId: l.suggestedPartnerId ?? '', note: l.note ?? '' })),
  })

  const startOrder = async (r: PurchaseRequest) => {
    if (!await leaveOrder()) return
    setOpen(r.id)
    const first = r.lines.find(l => l.suggestedPartnerId && l.remaining !== '0')?.suggestedPartnerId ?? ''
    setOrder({ partnerId: first, lines: Object.fromEntries(r.lines.filter(l => l.remaining !== '0').map(l => [l.lineNo, { qty: formatMoney(l.remaining), price: formatMoney(l.estimatedPrice), vat: '' }])) })
  }
  const createOrder = (r: PurchaseRequest) => {
    if (!order) return
    let lines: { lineNo: number; quantity: string | null; unitPrice: string | null; vatRate: string | null }[]
    // Thuế suất gõ "10%" hay sai định dạng thì báo lỗi theo dòng, không lặng lẽ lập đơn không thuế.
    try { lines = Object.entries(order.lines).filter(([, v]) => v.qty.trim()).map(([no, v]) => ({ lineNo: Number(no), quantity: parseMoney(v.qty), unitPrice: parseMoney(v.price || '0'), vatRate: optionalRate(v.vat, `Thuế suất dòng ${no}`) })) }
    catch (e) { setError(e); return }
    if (lines.some(l => l.quantity == null || l.unitPrice == null)) { setError(new Error('Số lượng hoặc đơn giá không hợp lệ.')); return }
    run(async () => {
      const o = await post<{ id: string; number: string }>(`/cycles/procurement/requests/${r.id}/create-order`, { partnerId: order.partnerId, lines })
      setOrder(null)
      setInfo({ text: `Đã lập đơn mua nháp ${o.number} theo đề nghị ${r.number}; ${who()} xác nhận ở màn Đơn hàng.`, links: [{ label: `Mở ${o.number}`, screen: 'orders', kind: 'Purchase', intent: { open: { type: 'order', id: o.id } } }] })
      await load(); onChanged()
    })
  }

  const setLine = (i: number, patch: Partial<FormLine>) => {
    if (!form) return
    setForm({ ...form, lines: form.lines.map((l, j) => j === i ? { ...l, ...patch } : l) })
    if ([...badCells].some(k => k.startsWith(`${i + 1}:`))) setBadCells(new Set([...badCells].filter(k => !k.startsWith(`${i + 1}:`))))
  }
  const mark = (row: number, field: RequestField) => bad(row, field) ? { outline: '2px solid var(--danger)', outlineOffset: -2 } : undefined
  const approved = suppliers.filter(p => p.supplierStatus === 'Approved')

  return (
    <div className="panel" data-section="requests">
      <strong>Đề nghị mua vật tư, hàng hóa</strong>
      <span className="muted"> · không ghi Nhật ký; người duyệt khác người lập, từ chối trả về nháp kèm lý do. Đã duyệt thì lập đơn mua nháp, một dòng chia được nhiều đơn nhưng tổng đặt không vượt số đề nghị.</span>
      <ErrorBox error={error} />
      {!error && <DoneMsg done={info} />}
      {!form && <div className="toolbar"><button className="primary" disabled={busy} onClick={() => openForm(blank())}>Lập đề nghị mua hàng</button></div>}

      {form && <div className="panel" data-section="request-form">
        <strong>{form.id ? 'Sửa đề nghị' : 'Đề nghị mới'}</strong>
        <div className="form-row">
          <label>Ngày đề nghị<input type="date" value={form.requestDate} onChange={e => setForm({ ...form, requestDate: e.target.value })} /></label>
          <label>Cần trước ngày<input type="date" value={form.neededDate} onChange={e => setForm({ ...form, neededDate: e.target.value })} /></label>
          {centers.length > 0
            ? <label>Bộ phận<CostCenterSelect centers={centers} value={form.costCenterId} onChange={id => setForm({ ...form, costCenterId: id })} /></label>
            : <label>Bộ phận<input aria-label="Bộ phận đề nghị" value={form.department} onChange={e => setForm({ ...form, department: e.target.value })} /></label>}
          <label style={{ flex: 1 }}>Lý do<input aria-label="Lý do đề nghị" value={form.reason} onChange={e => setForm({ ...form, reason: e.target.value })} /></label>
        </div>
        <div className="scroll"><table className="grid">
          <thead><tr><th>Vật tư, hàng hóa</th><th>ĐVT</th><th className="num">Số lượng</th><th className="num">Đơn giá dự kiến</th><th>Nhà cung cấp gợi ý</th><th>Ghi chú</th><th /></tr></thead>
          <tbody>{form.lines.map((l, i) => <tr key={i}>
            <td style={mark(i + 1, 'item')} data-invalid={bad(i + 1, 'item') || undefined}><ItemSelect items={items} value={l.itemId} onChange={id => setLine(i, { itemId: id })} ariaLabel={`Vật tư dòng ${i + 1}`} width={260} /></td>
            <td>{items.find(x => x.id === l.itemId)?.unit ?? ''}</td>
            <td className="num" style={mark(i + 1, 'qty')} data-invalid={bad(i + 1, 'qty') || undefined}><QtyInput aria-invalid={bad(i + 1, 'qty') || undefined} aria-label={`Số lượng dòng ${i + 1}`} style={{ width: 90, textAlign: 'right' }} value={l.qty} onChange={e => setLine(i, { qty: e.target.value })} /></td>
            <td className="num" style={mark(i + 1, 'price')} data-invalid={bad(i + 1, 'price') || undefined}><MoneyInput aria-invalid={bad(i + 1, 'price') || undefined} aria-label={`Đơn giá dự kiến dòng ${i + 1}`} style={{ width: 110, textAlign: 'right' }} value={l.price} onChange={e => setLine(i, { price: e.target.value })} /></td>
            <td><PartnerSelect partners={suppliers} value={l.partnerId} onChange={id => setLine(i, { partnerId: id })} ariaLabel={`Nhà cung cấp gợi ý dòng ${i + 1}`} /></td>
            <td><input aria-label={`Ghi chú dòng ${i + 1}`} value={l.note} onChange={e => setLine(i, { note: e.target.value })} /></td>
            <td><button className="link" disabled={form.lines.length === 1} onClick={() => { setForm({ ...form, lines: form.lines.filter((_, j) => j !== i) }); setBadCells(new Set()) }}>Bỏ dòng</button></td>
          </tr>)}</tbody>
        </table></div>
        <div className="toolbar">
          <button onClick={() => setForm({ ...form, lines: [...form.lines, emptyLine()] })}>Thêm dòng</button>
          <button className="primary" disabled={busy || !form.reason.trim() || form.lines.every(isBlankLine)} onClick={save}>Lưu nháp</button>
          <button onClick={() => openForm(null)}>Đóng</button>
        </div>
      </div>}

      <SmartFilter label="Đề nghị mua hàng" dateLabel="ngày đề nghị" allDates {...shown.bar} placeholder="Tìm số đề nghị, bộ phận, lý do, vật tư, số đơn mua"
        selects={[{ key: 'status', label: 'Trạng thái', options: Object.entries(STATUS_VI).map(([value, label]) => ({ value, label })) }]} />
      <div className="scroll"><table className="grid">
        <thead><tr><th>Số</th><th>Ngày</th><th>Bộ phận</th><th>Cần trước</th><th>Lý do</th><th className="num">Dự kiến</th><th>Trạng thái</th><th /></tr></thead>
        <tbody>{shown.shown.map(r => <RequestRow key={r.id} r={r} focus={focusRowProps(r.id, openId)} open={open === r.id} busy={busy}
          onToggle={async () => { if (!await leaveOrder()) return; setOpen(open === r.id ? null : r.id); setOrder(null) }}
          actions={<>
            {r.status === 'Draft' && <>
              <button disabled={busy} onClick={() => edit(r)}>Sửa</button>
              <button className="primary" disabled={busy} onClick={() => done(`Đã gửi duyệt ${r.number}; ${who()} duyệt.`, () => post(`/cycles/procurement/requests/${r.id}/submit${rv(r)}`))}>Gửi duyệt</button></>}
            {r.status === 'Submitted' && <>
              <button className="primary" disabled={busy} onClick={() => done(`Đã duyệt ${r.number}.`, () => post(`/cycles/procurement/requests/${r.id}/approve${rv(r)}`, { note: null }))}>Duyệt</button>
              <button disabled={busy} onClick={() => withReason(r, 'Lý do từ chối (đề nghị trở về nháp để người lập sửa):', 'reject', `Đã từ chối ${r.number}, đề nghị về nháp.`)}>Từ chối</button>
              <button disabled={busy} onClick={() => done(`Đã thu hồi ${r.number} về nháp.`, () => post(`/cycles/procurement/requests/${r.id}/recall${rv(r)}`))}>Thu hồi</button></>}
            {r.status === 'Approved' && <>
              {r.progress !== 'Full' && <button className="primary" disabled={busy} onClick={() => startOrder(r)}>Lập đơn mua</button>}
              <button disabled={busy} onClick={() => withReason(r, 'Lý do đóng đề nghị (phần chưa đặt không đặt nữa):', 'close', `Đã đóng ${r.number}.`)}>Đóng</button></>}
            {(r.status === 'Draft' || r.status === 'Submitted' || r.status === 'Approved' && r.orders.every(o => o.status === 'Cancelled')) &&
              <button disabled={busy} onClick={() => withReason(r, 'Lý do hủy đề nghị:', 'cancel', `Đã hủy ${r.number}.`)}>Hủy</button>}
          </>}>
          {order && open === r.id && r.status === 'Approved' && <div className="panel" data-section="request-order">
            <strong>Lập đơn mua nháp từ {r.number}</strong>
            <div className="toolbar">
              <label>Nhà cung cấp (đã duyệt)<PartnerSelect partners={approved} value={order.partnerId} onChange={id => setOrder({ ...order, partnerId: id })} ariaLabel="Nhà cung cấp của đơn" /></label>
            </div>
            <div className="scroll"><table className="grid"><thead><tr><th>Dòng</th><th>Vật tư</th><th className="num">Còn được đặt</th><th className="num">SL đặt</th><th className="num">Đơn giá</th><th className="num">Thuế GTGT %</th></tr></thead>
              <tbody>{r.lines.filter(l => order.lines[l.lineNo]).map(l => { const v = order.lines[l.lineNo]; const set = (p: Partial<typeof v>) => setOrder({ ...order, lines: { ...order.lines, [l.lineNo]: { ...v, ...p } } })
                return <tr key={l.lineNo}><td>{l.lineNo}</td><td>{l.itemCode} – {l.itemName}</td><td className="num">{formatMoney(l.remaining)} {l.unit}</td>
                  <td className="num"><QtyInput aria-label={`SL đặt dòng ${l.lineNo}`} style={{ width: 90, textAlign: 'right' }} value={v.qty} onChange={e => set({ qty: e.target.value })} /></td>
                  <td className="num"><MoneyInput aria-label={`Đơn giá dòng ${l.lineNo}`} style={{ width: 110, textAlign: 'right' }} value={v.price} onChange={e => set({ price: e.target.value })} /></td>
                  <td className="num"><QtyInput aria-label={`Thuế suất dòng ${l.lineNo}`} style={{ width: 60, textAlign: 'right' }} value={v.vat} onChange={e => set({ vat: e.target.value })} /></td></tr>
              })}</tbody></table></div>
            <div className="muted">Để trống số lượng ở dòng nào thì dòng đó không vào đơn này. Đơn lập ra ở trạng thái nháp, ngày cần hàng theo đề nghị.</div>
            <div className="toolbar"><button className="primary" disabled={busy || !order.partnerId} onClick={() => createOrder(r)}>Lập đơn mua nháp</button><button onClick={async () => { if (await leaveOrder()) setOrder(null) }}>Thôi</button></div>
          </div>}
        </RequestRow>)}
          {shown.shown.length === 0 && <tr><td colSpan={8} className="muted">{shown.empty ?? 'Chưa có đề nghị mua hàng.'}</td></tr>}</tbody>
      </table></div>
    </div>
  )
}

function RequestRow({ r, focus, open, busy, onToggle, actions, children }: { r: PurchaseRequest; focus: object; open: boolean; busy: boolean; onToggle: () => void; actions: ReactNode; children?: ReactNode }) {
  const note = r.rejectNote ? `Bị từ chối: ${r.rejectNote}` : r.closeReason ? `Lý do: ${r.closeReason}` : null
  return <>
    <tr {...focus}>
      <td><button className="link" disabled={busy} onClick={onToggle} aria-expanded={open}>{r.number}</button></td><td>{formatDate(r.requestDate)}</td><td>{r.costCenterName ?? r.department ?? ''}</td>
      <td>{formatDate(r.neededDate)}</td><td>{r.reason}</td><td className="num">{formatMoney(r.estimatedTotal)}</td>
      <td>{statusText(r)}{note && <div className="muted">{note}</div>}</td>
      <td style={{ display: 'flex', gap: 4, flexWrap: 'wrap' }}>{actions}</td>
    </tr>
    {open && <tr><td colSpan={8}>
      <div className="muted">Người lập: {r.createdByName ?? ''}{r.approvedByName ? ` · người duyệt: ${r.approvedByName}` : ''}{r.approvalNote ? ` (${r.approvalNote})` : ''}</div>
      <div className="scroll"><table className="grid"><thead><tr><th>Dòng</th><th>Vật tư</th><th>ĐVT</th><th className="num">Đề nghị</th><th className="num">Đã đặt</th><th className="num">Còn được đặt</th><th className="num">Đã nhập kho</th><th className="num">Đã lập hóa đơn</th><th className="num">Giá dự kiến</th><th>NCC gợi ý</th></tr></thead>
        <tbody>{r.lines.map(l => <tr key={l.lineNo}><td>{l.lineNo}</td><td title={l.note ?? ''}>{l.itemCode} – {l.itemName}</td><td>{l.unit}</td><td className="num">{formatMoney(l.quantity)}</td>
          <td className="num">{formatMoney(l.ordered)}</td><td className="num">{formatMoney(l.remaining)}</td><td className="num">{formatMoney(l.received)}</td><td className="num">{formatMoney(l.invoiced)}</td>
          <td className="num">{formatMoney(l.estimatedPrice)}</td><td>{l.suggestedPartnerName ?? ''}</td></tr>)}</tbody></table></div>
      <div style={{ marginTop: 4 }}><FormButtons printLabel="In phiếu đề nghị" label={`Đề nghị mua hàng ${r.number}`} fileName={r.number}
        load={async () => {
          // Đọc lại đề nghị từ máy chủ: dòng danh sách có thể đã cũ (người khác sửa, duyệt, đặt hàng sau lúc tải).
          const fresh = await get<PurchaseRequest>(`/cycles/procurement/requests/${r.id}`)
          const data = await loadFormPrint('DNMH', fresh.requestDate)
          return { data, form: purchaseRequestForm({ ...fresh, department: fresh.costCenterName ?? fresh.department }, data) }
        }} /></div>
      {r.orders.length > 0 && <div style={{ marginTop: 4 }}>Đơn mua: {r.orders.map(o => <button key={o.orderId} className="link" title={`${o.partnerName}, ${formatDate(o.orderDate)}`}
        onClick={() => navStore.go?.('orders', 'Purchase', { open: { type: 'order', id: o.orderId } })}>{o.number} ({ORDER_VI[o.status]})</button>)}</div>}
      {r.invoices.length > 0 && <table className="grid" style={{ marginTop: 4 }}><thead><tr><th>Hóa đơn mua</th><th>Hạn trả</th><th className="num">Tổng tiền</th><th className="num">Đã trả, cấn trừ</th><th className="num">Còn nợ</th></tr></thead>
        <tbody>{r.invoices.map(i => <tr key={i.invoiceId}><td>{i.number} · {i.invoiceSeries}/{i.invoiceNo}</td><td>{formatDate(i.dueDate)}</td><td className="num">{formatMoney(i.total)}</td>
          <td className="num">{formatMoney(i.settled)}</td><td className="num">{formatMoney(i.open)}</td></tr>)}</tbody></table>}
      {children}
    </td></tr>}
  </>
}
