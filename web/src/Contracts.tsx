import { choices } from './active'
import { AcceptancePlanPanel } from './ContractServicePlan'
import { ContractProfit } from './ContractProfit'
import { Fragment, useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { get, post, put } from './api'
import { askForm, askText } from './ask'
import { ErrorBox, PartnerSelect, FlowStrip } from './common'
import { DraftTotalsLine } from './DraftTotalsLine'
import { enterMoves } from './enternav'
import { ItemSelect } from './ItemSelect'
import { draftTotals } from './linetotals'
import { MoneyInput } from './MoneyInput'
import { PasteLines } from './PasteLines'
import type { PasteColumn } from './pastetable'
import { useFormShortcuts } from './shortcuts'
import { confirmDiscard, useOpenGuard } from './unsaved'
import { useAction, useCatalog } from './hooks'
import { navStore } from './nav'
import { useOpenTarget, wantsNew } from './opentarget'
import { loadEveryPage } from './versionedPages'
import { useGroups } from './groupdata'
import { formatDate, formatMoney, parseMoney, parseSignedMoney, today } from './money'
import { SmartFilter } from './SmartFilter'
import { overlaps } from './filter'
import { useFilterState } from './filterstate'
import { matchesQuery } from './filter'
import { notPreparer } from './approval'
import { QtyInput } from './QtyInput'
import { blankContract, contractBody, contractFormOf, contractLineProblems, contractLineUsed as used, emptyContractLine as emptyLine, type ContractForm as FormState, type ContractLineDraft as LineDraft, type ContractMsDraft as MsDraft } from './contractform'
import { currencyScale, useCurrencies } from './currencies'

type Kind = 'Sales' | 'Purchase'
type CStatus = 'Draft' | 'PendingApproval' | 'Active' | 'Completed' | 'Cancelled'
interface Row { id: string; code: string; name: string; kind: Kind; category: 'Quantity' | 'Value' | 'Standard'; partnerId: string; partnerCode: string; partnerName: string; currency: string; effectiveDate: string; expirationDate: string; totalAmount: string; orderedAmount: string; percentDone: string | null; status: CStatus; expired: boolean; daysToExpire: number; version: number; maxLinePercent?: string | null }
interface LineV { id: string; lineNo: number; itemId: string; itemCode: string; itemName: string; unit: string; committedQty: string; unitPrice: string; discountRate: string; taxRate: string; netPrice: string; committedAmount: string; orderedQty: string; orderedAmount: string; remainingQty: string; percentDone: string | null; notes: string | null; draftQty?: string; confirmedQty?: string; deliveredQty?: string; invoicedQty?: string }
interface MsV { id: string; name: string; percentage: string | null; dueAmount: string; dueDate: string; paidAmount: string; paymentStatus: 'PENDING' | 'PARTIAL' | 'PAID' | 'OVERDUE'; lastPaidDate: string | null; payments?: PayV[] | null }
interface PayV { id: string; amount: string; paidDate: string; note: string | null; legacy: boolean; recordedAt: string; recordedBy: string; cancelledAt?: string | null; cancelledBy?: string | null; cancelReason?: string | null; voucherId?: string | null; voucherNumber?: string | null; voucherReversed?: boolean }
const PAGE = 200
interface ContractPage { items: Row[]; total: number; hasMore: boolean }
interface View { header: Row; paymentTerms: string | null; signedDate: string | null; exchangeRate: string; taxAmount: string; statusReason: string | null; lines: LineV[]; milestones: MsV[]
  amendments: { id: string; code: string; amendmentDate: string; summary: string; valueChange: string; newExpirationDate: string | null }[]
  documents: { id: string; fileName: string; filePath: string; fileType: string | null; uploadedAt: string }[]
  orders: { orderId: string; number: string; orderDate: string; status: string; amount: string }[] }
interface CloseCheck { contractId: string; code: string; items: { kind: string; message: string; orderId: string | null; invoiceId: string | null; amount: string | null }[] }
interface Variance { contractId: string; contractCode: string; itemCode: string; itemName: string; contractPrice: string; orderedQty: string; averagePrice: string; minPrice: string; maxPrice: string; variancePercent: string }
interface Sched { contractId: string; contractCode: string; kind: Kind; partnerName: string; milestoneId: string; name: string; dueDate: string; dueAmount: string; paidAmount: string; remaining: string; paymentStatus: string }
interface Alert { contractId: string; contractCode: string; kind: string; message: string }
interface ItemRef { id: string; code: string; name: string; unit: string; isService?: boolean }

const STATUS_VI: Record<CStatus, string> = { Draft: 'Nháp', PendingApproval: 'Chờ duyệt', Active: 'Hiệu lực', Completed: 'Đã thanh lý', Cancelled: 'Đã hủy' }
const CATEGORY_VI = { Quantity: 'Khung số lượng', Value: 'Khung giá trị', Standard: 'Tiêu chuẩn' } as const
const ORDER_VI: Record<string, string> = { Draft: 'Nháp', Confirmed: 'Đã xác nhận', Closed: 'Đã đóng', Cancelled: 'Đã hủy' }
const PAY_VI = { PENDING: 'Chưa đến hạn', PARTIAL: 'Đã trả một phần', PAID: 'Đã thanh toán', OVERDUE: 'Quá hạn' } as const

const blankForm = (): FormState => blankContract(today())

/** Quản lý hợp đồng mua bán (tệp phân tích quản lý hợp đồng): dự thảo → duyệt → hiệu lực → đơn kế thừa trừ lùi → phụ lục → thanh lý; mốc thanh toán; báo cáo, cảnh báo. */
export function ContractsView() {
  const { partners } = useCatalog()
  const currencies = useCurrencies()
  const [kind] = useState<Kind>(() => navStore.kind ?? 'Sales')   // chiều do phân hệ đang mở quyết định
  const [rows, setRows] = useState<Row[]>([])
  const [alerts, setAlerts] = useState<Alert[]>([])
  const [variance, setVariance] = useState<Variance[]>([])
  const [sched, setSched] = useState<Sched[]>([])
  const [items, setItems] = useState<ItemRef[]>([])
  const [view, setView] = useState<View | null>(null)
  const [form, setForm] = useState<FormState | null>(() => (wantsNew() ? blankForm() : null))
  const [amend, setAmend] = useState<{ summary: string; value: string; expiry: string; qty: Record<string, string> } | null>(null)
  const formDirty = useOpenGuard(form, form ? form.id ?? 'new' : null), amendDirty = useOpenGuard(amend, amend ? view?.header.id ?? '' : null)
  const [f, pf, cf] = useFilterState('contracts')
  const partnerGroups = useGroups('Partner')
  const [info, setInfo] = useState('')
  const { busy, error, run, setError } = useAction()
  const load = useCallback(() => run(async () => {
    setRows(await loadEveryPage((skip, take) => get<ContractPage>(`/contracts/page?kind=${kind}&skip=${skip}&take=${take}`), r => r.id, { size: PAGE }))   // bộ lọc và các con số tính trên mọi hợp đồng, không chỉ trang đầu
    setAlerts(await get<Alert[]>(`/contracts/alerts?kind=${kind}`))
    setVariance(await get<Variance[]>(`/contracts/reports/price-variance?kind=${kind}`))
    setSched(await get<Sched[]>(`/contracts/reports/milestones?kind=${kind}`))
  }), [run, kind])
  useEffect(() => { load() }, [load])
  useEffect(() => { run(async () => setItems(await get<ItemRef[]>('/items'))) }, [run])
  /** Mở hợp đồng khác thì phụ lục đang soạn của hợp đồng trước không còn đúng chỗ: hỏi rồi mới bỏ. */
  const open = async (id: string) => {
    if (id !== view?.header.id) { if (!await confirmDiscard(amendDirty)) return; setAmend(null) }
    run(async () => setView(await get<View>(`/contracts/${id}`)))
  }
  const openId = useOpenTarget('contract')
  useEffect(() => { if (openId) run(async () => setView(await get<View>(`/contracts/${openId}`))) }, [openId, run])
  const act = (msg: string, fn: () => Promise<unknown>) => run(async () => { await fn(); setInfo(msg); await load(); if (view) setView(await get<View>(`/contracts/${view.header.id}`)) })
  const ask = (q: string) => askText(q)
  const mine = partners.filter(p => (kind === 'Sales' ? p.isCustomer : p.isSupplier))
  const blank = () => setForm(blankForm())
  const closeForm = async () => { if (await confirmDiscard(formDirty)) setForm(null) }

  const save = () => {
    if (!form) return
    const r = contractBody(form, kind)
    if ('error' in r) { setError(new Error(r.error)); return }
    act(form.id ? 'Đã lưu hợp đồng (phiên bản mới).' : 'Đã lập hợp đồng nháp.', async () => { if (form.id) await put(`/contracts/${form.id}${form.version ? `?version=${form.version}` : ''}`, r.body); else await post('/contracts', r.body); setForm(null) })
  }
  const edit = (v: View) => setForm(contractFormOf(v))
  const setLine = (i: number, p: Partial<LineDraft>) => form && setForm({ ...form, lines: form.lines.map((l, k) => k === i ? { ...l, ...p } : l) })
  const setMs = (i: number, p: Partial<MsDraft>) => form && setForm({ ...form, ms: form.ms.map((m, k) => k === i ? { ...m, ...p } : m) })
  const addLine = () => setForm(f => f && { ...f, lines: [...f.lines, emptyLine()] })
  useFormShortcuts({ save, addLine, close: closeForm, busy, off: !form })
  const undo = useRef<LineDraft[]>([])
  const pasteColumns = useMemo<PasteColumn[]>(() => [
    { key: 'item', label: 'Mã vật tư', aliases: ['ma hang', 'vat tu', 'ma'], kind: 'code', codes: items, unique: true }, { key: 'qty', label: 'Số lượng', aliases: ['sl', 'so luong cam ket'], kind: 'quantity' }, { key: 'price', label: 'Đơn giá', aliases: ['gia'], kind: 'money' },
    { key: 'discount', label: 'Chiết khấu %', aliases: ['chiet khau', 'ck', 'ck %'], kind: 'rate' }, { key: 'tax', label: 'Thuế %', aliases: ['thue suat', 'thue', 'vat'], kind: 'rate' }], [items])
  const totals = form && draftTotals(form.lines.filter(used).map(l => ({ quantity: parseMoney(l.qty), price: parseMoney(l.price), discount: l.discount.trim() ? parseMoney(l.discount) : '0', tax: l.tax.trim() ? parseMoney(l.tax) : '0', unit: items.find(i => i.id === l.itemId)?.unit })), currencyScale(currencies, form.currency))
  // Dòng có dữ liệu (kể cả chỉ thuế, chiết khấu, ghi chú) mà chưa chọn vật tư: đánh dấu ô vật tư của đúng dòng.
  const noItemRows = new Set(form ? contractLineProblems(form.lines).filter(p => p.field === 'item').map(p => p.row) : [])
  const h = view?.header
  const chipTests: Record<string, (r: Row) => boolean> = {
    expiring: r => r.status === 'Active' && !r.expired && r.daysToExpire <= 60, expired: r => r.expired, nearLimit: r => r.status === 'Active' && Number(r.maxLinePercent ?? r.percentDone ?? 0) >= 90, pending: r => r.status === 'PendingApproval' }
  // Số trên nút lọc nhanh đếm trong các dòng đang thỏa điều kiện khác, nên bấm vào là thấy đúng bấy nhiêu dòng.
  const others = rows.filter(r => overlaps(f, r.effectiveDate, r.expirationDate) && (!f.sel.status || (f.sel.status === 'Expired' ? r.expired : r.status === f.sel.status && !r.expired))
    && matchesQuery(`${r.code} ${r.name} ${r.partnerCode} ${r.partnerName}`, r.totalAmount, f.q)
    && (!f.sel.group || partnerGroups.inGroup(r.partnerId, f.sel.group)))
  const shownRows = others.filter(r => !f.chip || chipTests[f.chip]?.(r))

  return (
    <>
      <div className="toolbar">
        <h2>{kind === 'Sales' ? 'Hợp đồng bán' : 'Hợp đồng mua'}</h2>
        <button onClick={async () => { if (await confirmDiscard(formDirty)) blank() }}>+ Lập hợp đồng</button>
      </div>
      <FlowStrip steps={[
        { label: 'Dự thảo hợp đồng', journal: false, count: `${rows.filter(r => r.status === 'Draft').length} hợp đồng nháp` },
        { label: `Duyệt (${notPreparer()})`, journal: false, count: `${rows.filter(r => r.status === 'PendingApproval').length} chờ duyệt` },
        { label: 'Hiệu lực: đơn kế thừa trừ lùi số lượng / giá trị', journal: false, screen: 'orders', count: `${rows.filter(r => r.status === 'Active').length} đang hiệu lực` },
        { label: 'Phụ lục, mốc thanh toán', journal: false, count: `${alerts.length} cảnh báo` },
        { label: 'Thanh lý', journal: false, count: `${rows.filter(r => r.status === 'Completed').length} đã thanh lý` },
      ]} />
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok">{info}</div>}
      {alerts.length > 0 && <section className="panel" aria-label="Cảnh báo hợp đồng"><h3>Cảnh báo</h3><ul>{alerts.map((a, i) => <li key={i}><button className="link" onClick={() => open(a.contractId)}>{a.message}</button></li>)}</ul></section>}

      {form && <section className="panel" aria-label="Soạn hợp đồng" onKeyDown={enterMoves}>
        <h3>{form.id ? 'Sửa dự thảo hợp đồng' : `Dự thảo hợp đồng ${kind === 'Sales' ? 'bán' : 'mua'}`}</h3>
        <div className="form-row">
          <label>Tên hợp đồng<input aria-label="Tên hợp đồng" value={form.name} onChange={e => setForm({ ...form, name: e.target.value })} size={36} /></label>
          <label>{kind === 'Sales' ? 'Khách hàng' : 'Nhà cung cấp'}<PartnerSelect partners={mine} value={form.partnerId} onChange={v => setForm({ ...form, partnerId: v })} /></label>
          <label>Loại<select aria-label="Loại hợp đồng" value={form.category} onChange={e => setForm({ ...form, category: e.target.value as FormState['category'] })}>{(Object.keys(CATEGORY_VI) as (keyof typeof CATEGORY_VI)[]).map(k => <option key={k} value={k}>{CATEGORY_VI[k]}</option>)}</select></label>
          <label>Hiệu lực từ<input type="date" value={form.effective} onChange={e => setForm({ ...form, effective: e.target.value })} /></label>
          <label>Hết hạn<input type="date" aria-label="Ngày hết hạn" value={form.expiration} onChange={e => setForm({ ...form, expiration: e.target.value })} /></label>
          <label>Ngày ký<input type="date" aria-label="Ngày ký hợp đồng" value={form.signed} onChange={e => setForm({ ...form, signed: e.target.value })} /></label>
          <label>Loại tiền<select aria-label="Loại tiền hợp đồng" value={form.currency} onChange={e => setForm({ ...form, currency: e.target.value, rate: e.target.value === 'VND' ? '' : form.rate })}>
            {!currencies.some(c => c.code === form.currency) && <option value={form.currency}>{form.currency}</option>}{currencies.map(c => <option key={c.code} value={c.code}>{c.code}</option>)}</select></label>
          {form.currency !== 'VND' && <label>Tỷ giá<QtyInput className="num" aria-label="Tỷ giá hợp đồng" value={form.rate} onChange={e => setForm({ ...form, rate: e.target.value })} size={9} /></label>}
          <label title="Tiền thuế ghi trên hợp đồng (nếu có); để trống là 0">Tiền thuế<MoneyInput aria-label="Tiền thuế hợp đồng" value={form.taxAmount} onChange={e => setForm({ ...form, taxAmount: e.target.value })} size={12} /></label>
          {form.category === 'Value' && <label>Tổng giá trị (hạn mức)<MoneyInput aria-label="Tổng giá trị hợp đồng" value={form.total} onChange={e => setForm({ ...form, total: e.target.value })} /></label>}
          <label style={{ flex: 1, minWidth: 220 }}>Điều khoản thanh toán<input value={form.terms} onChange={e => setForm({ ...form, terms: e.target.value })} /></label>
        </div>
        <div className="scroll"><table className="grid"><thead><tr><th>Vật tư, hàng hóa cam kết</th><th className="num">Số lượng cam kết</th><th className="num">Đơn giá</th><th className="num">Chiết khấu %</th><th className="num">Thuế %</th><th /></tr></thead>
          <tbody>{form.lines.map((l, i) => <tr key={i}>
            <td data-invalid={noItemRows.has(i + 1) || undefined} style={noItemRows.has(i + 1) ? { outline: '2px solid var(--danger)', outlineOffset: -2 } : undefined} title={noItemRows.has(i + 1) ? 'Dòng có số liệu nhưng chưa chọn vật tư' : undefined}><ItemSelect ariaLabel={`Vật tư HĐ ${i + 1}`} items={choices(items, l.itemId)} value={l.itemId} onChange={itemId => setLine(i, { itemId })} /></td>
            <td><QtyInput className="num" aria-label={`Số lượng HĐ ${i + 1}`} value={l.qty} onChange={e => setLine(i, { qty: e.target.value })} size={9} /></td>
            <td><MoneyInput aria-label={`Đơn giá HĐ ${i + 1}`} value={l.price} onChange={e => setLine(i, { price: e.target.value })} size={11} /></td>
            <td><QtyInput className="num" aria-label={`Chiết khấu HĐ ${i + 1}`} value={l.discount} onChange={e => setLine(i, { discount: e.target.value })} size={4} /></td>
            <td><QtyInput className="num" aria-label={`Thuế suất HĐ ${i + 1}`} value={l.tax} onChange={e => setLine(i, { tax: e.target.value })} size={4} /></td>
            <td><button onClick={() => setForm({ ...form, lines: form.lines.filter((_, k) => k !== i) })}>Bỏ</button></td></tr>)}</tbody></table></div>
        <button style={{ marginTop: 8 }} title="Phím tắt Insert" onClick={addLine}>+ Thêm dòng</button>
        <PasteLines key={form.id ?? 'new'} columns={pasteColumns} disabled={busy} onUndo={() => setForm({ ...form, lines: undo.current })} onAdd={rows => { undo.current = form.lines
          setForm({ ...form, lines: [...form.lines.filter(used), ...rows.map(r => ({ itemId: r.cells.item.value, qty: r.cells.qty.value, price: r.cells.price.value, discount: r.cells.discount.value, tax: r.cells.tax.value }))] }) }} />
        {totals && <DraftTotalsLine totals={totals} />}
        <table className="grid" style={{ marginTop: 8 }}><thead><tr><th>Mốc thanh toán / tạm ứng / nghiệm thu</th><th className="num">Số tiền</th><th>Hạn</th><th /></tr></thead>
          <tbody>{form.ms.map((m, i) => <tr key={i}><td><input aria-label={`Tên mốc ${i + 1}`} value={m.name} onChange={e => setMs(i, { name: e.target.value })} size={30} /></td>
            <td><MoneyInput aria-label={`Số tiền mốc ${i + 1}`} value={m.amount} onChange={e => setMs(i, { amount: e.target.value })} size={14} /></td>
            <td><input type="date" value={m.date} onChange={e => setMs(i, { date: e.target.value })} /></td>
            <td><button onClick={() => setForm({ ...form, ms: form.ms.filter((_, k) => k !== i) })}>Bỏ</button></td></tr>)}</tbody></table>
        <div className="toolbar"><button onClick={() => setForm({ ...form, ms: [...form.ms, { name: '', amount: '', date: today() }] })}>+ Thêm mốc</button>
          <button className="primary" disabled={busy || !form.name.trim() || !form.partnerId || !form.expiration} onClick={save}>{form.id ? 'Lưu dự thảo' : 'Lập hợp đồng'}</button>
          <button disabled={busy} onClick={closeForm}>Đóng</button></div>
      </section>}

      <section className="panel">
        <SmartFilter label="Hợp đồng" dateLabel="thời gian hiệu lực hợp đồng giao với khoảng ngày" state={f} patch={pf} clear={cf} shown={shownRows.length} total={rows.length} placeholder="Tìm mã, tên, đối tác; ví dụ: khach hang a >1ty"
          selects={[{ key: 'status', label: 'Trạng thái', options: [...(Object.keys(STATUS_VI) as CStatus[]).map(k => ({ value: k, label: STATUS_VI[k] })), { value: 'Expired', label: 'Hết hạn, chưa thanh lý' }] }, ...(partnerGroups.options.length ? [{ key: 'group', label: 'Nhóm đối tác', options: partnerGroups.options }] : [])]}
          chips={[{ key: 'expiring', label: 'Sắp hết hạn (≤ 60 ngày)', count: others.filter(chipTests.expiring).length }, { key: 'expired', label: 'Đã hết hạn', count: others.filter(chipTests.expired).length },
            { key: 'nearLimit', label: 'Dùng ≥ 90% hạn mức', count: others.filter(chipTests.nearLimit).length }, { key: 'pending', label: 'Chờ duyệt', count: others.filter(chipTests.pending).length }]} />
        <div className="scroll"><table className="grid"><thead><tr><th>Mã</th><th>Tên</th><th>Đối tác</th><th>Loại</th><th>Hiệu lực</th><th className="num">Giá trị</th><th className="num">Đã đặt</th><th className="num">% thực hiện</th><th>Trạng thái</th></tr></thead>
          <tbody>{shownRows.map(r => <tr key={r.id}><td><button className="link" onClick={() => open(r.id)}>{r.code}</button></td><td>{r.name}</td><td>{r.partnerCode} – {r.partnerName}</td><td>{CATEGORY_VI[r.category]}</td>
            <td>{formatDate(r.effectiveDate)} → {formatDate(r.expirationDate)}</td><td className="num">{formatMoney(r.totalAmount)}</td><td className="num">{formatMoney(r.orderedAmount)}</td><td className="num">{r.percentDone != null ? formatMoney(r.percentDone) : r.maxLinePercent != null ? <span title="Các dòng khác đơn vị tính nên không cộng chung; số này là dòng dùng nhiều nhất">dòng cao nhất {formatMoney(r.maxLinePercent)}</span> : ''}</td>
            <td>{r.expired ? 'Hết hạn, chưa thanh lý' : STATUS_VI[r.status]}{r.version > 1 ? ` · v${r.version}` : ''}</td></tr>)}
            {shownRows.length === 0 && <tr><td colSpan={9} className="muted">{rows.length === 0 ? 'Chưa có hợp đồng.' : <>Không có hợp đồng khớp bộ lọc. <button type="button" onClick={() => pf({ from: '', to: '' })}>Xem tất cả ngày</button></>}</td></tr>}</tbody></table></div>
      </section>

      {view && h && <section className="panel" aria-label="Chi tiết hợp đồng">
        <div className="toolbar"><h3>{h.code} – {h.name}</h3><button onClick={async () => { if (await confirmDiscard(amendDirty)) { setAmend(null); setView(null) } }}>Đóng</button></div>
        <p>{h.partnerCode} – {h.partnerName} · {CATEGORY_VI[h.category]} · {formatDate(h.effectiveDate)} → {formatDate(h.expirationDate)}{h.daysToExpire >= 0 && h.status === 'Active' ? ` (còn ${h.daysToExpire} ngày)` : ''} · {STATUS_VI[h.status]}{view.statusReason ? ` — ${view.statusReason}` : ''}</p>
        <p className="muted">Loại tiền {h.currency}{h.currency !== 'VND' ? `, tỷ giá ${formatMoney(view.exchangeRate)}` : ''} · {view.signedDate ? `ký ngày ${formatDate(view.signedDate)}` : 'chưa ghi ngày ký'} · tiền thuế {formatMoney(view.taxAmount)}</p>
        {view.paymentTerms && <p className="muted">Thanh toán: {view.paymentTerms}</p>}
        <div className="toolbar">
          {h.status === 'Draft' && <><button disabled={busy} onClick={async () => { if (await confirmDiscard(formDirty)) edit(view) }}>Sửa dự thảo</button><button className="primary" disabled={busy} onClick={() => act(`Đã gửi duyệt ${h.code}.`, () => post(`/contracts/${h.id}/submit?version=${h.version}`))}>Gửi duyệt</button></>}
          {h.status === 'PendingApproval' && <><button className="primary" disabled={busy} onClick={() => act(`Đã duyệt ${h.code}.`, () => post(`/contracts/${h.id}/decide?version=${h.version}`, { approve: true, note: null }))}>Duyệt</button>
            <button disabled={busy} onClick={async () => { const note = await ask('Lý do từ chối:'); if (note) act(`Đã trả ${h.code} về nháp.`, () => post(`/contracts/${h.id}/decide?version=${h.version}`, { approve: false, note })) }}>Từ chối</button></>}
          {h.status === 'Active' && !h.expired && <button className="primary" disabled={busy} onClick={() => navStore.go?.('orders', kind, { from: { type: 'contract', id: h.id } })}>Lập đơn hàng</button>}
          {h.status === 'Active' && <><button disabled={busy} onClick={async () => { if (await confirmDiscard(amendDirty)) setAmend({ summary: '', value: '', expiry: '', qty: {} }) }}>Lập phụ lục</button>
            <button disabled={busy} onClick={async () => {
              // Mục 41: xem bảng tồn đọng trước; còn việc dở thì cần quyền duyệt và lý do, thanh lý không xóa công nợ hay đóng đơn.
              let check: CloseCheck
              try { check = await get<CloseCheck>(`/contracts/${h.id}/close-check`) } catch (e) { setError(e as Error); return }
              const r = await askForm({ title: `Thanh lý hợp đồng ${h.code}`, ok: 'Thanh lý', danger: check.items.length > 0,
                note: check.items.length === 0 ? 'Không còn đơn mở, hàng chưa giao nhận, chưa lập hóa đơn, công nợ hay mốc chưa thanh toán.'
                  : `Còn ${check.items.length} việc chưa xong:\n${check.items.slice(0, 12).map(i => `- ${i.message}`).join('\n')}${check.items.length > 12 ? `\n- … và ${check.items.length - 12} việc khác` : ''}\nThanh lý khi còn việc dở cần người có quyền duyệt và ghi lý do. Công nợ còn lại vẫn phải thu, phải trả; đơn mở vẫn mở.`,
                fields: [{ key: 'note', label: check.items.length === 0 ? 'Ghi chú thanh lý (đã thực hiện đủ / hết hiệu lực)' : 'Lý do thanh lý khi còn việc dở', optional: check.items.length === 0 }] })
              if (r) act(`Đã thanh lý ${h.code}.`, () => post(`/contracts/${h.id}/complete?version=${h.version}`, { note: r.note }))
            }}>Thanh lý, đóng</button></>}
          {['Draft', 'PendingApproval', 'Active'].includes(h.status) && <button disabled={busy} onClick={async () => { const reason = await ask('Lý do hủy hợp đồng:'); if (reason) act(`Đã hủy ${h.code}.`, () => post(`/contracts/${h.id}/cancel?version=${h.version}`, { reason })) }}>Hủy</button>}
          <button disabled={busy} onClick={async () => { const n = await ask('Tên tệp (VD: HD-da-ky.pdf):'); const pth = n && await ask('Đường dẫn lưu trữ tệp:'); if (n && pth) act('Đã đính kèm tài liệu.', () => post(`/contracts/${h.id}/documents`, { fileName: n, filePath: pth, fileType: n.split('.').pop() })) }}>Đính kèm tài liệu</button>
        </div>
        {amend && <div className="form-row"><strong>Phụ lục</strong>
          <label>Nội dung<input aria-label="Nội dung phụ lục" value={amend.summary} onChange={e => setAmend({ ...amend, summary: e.target.value })} size={34} /></label>
          <label>Tăng / giảm giá trị (giảm: gõ dấu trừ)<MoneyInput signed aria-label="Giá trị phụ lục" value={amend.value} onChange={e => setAmend({ ...amend, value: e.target.value })} /></label>
          <label>Gia hạn đến<input type="date" value={amend.expiry} onChange={e => setAmend({ ...amend, expiry: e.target.value })} /></label>
          {view.lines.map(l => <label key={l.id}>Thêm/bớt SL {l.itemCode} (bớt: dấu trừ)<QtyInput className="num" aria-label={`Thay đổi số lượng ${l.itemCode}`} value={amend.qty[l.itemId] ?? ''} onChange={e => setAmend({ ...amend, qty: { ...amend.qty, [l.itemId]: e.target.value } })} size={8} /></label>)}
          <button className="primary" disabled={busy || !amend.summary.trim()} onClick={() => {
            const value = amend.value.trim() ? parseSignedMoney(amend.value) : '0'
            const changes = Object.entries(amend.qty).filter(([, v]) => v.trim()).map(([itemId, v]) => ({ itemId, qtyDelta: parseSignedMoney(v) }))
            if (value == null || changes.some(c => c.qtyDelta == null)) { setError(new Error('Có ô số không hợp lệ.')); return }
            act('Đã lập phụ lục.', async () => { await post(`/contracts/${h.id}/amend`, { date: today(), summary: amend.summary, valueChange: value, newExpirationDate: amend.expiry || null, lineChanges: changes }); setAmend(null) })
          }}>Lưu phụ lục</button><button onClick={async () => { if (await confirmDiscard(amendDirty)) setAmend(null) }}>Đóng</button></div>}
        <h4>Hàng hóa cam kết và thực hiện (trừ lùi)</h4>
        {view.lines.length > 0 && <p className="muted">Đã đặt gồm cả đơn nháp, vì đơn nháp đã giữ chỗ trong số lượng cam kết. Tỷ lệ tính theo từng dòng; các dòng khác đơn vị tính thì không cộng chung.</p>}
        <div className="scroll"><table className="grid"><thead><tr><th>Vật tư</th><th className="num">Cam kết</th><th className="num">Đơn giá</th><th className="num">CK %</th><th className="num">Giá sau CK</th><th className="num">Đã đặt</th><th className="num">Trong đó nháp</th><th className="num">Đã xác nhận</th><th className="num">{kind === 'Sales' ? 'Đã giao' : 'Đã nhận'}</th><th className="num">Đã lập hóa đơn</th><th className="num">Còn lại</th><th className="num">%</th><th className="num">Giá trị cam kết</th></tr></thead>
          <tbody>{view.lines.map(l => <tr key={l.id}><td>{l.itemCode} – {l.itemName}</td><td className="num">{formatMoney(l.committedQty)} {l.unit}</td><td className="num">{formatMoney(l.unitPrice)}</td><td className="num">{formatMoney(l.discountRate)}</td><td className="num">{formatMoney(l.netPrice)}</td>
            <td className="num">{formatMoney(l.orderedQty)}</td><td className="num">{formatMoney(l.draftQty ?? '0')}</td><td className="num">{formatMoney(l.confirmedQty ?? '0')}</td><td className="num">{formatMoney(l.deliveredQty ?? '0')}</td><td className="num">{formatMoney(l.invoicedQty ?? '0')}</td><td className="num">{formatMoney(l.remainingQty)}</td><td className="num">{formatMoney(l.percentDone)}</td><td className="num">{formatMoney(l.committedAmount)}</td></tr>)}
            {view.lines.length === 0 && <tr><td colSpan={13} className="muted">Hợp đồng khung giá trị: hạn mức {formatMoney(h.totalAmount)}, đã đặt {formatMoney(h.orderedAmount)}.</td></tr>}</tbody></table></div>
        <h4>Mốc thanh toán</h4>
        <div className="scroll"><table className="grid"><thead><tr><th>Mốc</th><th>Hạn</th><th className="num">Phải thanh toán</th><th className="num">Đã thanh toán</th><th>Trả gần nhất</th><th>Tình trạng</th><th /></tr></thead>
          <tbody>{view.milestones.map(m => <Fragment key={m.id}><tr><td>{m.name}</td><td>{formatDate(m.dueDate)}</td><td className="num">{formatMoney(m.dueAmount)}</td><td className="num">{formatMoney(m.paidAmount)}</td><td>{m.lastPaidDate ? formatDate(m.lastPaidDate) : ''}</td><td>{PAY_VI[m.paymentStatus]}</td>
            <td>{['Active', 'Completed'].includes(h.status) && m.paymentStatus !== 'PAID' && <button disabled={busy} onClick={async () => {
              const r = await askForm({ title: `Ghi nhận thanh toán: ${m.name}`, ok: 'Ghi nhận', note: 'Nhập số chứng từ thu, chi đã ghi sổ: số tiền và ngày lấy từ chứng từ, lần này là đã xác minh. Để trống số chứng từ thì nhập tay số tiền và ngày, lần này là chưa xác minh.',
                fields: [{ key: 'voucher', label: 'Số chứng từ thu, chi đã ghi sổ', optional: true },
                  { key: 'amount', label: 'Số tiền đợt này (để trống thì lấy phần còn lại của chứng từ)', type: 'money', optional: true, check: v => { if (!v.trim()) return null; const a = parseMoney(v); return a && a !== '0' ? null : 'Nhập số tiền lớn hơn 0.' } },
                  { key: 'date', label: 'Ngày thanh toán (khi nhập tay)', type: 'date', initial: today() }, { key: 'note', label: 'Ghi chú (khi nhập tay)', optional: true }] })
              if (!r) return
              const amt = r.amount.trim() ? parseMoney(r.amount) : null
              if (r.voucher.trim()) act('Đã ghi nhận thanh toán từ chứng từ.', () => post(`/contracts/${h.id}/milestones/${m.id}/pay-from-voucher`, { voucherNumber: r.voucher.trim(), amount: amt }))
              else if (amt) act('Đã ghi nhận thanh toán (chưa xác minh).', () => post(`/contracts/${h.id}/milestones/${m.id}/pay`, { amount: amt, date: r.date, note: r.note.trim() || null }))
              else setError('Nhập số chứng từ, hoặc nhập số tiền khi ghi tay.') }}>Ghi nhận thanh toán</button>}</td></tr>
            {(m.payments ?? []).map(p => <tr key={p.id} className={p.cancelledAt ? 'muted' : ''}><td style={{ paddingLeft: 24 }}>{p.legacy ? 'Số cộng dồn trước đây' : 'Lần thanh toán'}{p.voucherNumber ? `: chứng từ ${p.voucherNumber}` : p.note ? `: ${p.note}` : ''}{p.voucherReversed ? ' (chứng từ đã đảo, không tính)' : p.voucherId ? '' : ' (chưa xác minh)'}</td><td>{formatDate(p.paidDate)}</td><td /><td className="num">{p.cancelledAt ? <s>{formatMoney(p.amount)}</s> : formatMoney(p.amount)}</td>
              <td colSpan={2} style={{ whiteSpace: 'normal' }}>{p.recordedBy}{p.cancelledAt && <div>Đã hủy{p.cancelledBy ? ` bởi ${p.cancelledBy}` : ''}: {p.cancelReason}</div>}</td>
              <td>{!p.cancelledAt && ['Active', 'Completed'].includes(h.status) && <button disabled={busy} aria-label={`Hủy lần thanh toán ${formatDate(p.paidDate)} ${formatMoney(p.amount)}`} onClick={async () => {
                const why = await askText('Lý do hủy lần thanh toán này', '', { note: `Hủy ${formatMoney(p.amount)} ngày ${formatDate(p.paidDate)}. Lần này vẫn được giữ lại để xem, không còn tính vào số đã thanh toán; không đụng bút toán.` })
                if (why) act('Đã hủy lần thanh toán.', () => post(`/contracts/${h.id}/milestone-payments/${p.id}/cancel`, { reason: why })) }}>Hủy</button>}</td></tr>)}</Fragment>)}
            {view.milestones.length === 0 && <tr><td colSpan={7} className="muted">Chưa khai mốc thanh toán.</td></tr>}</tbody></table></div>
        {view.lines.some(l => items.find(i => i.id === l.itemId)?.isService) && <AcceptancePlanPanel contractId={h.id} status={h.status} serviceLines={view.lines.filter(l => items.find(i => i.id === l.itemId)?.isService)} />}
        <h4>Đơn hàng kế thừa</h4>
        <table className="grid"><thead><tr><th>Đơn</th><th>Ngày</th><th>Trạng thái</th><th className="num">Giá trị</th></tr></thead>
          <tbody>{view.orders.map(o => <tr key={o.orderId}><td><button className="link" onClick={() => navStore.go?.('orders', kind, { open: { type: 'order', id: o.orderId } })}>{o.number}</button></td><td>{formatDate(o.orderDate)}</td><td>{ORDER_VI[o.status] ?? o.status}</td><td className="num">{formatMoney(o.amount)}</td></tr>)}
            {view.orders.length === 0 && <tr><td colSpan={4} className="muted">Chưa có đơn kế thừa. Bấm “Lập đơn hàng” ở trên.</td></tr>}</tbody></table>
        {view.amendments.length > 0 && <><h4>Phụ lục</h4><ul>{view.amendments.map(a => <li key={a.id}>{a.code} ({formatDate(a.amendmentDate)}): {a.summary}{a.valueChange !== '0' ? ` · giá trị ${formatMoney(a.valueChange)}` : ''}{a.newExpirationDate ? ` · gia hạn đến ${a.newExpirationDate}` : ''}</li>)}</ul></>}
        {view.documents.length > 0 && <><h4>Tài liệu</h4><ul>{view.documents.map(d => <li key={d.id}>{d.fileName} — {d.filePath}</li>)}</ul></>}
      </section>}

      <section className="panel" aria-label="Báo cáo hợp đồng">
        <h3>Lịch thanh toán theo hợp đồng</h3>
        <div className="scroll"><table className="grid"><thead><tr><th>Hợp đồng</th><th>Đối tác</th><th>Mốc</th><th>Hạn</th><th className="num">Phải thanh toán</th><th className="num">Còn lại</th><th>Tình trạng</th></tr></thead>
          <tbody>{sched.map(m => <Fragment key={m.milestoneId}><tr><td>{m.contractCode}</td><td>{m.partnerName}</td><td>{m.name}</td><td>{formatDate(m.dueDate)}</td><td className="num">{formatMoney(m.dueAmount)}</td><td className="num">{formatMoney(m.remaining)}</td><td>{PAY_VI[m.paymentStatus as keyof typeof PAY_VI]}</td></tr></Fragment>)}
            {sched.length === 0 && <tr><td colSpan={7} className="muted">Chưa có mốc thanh toán.</td></tr>}</tbody></table></div>
        <h3>Chênh lệch giá so với hợp đồng</h3>
        <div className="scroll"><table className="grid"><thead><tr><th>Hợp đồng</th><th>Vật tư</th><th className="num">Giá cam kết (sau CK)</th><th className="num">SL đã đặt</th><th className="num">Giá bình quân thực tế</th><th className="num">Thấp nhất</th><th className="num">Cao nhất</th><th className="num">Chênh lệch %</th></tr></thead>
          <tbody>{variance.map((v, i) => <tr key={i}><td>{v.contractCode}</td><td>{v.itemCode} – {v.itemName}</td><td className="num">{formatMoney(v.contractPrice)}</td><td className="num">{formatMoney(v.orderedQty)}</td><td className="num">{formatMoney(v.averagePrice)}</td><td className="num">{formatMoney(v.minPrice)}</td><td className="num">{formatMoney(v.maxPrice)}</td><td className="num">{formatMoney(v.variancePercent)}</td></tr>)}
            {variance.length === 0 && <tr><td colSpan={8} className="muted">Chưa có đơn kế thừa để so giá.</td></tr>}</tbody></table></div>
        {kind === 'Sales' && <ContractProfit />}
      </section>
    </>
  )
}
