import { PRODUCT_NAME } from './brand'
import { useCallback, useEffect, useState } from 'react'
import { ApiError, get, post, put } from './api'
import { askForm, askText } from './ask'
import { AccountSelect, ErrorBox, ExportButton, DoneMsg } from './common'
import { navStore } from './nav'
import { useAction, useCatalog } from './hooks'
import { PrintCompany, PrintJob } from './print'
import { type Info, doneOf, type DoneOf } from './done'
import { PurchaseControlPanel } from './PurchaseControl'
import { addMoney, formatDate, formatMoney, parseMoney, today } from './money'
import { MoneyInput } from './MoneyInput'
import { who } from './approval'
import { QtyInput } from './QtyInput'
import { SmartFilter } from './SmartFilter'
import { useListFilter } from './serverlist'
import { groupSelects, useGroups } from './groupdata'

interface QueueRow { invoiceId: string; number: string; invoiceSeries: string; invoiceNo: string; invoiceDate: string; dueDate: string | null; partnerId: string; partnerCode: string; partnerName: string
  total: string; open: string; hasReceiptLink: boolean; fromOrder: boolean; acceptanceId: string | null; settleJournalLineId?: string | null; stage: string; mismatchCount: number; matchNotes: string[] | null
  /** Hóa đơn ngoại tệ: open/total là tiền hạch toán của cả hóa đơn; openForeign là nguyên tệ còn nợ, openFunctionalPart là phần thuế bằng tiền hạch toán. */
  currency: string | null; foreignTotal: string | null; openForeign: string | null; openFunctionalPart: string; functionalLineId: string | null; payableAccountId: string | null; pendingVoucherId: string | null; pendingVoucherNumber: string | null }
interface InspLine { stockLineNo: number; itemCode: string; itemName: string; unit: string; receivedQty: string; acceptedQty: string; rejectedQty: string; note: string | null }
interface Inspection { id: string; number: string; inspectionDate: string; inspector: string; conclusion: string | null; lines: InspLine[] }
interface ReceiptRow { stockDocumentId: string; stockNumber: string; documentDate: string; status: string; partnerName: string; description: string; totalQty: string; inspection: Inspection | null }
interface ReorderRow { itemId: string; code: string; name: string; unit: string; onHand: string; minStock: string; suggestedQty: string; lastPrice: string | null; lastPartnerId: string | null; onOrder: string; orders: { orderId: string; number: string; status: string; remaining: string }[] }
interface SupplierRow { id: string; code: string; name: string; isActive: boolean; isSupplier: boolean; supplierStatus: 'Approved' | 'Pending' | 'Blocked'; supplierStatusReason: string | null }
interface RatingRow { partnerId: string; receipts: number; purchaseAmount: string; acceptRate: string | null; onTimeRate: string | null; score: number | null; grade: string | null }
const SUPPLIER_VI = { Approved: 'Đã duyệt', Pending: 'Chờ duyệt', Blocked: 'Bị chặn' } as const
interface InboxRow { acceptanceId: string; invoiceId: string; currency: string | null; openForeign: string | null; needsReview: boolean; pendingVoucherId: string | null; pendingVoucherNumber: string | null; invoiceNumber: string; invoiceSeries: string; invoiceNo: string; partnerName: string; amount: string; open: string; dueDate: string | null; stage: string
  paymentOrderId: string | null; paymentOrderNumber: string | null; acceptedAt: string; note: string | null; closeReason: string | null }

const STAGE_VI: Record<string, string> = {
  NOT_ACCEPTED: 'Chưa chấp nhận', AWAITING_ORDER: 'Chờ tạo lệnh', ORDER_CREATED: 'Lệnh chờ duyệt', VOUCHER_PENDING: 'Chứng từ chi chờ ghi sổ', ORDER_APPROVED: 'Lệnh đã duyệt',
  SENT_TO_BANK: 'Đã gửi ngân hàng', BANK_EXECUTED: 'NH đã chi, chờ ghi sổ', PAID: 'Đã thanh toán', REJECTED: 'Bị từ chối', CANCELLED: 'Đã rút',
}

/** Hóa đơn ngoại tệ không có lệnh thanh toán: khâu sau khi chấp nhận là lập chứng từ chi. */
const stageVi = (r: { stage: string; currency: string | null }) => r.currency && r.stage === 'AWAITING_ORDER' ? 'Chờ lập chứng từ chi' : STAGE_VI[r.stage] ?? r.stage

/** Khâu của chu trình theo tệp phân tích ERP (mục V.2): "ghi Nhật ký" = khâu đó phát sinh bút toán. */
const STEPS: { label: string; journal: boolean; screen?: string; note?: string }[] = [
  { label: 'Yêu cầu mua hàng', journal: false },
  { label: 'Đơn mua', journal: false, screen: 'orders' },
  { label: 'Nhận hàng, kiểm nghiệm, nhập kho', journal: true, screen: 'stock' },
  { label: 'Hóa đơn mua', journal: true, screen: 'trade' },
  { label: 'Chấp nhận thanh toán', journal: false },
  { label: 'Lệnh thanh toán', journal: false, screen: 'bank' },
  { label: 'Ngân hàng chi', journal: true, screen: 'bank' },
]

/** Chu trình mua hàng → thanh toán: hàng chờ theo ngày đáo hạn, chấp nhận thanh toán (không ghi Nhật ký), hộp thư của chu trình thanh toán. */
export function ProcurementView() {
  const { accounts } = useCatalog()
  const [queue, setQueue] = useState<QueueRow[]>([])
  const [inbox, setInbox] = useState<InboxRow[]>([])
  const [reorder, setReorder] = useState<ReorderRow[]>([])
  const [receipts, setReceipts] = useState<ReceiptRow[]>([])
  const [suppliers, setSuppliers] = useState<SupplierRow[]>([])
  const partnerGroups = useGroups('Partner')
  const got = useListFilter('goods-receipts', receipts, {
    text: r => `${r.stockNumber} ${r.partnerName} ${r.description} ${r.inspection?.number ?? ''} ${r.inspection?.inspector ?? ''}`, date: r => r.documentDate, chips: { none: r => !r.inspection, rejected: r => !!r.inspection?.lines.some(l => l.rejectedQty !== '0') },
  })
  const [allGot, setAllGot] = useState(false)
  const rated = useListFilter('suppliers', suppliers, { text: p => `${p.code} ${p.name}`, selects: { status: (p, v) => p.supplierStatus === v, group: (p, v) => partnerGroups.inGroup(p.id, v) } })
  const due = useListFilter('payable-queue', queue, {
    text: r => `${r.number} ${r.invoiceSeries}/${r.invoiceNo} ${r.partnerCode} ${r.partnerName}`, amount: r => Number(r.open), date: r => r.dueDate, selects: { group: (r, v) => partnerGroups.inGroup(r.partnerId, v) },
    chips: { overdue: r => r.dueDate != null && r.dueDate < today(), mismatch: r => r.mismatchCount > 0, foreign: r => !!r.currency, waiting: r => r.stage === 'NOT_ACCEPTED' },
  })
  const [rating, setRating] = useState<Record<string, RatingRow>>({})
  const [policy, setPolicy] = useState(false)
  const [pick, setPick] = useState<Record<string, { qty: string; price: string }>>({})
  const [orderSupplier, setOrderSupplier] = useState('')
  const [inspecting, setInspecting] = useState<{ r: ReceiptRow; inspector: string; conclusion: string; accepted: Record<number, string> } | null>(null)
  const [printBb, setPrintBb] = useState<{ r: ReceiptRow; bb: Inspection } | null>(null)
  const [bank, setBank] = useState('')
  const [info, setInfo] = useState<Info>(null)
  const { busy, error, run } = useAction()
  const asOf = today()

  const load = useCallback(() => run(async () => {
    setQueue(await get<QueueRow[]>(`/cycles/procurement/payable-queue?asOf=${asOf}`))
    setInbox(await get<InboxRow[]>('/cycles/payment/inbox'))
    setReorder(await get<ReorderRow[]>('/cycles/procurement/reorder-list'))
    setReceipts(await get<ReceiptRow[]>('/cycles/procurement/receipts'))
    setSuppliers((await get<SupplierRow[]>('/partners')).filter(p => p.isSupplier && p.isActive))
    setPolicy((await get<{ require: boolean }>('/cycles/procurement/suppliers/policy')).require)
    const rows = await get<RatingRow[]>(`/cycles/procurement/suppliers/rating?fromDate=${asOf.slice(0, 4)}-01-01&toDate=${asOf}`)
    setRating(Object.fromEntries(rows.map(r => [r.partnerId, r])))
  }), [run, asOf])
  useEffect(() => { load() }, [load])

  const act = (label: DoneOf, fn: () => Promise<unknown>) => run(async () => { const r = await fn(); setInfo(doneOf(label, r)); await load() })
  const ask = (q: string) => askText(q)
  const count = (s: string) => queue.filter(r => r.stage === s).length
  const stepCount: Record<number, number | null> = { 0: reorder.length, 2: receipts.filter(r => !r.inspection).length, 4: count('NOT_ACCEPTED'), 5: count('AWAITING_ORDER') + count('ORDER_CREATED'), 6: count('VOUCHER_PENDING') + count('ORDER_APPROVED') + count('SENT_TO_BANK') + count('BANK_EXECUTED') }

  const more = (v: string | null) => v != null && v !== '0'
  const openVoucher = (r: { pendingVoucherId: string | null; pendingVoucherNumber: string | null }) =>
    r.pendingVoucherId && <button className="link" onClick={() => navStore.go?.('vouchers', undefined, { open: { type: 'voucher', id: r.pendingVoucherId! } })}>Mở {r.pendingVoucherNumber}</button>
  const cashFor = (r: QueueRow, lineId: string) => navStore.go?.('cash', undefined, { voucherType: 'CP', businessEvent: 'SUPPLIER_PAYMENT', from: { type: 'openItems', partnerId: r.partnerId, lineIds: [lineId] } })
  /** Lập chứng từ chi cho hóa đơn đã chấp nhận. Hóa đơn ngoại tệ có hai khoản: nguyên tệ (màn Ngoại tệ) và thuế bằng tiền hạch toán (phiếu chi). */
  const payFrom = (r: QueueRow) => r.stage !== 'AWAITING_ORDER' || !r.settleJournalLineId ? null : r.currency
    ? <>
      {more(r.openForeign) && r.payableAccountId && <button disabled={busy} title="Màn Ngoại tệ tải lại khoản nợ, tính tỷ giá xuất tiền và chênh lệch tỷ giá" onClick={() => navStore.go?.('fx', undefined, { from: { type: 'fxItems', accountId: r.payableAccountId!, partnerId: r.partnerId, lineIds: [r.settleJournalLineId!] } })}>Chi {r.currency}</button>}
      {more(r.openFunctionalPart) && r.functionalLineId && <button disabled={busy} title="Phần thuế GTGT của hóa đơn ghi nợ bằng tiền hạch toán" onClick={() => cashFor(r, r.functionalLineId!)}>Chi phần thuế</button>}
    </>
    : <button disabled={busy} title="Trả bằng tiền mặt hoặc báo Nợ, không qua lệnh thanh toán" onClick={() => cashFor(r, r.settleJournalLineId!)}>Lập phiếu chi</button>

  return (
    <>
      <div className="toolbar"><h2>Chu trình mua hàng → thanh toán</h2><button onClick={() => load()} disabled={busy}>Tải lại</button>
        <ExportButton fileName={`Cho_thanh_toan_${asOf}`} sheet="Chờ thanh toán" title="Hóa đơn mua chờ thanh toán theo ngày đáo hạn" subtitle={`Đến ngày ${asOf.split('-').reverse().join('/')}`} disabled={due.shown.length === 0}
          columns={[{ header: 'Đáo hạn' }, { header: 'Hóa đơn', width: 20 }, { header: 'Nhà cung cấp', width: 34 }, { header: 'Còn nợ', numeric: true }, { header: 'Loại tiền' }, { header: 'Nguyên tệ còn nợ', numeric: true }, { header: 'Giai đoạn', width: 24 }]}
          rows={due.shown.map(r => [r.dueDate ?? '', `${r.invoiceSeries}/${r.invoiceNo}`, `${r.partnerCode} – ${r.partnerName}`, r.open, r.currency ?? '', r.openForeign ?? '', stageVi(r)])} />
      </div>
      <ErrorBox error={error} />
      {!error && <DoneMsg done={info} />}

      <div className="panel" style={{ display: 'flex', gap: 6, flexWrap: 'wrap', alignItems: 'stretch' }}>
        {STEPS.map((s, i) => (
          <div key={s.label} style={{ flex: '1 1 130px', border: '1px solid var(--line)', borderRadius: 6, padding: '6px 8px', cursor: s.screen ? 'pointer' : undefined, opacity: s.note ? 0.6 : 1 }}
            onClick={() => s.screen && navStore.go?.(s.screen)}>
            <div style={{ fontWeight: 600 }}>{i + 1}. {s.label}</div>
            <div className="muted">{s.note ?? (s.journal ? 'ghi Nhật ký' : 'không ghi Nhật ký')}</div>
            {stepCount[i] != null && <div>{stepCount[i]} chứng từ</div>}
          </div>))}
      </div>

      <div className="panel" data-section="receipts">
        <strong>Nhận hàng và biên bản kiểm nghiệm</strong>
        <span className="muted"> · biên bản ghi số lượng thực nhận đạt của từng dòng phiếu nhập (không ghi Nhật ký); hóa đơn vượt số lượng đạt hoặc lệch đơn giá đơn đặt hàng thì bị chặn chấp nhận thanh toán</span>
        <SmartFilter label="Phiếu nhập chờ kiểm nghiệm" dateLabel="ngày phiếu" allDates {...got.bar} placeholder="Tìm số phiếu, nhà cung cấp, người kiểm nghiệm" chips={[{ key: 'none', label: 'Chưa có biên bản', count: receipts.filter(r => !r.inspection).length }, { key: 'rejected', label: 'Có hàng không đạt', count: receipts.filter(r => r.inspection?.lines.some(l => l.rejectedQty !== '0')).length }]} />
        <div className="scroll"><table className="grid">
          <thead><tr><th>Phiếu nhập</th><th>Ngày</th><th>Nhà cung cấp</th><th className="num">Số lượng nhận</th><th>Biên bản kiểm nghiệm</th><th /></tr></thead>
          <tbody>{got.shown.slice(0, allGot ? undefined : 30).map(r => (
            <tr key={r.stockDocumentId}><td>{r.stockNumber}<div className="muted">{r.status === 'Draft' ? 'Nháp' : 'Đã ghi sổ'}</div></td><td>{formatDate(r.documentDate)}</td><td>{r.partnerName}</td><td className="num">{formatMoney(r.totalQty)}</td>
              <td>{r.inspection ? <>{r.inspection.number} · {r.inspection.inspector}{r.inspection.lines.some(l => l.rejectedQty !== '0') && <div style={{ color: 'var(--danger)' }}>Không đạt: {r.inspection.lines.filter(l => l.rejectedQty !== '0').map(l => `${l.itemCode} ${formatMoney(l.rejectedQty)}`).join(', ')}</div>}</> : <span className="muted">chưa kiểm nghiệm</span>}</td>
              <td style={{ display: 'flex', gap: 4 }}>
                {!r.inspection && <button className="primary" disabled={busy} onClick={async () => setInspecting({ r, inspector: '', conclusion: '', accepted: {} })}>Lập biên bản</button>}
                {r.inspection && <button onClick={() => setPrintBb({ r, bb: r.inspection! })}>In biên bản</button>}
                {r.inspection && <button className="danger" disabled={busy} onClick={async () => { const reason = await ask('Lý do hủy biên bản (để lập lại):'); if (reason) act('Đã hủy biên bản kiểm nghiệm.', () => post(`/cycles/procurement/inspections/${r.inspection!.id}/cancel`, { reason })) }}>Hủy</button>}
              </td></tr>))}
            {got.shown.length > 30 && !allGot && <tr><td colSpan={6} className="muted">Đang hiển thị 30/{got.shown.length} phiếu mới nhất. <button type="button" onClick={() => setAllGot(true)}>Xem tất cả</button></td></tr>}
            {got.shown.length === 0 && <tr><td colSpan={6} className="muted">{got.empty ?? 'Chưa có phiếu nhập kho.'}</td></tr>}</tbody>
        </table></div>
        {inspecting && <div className="panel" style={{ marginTop: 8 }}>
          <strong>Biên bản kiểm nghiệm cho {inspecting.r.stockNumber}</strong>
          <div className="form-row">
            <label style={{ flex: 1 }}>Người / ban kiểm nghiệm<input value={inspecting.inspector} onChange={e => setInspecting(v => v && { ...v, inspector: e.target.value })} /></label>
            <label style={{ flex: 1 }}>Kết luận<input value={inspecting.conclusion} onChange={e => setInspecting(v => v && { ...v, conclusion: e.target.value })} /></label>
          </div>
          <InspectionLines key={inspecting.r.stockDocumentId} receiptId={inspecting.r.stockDocumentId} accepted={inspecting.accepted} onChange={acc => setInspecting(v => v && { ...v, accepted: acc })} />
          <div className="toolbar">
            <button className="primary" disabled={busy || !inspecting.inspector.trim()} onClick={() => run(async () => {
              const lines = Object.entries(inspecting.accepted).filter(([, q]) => q.trim() !== '').map(([no, q]) => ({ stockLineNo: Number(no), acceptedQty: parseMoney(q) }))
              if (lines.some(l => l.acceptedQty == null)) throw new Error('Số lượng đạt không hợp lệ.')
              const res = await post<{ number: string }>('/cycles/procurement/inspections', { stockDocumentId: inspecting.r.stockDocumentId, inspectionDate: today(), inspector: inspecting.inspector.trim(), conclusion: inspecting.conclusion.trim() || null, lines })
              setInfo(`Đã lập biên bản kiểm nghiệm ${res.number}.`); setInspecting(null); await load()
            })}>Lưu biên bản</button><button onClick={() => setInspecting(null)}>Đóng</button></div>
        </div>}
      </div>
      {printBb && <PrintBb data={printBb} onDone={() => setPrintBb(null)} />}

      <div className="panel" data-section="reorder">
        <strong>Danh mục cần đặt hàng</strong>
        <span className="muted"> · vật tư có tồn hiện tại thấp hơn tồn tối thiểu (khai báo ở Danh mục → Kho, vật tư); số lượng đề xuất = số lượng đặt tối ưu, chưa trừ phần đã đặt chưa nhận</span>
        <div className="scroll"><table className="grid">
          <thead><tr><th>Vật tư</th><th>ĐVT</th><th className="num">Tồn hiện tại</th><th className="num">Tồn tối thiểu</th><th className="num">Đã đặt chưa nhận</th><th className="num">Đề xuất đặt</th><th className="num">SL đặt</th><th className="num">Đơn giá (gợi ý theo đơn gần nhất)</th></tr></thead>
          <tbody>{reorder.map(r => {
            const p = pick[r.itemId]
            return <tr key={r.itemId}><td><input type="checkbox" aria-label={`Chọn ${r.code}`} checked={!!p} onChange={e => setPick(v => { const n = { ...v }; if (e.target.checked) { n[r.itemId] = { qty: formatMoney(r.suggestedQty), price: formatMoney(r.lastPrice) }; if (!orderSupplier && r.lastPartnerId) setOrderSupplier(r.lastPartnerId) } else delete n[r.itemId]; return n })} /> {r.code} – {r.name}</td><td>{r.unit}</td><td className="num" style={{ color: 'var(--danger)' }}>{formatMoney(r.onHand)}</td><td className="num">{formatMoney(r.minStock)}</td>
              <td className="num">{r.orders.length === 0 ? '0' : <>{formatMoney(r.onOrder)} {r.orders.map(o => <button key={o.orderId} className="link" title={`${o.status === 'Draft' ? 'Đơn nháp' : 'Đơn đã xác nhận'}, chưa nhận ${formatMoney(o.remaining)}`} onClick={() => navStore.go?.('orders', 'Purchase', { open: { type: 'order', id: o.orderId } })}>{o.number}</button>)}</>}</td><td className="num">{formatMoney(r.suggestedQty)}</td>
              <td className="num">{p ? <QtyInput aria-label={`Số lượng ${r.code}`} style={{ width: 90, textAlign: 'right' }} value={p.qty} onChange={e => setPick(v => ({ ...v, [r.itemId]: { ...p, qty: e.target.value } }))} /> : null}</td>
              <td className="num">{p ? <MoneyInput aria-label={`Đơn giá ${r.code}`} style={{ width: 110, textAlign: 'right' }} value={p.price} onChange={e => setPick(v => ({ ...v, [r.itemId]: { ...p, price: e.target.value } }))} /> : null}</td></tr>
          })}
            {reorder.length === 0 && <tr><td colSpan={8} className="muted">Không có vật tư nào dưới tồn tối thiểu (hoặc chưa khai báo tồn tối thiểu).</td></tr>}</tbody>
        </table></div>
        {Object.keys(pick).length > 0 && <div className="toolbar">
          <select aria-label="Nhà cung cấp đặt hàng" value={orderSupplier} onChange={e => setOrderSupplier(e.target.value)}>
            <option value="">— Chọn nhà cung cấp —</option>
            {suppliers.map(p => <option key={p.id} value={p.id} disabled={p.supplierStatus !== 'Approved'}>{p.code} – {p.name}{p.supplierStatus !== 'Approved' ? ` (${SUPPLIER_VI[p.supplierStatus]})` : ''}</option>)}
          </select>
          <button className="primary" disabled={busy || !orderSupplier} onClick={() => run(async () => {
            const lines = Object.entries(pick).map(([itemId, v]) => ({ itemId, quantity: parseMoney(v.qty), unitPrice: parseMoney(v.price || '0') }))
            if (lines.some(l => l.quantity == null || l.unitPrice == null)) throw new Error('Số lượng hoặc đơn giá không hợp lệ.')
            const o = await post<{ id: string; number: string }>('/cycles/procurement/reorder-list/create-order', { partnerId: orderSupplier, lines })
            setPick({}); setInfo({ text: `Đã tạo đơn mua nháp ${o.number}; ${who()} xác nhận ở màn Đơn hàng.`, links: [{ label: `Mở ${o.number}`, screen: 'orders', kind: 'Purchase', intent: { open: { type: 'order', id: o.id } } }] }); await load()
          })}>Tạo đơn mua nháp từ các dòng đã chọn</button></div>}
      </div>

      <div className="panel" data-section="suppliers">
        <strong>Nhà cung cấp: duyệt và xếp hạng uy tín</strong>
        <span className="muted"> · điểm = 60% tỷ lệ hàng đạt kiểm nghiệm + 40% giao đúng hạn (từ đầu năm); A ≥ 90, B ≥ 75, còn lại C</span>
        <label className="muted" style={{ display: 'block', margin: '6px 0' }}>
          <input type="checkbox" checked={policy} disabled={busy} onChange={e => act('Đã cập nhật chính sách duyệt nhà cung cấp.', () => put('/cycles/procurement/suppliers/policy', { require: e.target.checked }))} /> Nhà cung cấp mới phải được duyệt trước khi đặt hàng
        </label>
        <SmartFilter label="Nhà cung cấp" {...rated.bar} placeholder="Tìm mã, tên nhà cung cấp" selects={[{ key: 'status', label: 'Trạng thái', options: Object.entries(SUPPLIER_VI).map(([value, label]) => ({ value, label })) }, ...groupSelects(partnerGroups, null, 'Purchase').map(s => ({ ...s, key: 'group' }))]} />
        <div className="scroll"><table className="grid">
          <thead><tr><th>Nhà cung cấp</th><th>Trạng thái</th><th className="num">Phiếu nhập</th><th className="num">Giá trị nhập</th><th className="num">Đạt kiểm nghiệm</th><th className="num">Đúng hạn</th><th className="num">Điểm</th><th>Hạng</th><th></th></tr></thead>
          <tbody>{rated.shown.map(p => { const r = rating[p.id]; return <tr key={p.id}>
            <td>{p.code} – {p.name}</td>
            <td title={p.supplierStatusReason ?? ''} style={{ color: p.supplierStatus === 'Approved' ? undefined : 'var(--danger)' }}>{SUPPLIER_VI[p.supplierStatus]}</td>
            <td className="num">{r?.receipts ?? 0}</td><td className="num">{formatMoney(r?.purchaseAmount ?? '0')}</td>
            <td className="num">{r?.acceptRate != null ? `${formatMoney(String(r.acceptRate))}%` : '—'}</td><td className="num">{r?.onTimeRate != null ? `${formatMoney(String(r.onTimeRate))}%` : '—'}</td>
            <td className="num">{r?.score ?? '—'}</td><td>{r?.grade ?? '—'}</td>
            <td>{p.supplierStatus !== 'Approved' && <button disabled={busy} onClick={() => act(`Đã duyệt ${p.code}.`, () => put(`/cycles/procurement/suppliers/${p.id}/status`, { status: 'Approved' }))}>Duyệt</button>}
              {p.supplierStatus !== 'Blocked' && <button disabled={busy} onClick={async () => { const reason = await ask('Lý do chặn nhà cung cấp:'); if (reason) act(`Đã chặn ${p.code}.`, () => put(`/cycles/procurement/suppliers/${p.id}/status`, { status: 'Blocked', reason })) }}>Chặn</button>}
              {p.supplierStatus === 'Approved' && <button disabled={busy} onClick={async () => { const reason = await ask('Lý do đưa về chờ duyệt:'); if (reason) act(`Đã đưa ${p.code} về chờ duyệt.`, () => put(`/cycles/procurement/suppliers/${p.id}/status`, { status: 'Pending', reason })) }}>Chờ duyệt</button>}</td></tr> })}
            {rated.shown.length === 0 && <tr><td colSpan={9} className="muted">{rated.empty ?? 'Chưa có nhà cung cấp.'}</td></tr>}</tbody>
        </table></div>
      </div>

      <div className="panel" data-section="queue">
        <strong>Hàng chờ thanh toán theo ngày đáo hạn</strong>
        <span className="muted"> · hóa đơn mua đã ghi sổ còn nợ; hóa đơn ngoại tệ hiện cả nguyên tệ và giá trị ghi sổ, chi ở màn Ngoại tệ</span>
        <SmartFilter label="Chờ thanh toán" dateLabel="ngày đáo hạn" allDates {...due.bar} placeholder="Tìm số hóa đơn, nhà cung cấp; ví dụ >500tr" selects={groupSelects(partnerGroups, null, 'Purchase').map(s => ({ ...s, key: 'group' }))}
          chips={[{ key: 'overdue', label: 'Quá hạn', count: queue.filter(r => r.dueDate != null && r.dueDate < asOf).length }, { key: 'mismatch', label: 'Lệch đối chiếu', count: queue.filter(r => r.mismatchCount > 0).length }, { key: 'waiting', label: 'Chưa chấp nhận', count: queue.filter(r => r.stage === 'NOT_ACCEPTED').length }, { key: 'foreign', label: 'Ngoại tệ', count: queue.filter(r => r.currency).length }]} />
        <div className="scroll"><table className="grid">
          <thead><tr><th>Đáo hạn</th><th>Hóa đơn</th><th>Nhà cung cấp</th><th className="num">Còn nợ</th><th>Đối chiếu</th><th>Giai đoạn</th><th /></tr></thead>
          <tbody>{due.shown.map(r => {
            const overdue = r.dueDate != null && r.dueDate < asOf
            return (
              <tr key={r.invoiceId}>
                <td style={{ color: overdue ? 'var(--danger)' : undefined }}>{r.dueDate ? formatDate(r.dueDate) : '—'}{overdue ? ' (quá hạn)' : ''}</td>
                <td>{r.invoiceSeries}/{r.invoiceNo}<div className="muted">{r.number}</div></td><td>{r.partnerCode} – {r.partnerName}</td>
                <td className="num">{formatMoney(r.open)}{r.open !== r.total && <div className="muted">/ {formatMoney(r.total)}</div>}
                  {r.currency && <div className="muted">{formatMoney(r.openForeign ?? '0')} {r.currency}{more(r.openFunctionalPart) && ` + thuế ${formatMoney(r.openFunctionalPart)}`}</div>}</td>
                <td>{r.hasReceiptLink ? '✓ phiếu nhập' : <span className="muted">không gắn phiếu nhập</span>} · {r.fromOrder ? '✓ đơn mua' : <span className="muted">không theo đơn</span>}
                  <div title={(r.matchNotes ?? []).join('\n')} style={{ color: r.mismatchCount > 0 ? 'var(--danger)' : 'var(--ok)' }}>{r.mismatchCount > 0 ? `⚠ ${r.mismatchCount} chỗ lệch: ${(r.matchNotes ?? []).filter(n => n.includes('vượt') || n.includes('khác')).join(' ')}` : '✓ khớp khi đối chiếu'}</div></td>
                <td>{stageVi(r)}</td>
                <td><div style={{ display: 'flex', gap: 4, flexWrap: 'wrap', minWidth: 170 }}>
                  {r.stage === 'NOT_ACCEPTED' && <button className="primary" disabled={busy} onClick={async () => {
                    const answer = await askForm({ title: `Chấp nhận thanh toán ${r.invoiceSeries}/${r.invoiceNo}`, ok: 'Chấp nhận', note: r.currency ? 'Hóa đơn ngoại tệ: chấp nhận cả hóa đơn, trả từng phần ở màn Ngoại tệ.' : `Còn nợ ${formatMoney(r.open)}. Trả một phần thì sửa số tiền; phần còn lại chấp nhận tiếp sau khi lệnh chi của phần này đã hạch toán.`, fields: [
                      ...(r.currency ? [] : [{ key: 'amount', type: 'money' as const, label: 'Số tiền chấp nhận chi', initial: formatMoney(r.open), check: (v: string) => { const a = parseMoney(v); return !a || a === '0' || a.startsWith('-') ? 'Số tiền không hợp lệ.' : addMoney([r.open, `-${a}`]).startsWith('-') ? `Không vượt số còn nợ ${formatMoney(r.open)}.` : null } }]),
                      { key: 'note', label: 'Ghi chú (có thể để trống)', optional: true }] })
                    if (!answer) return
                    const note = answer.note.trim(), amount = r.currency ? null : parseMoney(answer.amount)
                    const url = `/cycles/procurement/invoices/${r.invoiceId}/accept-payment`
                    act(`Đã chấp nhận thanh toán ${r.invoiceSeries}/${r.invoiceNo}; chu trình thanh toán đã nhận bàn giao.`, async () => {
                      try { await post(url, { note, amount }) } catch (e) {
                        // Lệch khi đối chiếu: người có trách nhiệm có thể vẫn chấp nhận nhưng phải ghi lý do (được ghi nhật ký).
                        if (e instanceof ApiError && e.code === 'PAYMENT_MATCH_FAILED') {
                          const reason = await askText('Lý do vẫn chấp nhận thanh toán', '', { note: e.message })
                          if (!reason) throw new Error('Đã không chấp nhận: hóa đơn còn lệch khi đối chiếu.')
                          await post(url, { note: reason, acknowledgeMismatch: true, amount })
                        } else throw e
                      }
                    })
                  }}>Chấp nhận thanh toán</button>}
                  {payFrom(r)}{openVoucher(r)}
                  {r.acceptanceId && (r.stage === 'AWAITING_ORDER' || r.stage === 'ORDER_CREATED') && <button disabled={busy} onClick={async () => {
                    const reason = await ask('Lý do rút chấp nhận:')
                    if (reason) act('Đã rút chấp nhận.', () => post(`/cycles/procurement/acceptances/${r.acceptanceId}/cancel`, { reason }))
                  }}>Rút chấp nhận</button>}
                </div></td>
              </tr>)
          })}
            {due.shown.length === 0 && <tr><td colSpan={7} className="muted">{due.empty ?? 'Không có hóa đơn mua nào còn nợ.'}</td></tr>}</tbody>
        </table></div>
      </div>

      <div className="panel">
        <div className="toolbar">
          <strong>Hộp thư chu trình thanh toán</strong>
          <label>Tài khoản ngân hàng chi<AccountSelect accounts={accounts} value={bank} onChange={setBank} filter={a => a.cashKind === 'Bank'} ariaLabel="Tài khoản ngân hàng chi" /></label>
          <span className="muted">Công ty đã ánh xạ vai trò BANK_PAYMENT_DEFAULT thì lệnh được tạo tự động ngay khi chấp nhận. Duyệt, gửi ngân hàng, ghi nhận NH đã chi: màn Ngân hàng. Hóa đơn ngoại tệ không lập lệnh: bấm Chi theo loại tiền để lập chứng từ chi.</span>
        </div>
        <div className="scroll"><table className="grid">
          <thead><tr><th>Đáo hạn</th><th>Hóa đơn</th><th>Nhà cung cấp</th><th className="num">Số tiền</th><th>Giai đoạn</th><th>Lệnh</th><th /></tr></thead>
          <tbody>{inbox.map(r => (
            <tr key={r.acceptanceId}>
              <td>{r.dueDate ?? '—'}</td><td>{r.invoiceSeries}/{r.invoiceNo}{r.note && <div className="muted">{r.note}</div>}</td><td>{r.partnerName}</td>
              <td className="num">{formatMoney(r.amount)}{r.needsReview && <div style={{ color: 'var(--danger)' }}>Hóa đơn chỉ còn nợ {formatMoney(r.open)}. {r.stage === 'AWAITING_ORDER' ? 'Từ chối hoặc rút chấp nhận' : 'Hủy lệnh'} rồi chấp nhận lại.</div>}{r.currency && <div className="muted">còn {formatMoney(r.openForeign ?? '0')} {r.currency}</div>}</td><td>{stageVi(r)}</td><td>{r.paymentOrderId && r.paymentOrderNumber ? <button className="link" onClick={() => navStore.go?.('bank', undefined, { tab: 'orders', open: { type: 'paymentOrder', id: r.paymentOrderId! } })}>{r.paymentOrderNumber}</button> : openVoucher(r)}{r.stage === 'AWAITING_ORDER' && r.paymentOrderNumber && <div className="muted">đã hủy, chờ lập lệnh mới</div>}</td>
              <td><div style={{ display: 'flex', gap: 4, flexWrap: 'wrap', minWidth: 170 }}>
                {r.stage === 'AWAITING_ORDER' && <>
                  {r.currency ? (() => { const q = queue.find(x => x.invoiceId === r.invoiceId); return q && payFrom(q) })() : <button className="primary" disabled={busy || !bank} title={bank ? '' : 'Chọn tài khoản ngân hàng chi'} onClick={() => act((o: { id: string; number: string }) => ({ text: `Đã tạo lệnh thanh toán ${o.number} (Nháp); ${who()} duyệt ở màn Ngân hàng.`, links: [{ label: `Mở ${o.number}`, screen: 'bank', intent: { tab: 'orders', open: { type: 'paymentOrder', id: o.id } } }] }), () => post(`/cycles/payment/acceptances/${r.acceptanceId}/create-order`, { bankAccountId: bank }))}>Tạo lệnh</button>}
                  <button className="danger" disabled={busy} onClick={async () => {
                    const reason = await ask('Lý do từ chối (trả về Cung ứng):')
                    if (reason) act('Đã từ chối, trả về Cung ứng.', () => post(`/cycles/payment/acceptances/${r.acceptanceId}/reject`, { reason }))
                  }}>Từ chối</button></>}
              </div></td>
            </tr>))}
            {inbox.length === 0 && <tr><td colSpan={7} className="muted">Hộp thư trống.</td></tr>}</tbody>
        </table></div>
      </div>

      <PurchaseControlPanel />
    </>
  )
}

/** Số lượng thực nhận đạt từng dòng phiếu nhập (mặc định đạt toàn bộ). Lấy dòng từ phiếu kho. */
function InspectionLines({ receiptId, accepted, onChange }: { receiptId: string; accepted: Record<number, string>; onChange: (a: Record<number, string>) => void }) {
  const [lines, setLines] = useState<{ lineNo: number; itemId: string; quantity: string }[]>([])
  const [items, setItems] = useState<{ id: string; code: string; name: string; unit: string }[]>([])
  useEffect(() => {
    get<{ lines: { lineNo: number; itemId: string; quantity: string }[] }>(`/stock-documents/${receiptId}`).then(d => setLines(d.lines)).catch(() => setLines([]))
    get<{ id: string; code: string; name: string; unit: string }[]>('/items').then(setItems).catch(() => setItems([]))
  }, [receiptId])
  return (
    <table className="grid"><thead><tr><th>Vật tư</th><th className="num">Số lượng nhận</th><th className="num">Số lượng đạt</th><th className="num">Không đạt</th></tr></thead>
      <tbody>{lines.map(l => {
        const it = items.find(i => i.id === l.itemId)
        const v = accepted[l.lineNo] ?? formatMoney(l.quantity)
        const q = parseMoney(v)
        return <tr key={l.lineNo}><td>{it ? `${it.code} – ${it.name} (${it.unit})` : l.itemId}</td><td className="num">{formatMoney(l.quantity)}</td>
          <td><QtyInput className="num" aria-label={`Số lượng đạt dòng ${l.lineNo}`} value={v} onChange={e => onChange({ ...accepted, [l.lineNo]: e.target.value })} /></td>
          <td className="num" style={{ color: 'var(--danger)' }}>{q != null && q !== l.quantity ? formatMoney(addMoney([l.quantity, '-' + q])) : ''}</td></tr>
      })}</tbody></table>
  )
}

function PrintBb({ data, onDone }: { data: { r: ReceiptRow; bb: Inspection }; onDone: () => void }) {
  const { r, bb } = data
  return (
    <PrintJob onDone={onDone}>
      <div><b><PrintCompany /></b></div><h1>BIÊN BẢN KIỂM NGHIỆM</h1>
      <div className="center">Số: <b>{bb.number}</b> · Ngày {bb.inspectionDate.split('-').reverse().join('/')} · Phiếu nhập kho {r.stockNumber}</div>
      <p>Nhà cung cấp: <b>{r.partnerName}</b> · Người / ban kiểm nghiệm: {bb.inspector}</p>
      <table><thead><tr><th>STT</th><th>Vật tư</th><th>ĐVT</th><th>Số lượng nhận</th><th>Đạt</th><th>Không đạt</th><th>Ghi chú</th></tr></thead>
        <tbody>{bb.lines.map(l => <tr key={l.stockLineNo}><td className="center">{l.stockLineNo}</td><td>{l.itemName} ({l.itemCode})</td><td className="center">{l.unit}</td>
          <td className="num">{formatMoney(l.receivedQty)}</td><td className="num">{formatMoney(l.acceptedQty)}</td><td className="num">{l.rejectedQty === '0' ? '' : formatMoney(l.rejectedQty)}</td><td>{l.note}</td></tr>)}</tbody></table>
      <p>Kết luận: {bb.conclusion ?? '……………………………………………………………'}</p>
      <div className="signs"><div><b>Người nhận hàng</b><br /><i>(Ký, họ tên)</i></div><div><b>Thủ kho</b><br /><i>(Ký, họ tên)</i></div><div><b>Ban kiểm nghiệm</b><br /><i>(Ký, họ tên)</i></div></div>
      <div className="foot">Mẫu in nội bộ {PRODUCT_NAME} — chưa đối chiếu mẫu theo chế độ kế toán [CẦN XÁC MINH].</div>
    </PrintJob>
  )
}
