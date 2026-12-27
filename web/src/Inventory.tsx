import type { NavIntent } from './navIntents'
import { choices } from './active'
import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { LandedCosts } from './LandedCosts'
import { ReservationsPanel, type Reservation } from './Reservations'
import { toAlt, toMain } from './units'
import { ApiError, api, get, post, put, type Period } from './api'
import { askForm, askReversal, askText } from './ask'
import { countStockDocs } from './stockdocs'
import { AccountSelect, BookExport, BookTable, DoneMsg, ErrorBox, ExportButton, Modal, PartnerSelect, FlowStrip } from './common'
import { itemTotalsBook, periodText, stockBook, stockForms, type BookHead, type ItemRow, type StockBook, type StockForm } from './bookform'
import { navStore } from './nav'
import { useAction, useCatalog } from './hooks'
import { FormButtons, MonthFormButtons } from './FormPrint'
import { loadFormPrint, loadPrint } from './printdata'
import { materialForm, STOCK_TITLE, stockCountForm, stockForm, type MaterialPrint } from './voucherform'
import { voucherLink, type Done } from './done'
import { confirmDiscard, useDraftGuard } from './unsaved'
import { stockEditLines, type Editing, type SavedStockLine, type StockEditLine } from './draftedit'
import { useListIntent, useOpenTarget, useSourceRef } from './opentarget'
import { useFresh } from './fresh'
import { SmartFilter } from './SmartFilter'
import { ListTail } from './ListTail'
import { useServerList, type ListPage } from './serverlist'
import { groupSelects, useGroups } from './groupdata'
import { usePermission } from './perms'
import { afterParams, appendPage, pageState } from './listpages.ts'
import { addDeliverables, changeItem, dropOrderLinks, holdQuantity, orderKindOf, orderLineKey, orderProblem, pickOrderLine, setQuantity, type Deliverable, type StockLineDraft } from './stockLines'
import { loadEveryPage } from './exportfile'
import { addMoney, formatDate, formatMoney, formatMonth, parseMoney, today } from './money'
import { Who, who } from './approval'
import { QtyInput } from './QtyInput'
import { ItemSelect } from './ItemSelect'
import { MoneyInput } from './MoneyInput'
import { useFormShortcuts } from './shortcuts'
import { enterMoves } from './enternav'
import { PasteLines } from './PasteLines'
import { applyCount, type CountRow } from './stockcount'
import { confirmStockNotDuplicate } from './suspects'
import type { PasteColumn } from './pastetable'

interface Warehouse { id: string; code: string; name: string; policies: { method: string; effectiveFrom: string }[] }
interface Item { id: string; code: string; name: string; unit: string; tracksDryness?: boolean; altUnit?: string | null; altFactor?: string | null }
interface StockDoc { id: string; rowVersion: number; number: string; type: string; warehouseId: string; toWarehouseId: string | null; documentDate?: string; postingDate: string; description: string; partnerId?: string | null; status: string; voucherId: string | null; lines: SavedStockLine[] }

const METHOD_VI: Record<string, string> = { Fifo: 'Nhập trước xuất trước', MovingAverage: 'Bình quân tức thời', MonthlyAverage: 'Bình quân cuối tháng' }
const TYPE_VI: Record<string, string> = { Receipt: 'Phiếu nhập', Issue: 'Phiếu xuất', Transfer: 'Điều chuyển' }
const STATUS_VI: Record<string, string> = { Draft: 'Nháp', Posted: 'Đã ghi sổ', Reversed: 'Đã đảo', Cancelled: 'Đã hủy' }
const whLabel = (w: Warehouse) => `${w.code} – ${w.name}${w.policies.length ? ' · ' + METHOD_VI[w.policies[w.policies.length - 1].method] : ' · chưa có phương pháp tính giá'}`

function useStockCatalog() {
  const [warehouses, setWarehouses] = useState<Warehouse[]>([])
  const [items, setItems] = useState<Item[]>([])
  useEffect(() => {
    get<Warehouse[]>('/warehouses').then(setWarehouses).catch(() => setWarehouses([]))
    get<Item[]>('/items').then(r => setItems(r.filter(i => !(i as Item & { isService?: boolean }).isService))).catch(() => setItems([]))
  }, [])
  return { warehouses, items }
}

export function InventoryView() {
  const [intent] = useState(() => navStore.intent)   // từ "Thêm nhanh": Nhập / Xuất / Kiểm kê
  const [tab, setTab] = useState<NonNullable<NavIntent['stockTab']>>(intent?.stockTab ?? 'docs')
  const [counts, setCounts] = useState<{ draft: number; posted: number; pending: number }>({ draft: 0, posted: 0, pending: 0 })
  useEffect(() => {
    Promise.all([countStockDocs({ status: 'Draft' }), countStockDocs({ status: 'Posted' }), get<unknown[]>('/measurements/pending').catch(() => [])]).then(([draft, posted, p]) => setCounts({ draft, posted, pending: p.length })).catch(() => undefined)
  }, [tab])
  const tabs = { docs: 'Phiếu kho', count: 'Kiểm kê', summary: 'Nhập – xuất – tồn', card: 'Thẻ kho', costing: 'Tính giá cuối tháng', landed: 'Chi phí mua', bdmt: 'MT / BDMT', reserve: 'Giữ hàng' } as const
  // Báo cáo có giá trị và tính giá chỉ hiện với người xem được báo cáo; thủ kho làm phiếu, kiểm kê, đo và giữ hàng.
  const report = usePermission('report.view'), voucher = usePermission('voucher.view')
  // Công ty không có hàng đo độ khô thì không cần tab đo; chưa tải được danh mục thì vẫn để tab, không giấu việc.
  const [dry, setDry] = useState(false)
  useEffect(() => { get<Item[]>('/items').then(list => setDry(list.some(i => i.tracksDryness))).catch(() => setDry(true)) }, [])
  const showDry = dry || counts.pending > 0 || tab === 'bdmt'
  const shown = (Object.keys(tabs) as (keyof typeof tabs)[]).filter(k => k === 'summary' || k === 'card' ? report : k === 'costing' || k === 'landed' ? voucher : k === 'bdmt' ? showDry : true)
  return (
    <>
      <div className="toolbar">
        <h2>Kho</h2>
        {shown.map(k => <button key={k} className={tab === k ? 'primary' : ''} onClick={() => setTab(k)}>{tabs[k]}</button>)}
      </div>
      <FlowStrip steps={[
        { label: 'Phiếu nhập / xuất / chuyển (nháp)', journal: false, count: `${counts.draft} phiếu nháp` },
        { label: `Ghi sổ: sổ kho + Nhật ký (${who()} ghi sổ)`, journal: true, count: `${counts.posted} phiếu đã ghi sổ` },
        { label: 'Tính giá xuất cuối tháng (kho bình quân tháng)', journal: true, count: 'tab Tính giá cuối tháng' },
        { label: 'Kiểm kê định kỳ, đối chiếu sổ', journal: false, count: 'tab Kiểm kê' },
        ...(showDry ? [{ label: 'MT / BDMT (hàng theo dõi độ khô)', journal: false, count: `${counts.pending} dòng chờ kết quả đo` }] : []),
      ]} />
      {tab === 'docs' && <StockDocs initialType={intent?.stockType} />}
      {tab === 'count' && <StockCount />}
      {tab === 'summary' && <Summary />}
      {tab === 'card' && <StockCard />}
      {tab === 'costing' && <Costing />}
      {tab === 'landed' && <LandedCosts />}
      {tab === 'bdmt' && <><Bdmt /><DailyRates /></>}
      {tab === 'reserve' && <ReservationsPanel />}
    </>
  )
}

/** Lượng theo đơn vị quy đổi: giữ chuỗi đang gõ trong lúc con trỏ còn ở ô (gõ được "1,5"), rời ô thì hiện lại theo lượng chính. */
function AltQuantity({ unit, factor, main, onMain }: { unit: string; factor: string; main: string; onMain: (q: string) => void }) {
  const [text, setText] = useState<string | null>(null)
  const q = parseMoney(main), alt = q ? toAlt(q, factor) : null
  const type = (v: string) => { setText(v); const a = parseMoney(v), m = a ? toMain(a, factor) : null; if (m) onMain(formatMoney(m)); else if (v.trim() === '' || a === null) onMain('') }
  return <div className="muted" style={{ fontSize: 12 }}>= <QtyInput className="num" aria-label={`Số lượng theo ${unit}`} size={7} placeholder={unit} value={text ?? (alt ? formatMoney(alt) : '')}
    onChange={e => type(e.target.value)} onBlur={() => { if (text !== null && parseMoney(text)) setText(null) }} /> {unit}</div>
}

const emptyLine = (): StockLineDraft => ({ itemId: '', quantity: '', amount: '', counterAccountId: '', orderLine: '' })

function StockDocs({ initialType }: { initialType?: 'Receipt' | 'Issue' | 'Transfer' }) {
  const { accounts, partners } = useCatalog()
  const { warehouses, items } = useStockCatalog()
  const [type, setType] = useState<'Receipt' | 'Issue' | 'Transfer'>(initialType ?? 'Receipt')
  const [warehouseId, setWarehouseId] = useState('')
  const [toWarehouseId, setToWarehouseId] = useState('')
  const [date, setDate] = useState(today())
  const [partnerId, setPartnerId] = useState('')
  const [description, setDescription] = useState('')
  const [lines, setLines] = useState<StockEditLine[]>([emptyLine()])
  const [dirty, markSaved] = useDraftGuard([date, partnerId, description, lines])
  const [editing, setEditing] = useState<(Editing & { documentDate: string; postingDate: string }) | null>(null)
  const form = useRef<HTMLDivElement>(null)
  const [done, setDone] = useState<Done | null>(null)
  const setInfo = (text: string) => setDone({ text })
  const { busy, error, setError, run } = useAction()
  const list0 = useListIntent()   // từ Tổng quan / bảng kiểm đóng kỳ: đúng trạng thái và khoảng ngày đã đếm
  const openId = useOpenTarget('stockDocument')
  const [selId, setSelId] = useState(openId ?? '')
  const partnerGroups = useGroups('Partner'), itemGroups = useGroups('Item')
  const fetchPage = useCallback(({ search, chip, status, ...rest }: Record<string, string>, skip: number, take: number, after?: string) =>
    get<ListPage<StockDoc>>(`/stock-documents/page?${new URLSearchParams({ ...rest, ...(search ? { text: search } : {}), ...(chip || status ? { status: chip || status } : {}), ...afterParams(after, skip), take: String(take) })}`), [])
  const fetchOne = useCallback((id: string) => get<StockDoc>(`/stock-documents/${id}`), [])
  const docs = useServerList<StockDoc>({ id: 'stock-docs', init: list0 && { sel: list0.status ? { status: list0.status } : {}, from: list0.from ?? '', to: list0.to ?? '' }, fetchPage, fetchOne, openId, size: 200 })
  const { where, reload: load } = docs
  // Dòng đơn còn nhận / giao được của đúng loại phiếu và đối tượng; đổi điều kiện thì danh sách và liên kết cũ hết hiệu lực ngay.
  const orderKind = orderKindOf(type), fromOrder = useSourceRef('order'), fromHold = useSourceRef('reservation')
  const { value: deliver, ready: orderReady, load: loadOrders } = useFresh<{ counterAccountId: string | null; lines: Deliverable[] }>(`${type}|${partnerId}|${editing?.id ?? ''}`)
  const orderLines = deliver?.lines ?? [], counter = deliver?.counterAccountId ?? ''
  const byKey = (key: string) => orderLines.find(d => orderLineKey(d) === key)
  const fetchOrders = useCallback(() => loadOrders(() => get<{ counterAccountId: string | null; lines: Deliverable[] }>(`/orders/deliverable?kind=${orderKind}&partnerId=${partnerId}${editing ? `&editing=${editing.id}` : ''}`)), [orderKind, partnerId, editing, loadOrders])
  const refreshOrders = useCallback(() => { if (orderKind && partnerId) fetchOrders().catch(setError) }, [orderKind, partnerId, fetchOrders, setError])
  useEffect(() => { refreshOrders() }, [refreshOrders])
  const applied = useRef(false)
  useEffect(() => {
    if (!fromOrder || !orderKind || applied.current) return
    applied.current = true
    get<{ counterAccountId: string | null; lines: Deliverable[] }>(`/orders/deliverable?kind=${orderKind}&orderId=${fromOrder.id}`).then(r => {
      if (r.lines.length === 0) throw new Error('Đơn vừa chọn không còn dòng hàng nào nhận hoặc giao được (chưa xác nhận, đã đủ, đã đóng, hoặc chỉ có dịch vụ).')
      setPartnerId(r.lines[0].partnerId)
      setDescription(d => d || `${orderKind === 'Purchase' ? 'Nhập kho' : 'Xuất kho'} theo đơn ${r.lines[0].orderNumber}`)
      setLines(ls => addDeliverables(ls, r.lines, type, r.counterAccountId ?? '', emptyLine))
      if (r.lines.every(l => l.outstanding === '0')) setInfo('Đơn đã đủ số lượng đặt (tính cả phiếu nháp); chỉ còn phần dung sai. Chọn dòng đơn và nhập lượng thực tế nếu nhận hoặc giao thêm.')
    }).catch(setError)
  // oxlint-disable-next-line react-hooks/exhaustive-deps -- áp nguồn đúng một lần khi mở màn
  }, [])
  // Từ phần giữ hàng: tải lại phần giữ và dòng đơn, chỉ lấy đúng kho và đúng dòng đã giữ; phần giữ đã xuất hết hoặc đã nhả thì báo, không điền.
  const holdApplied = useRef(false)
  useEffect(() => {
    if (!fromHold || holdApplied.current) return
    holdApplied.current = true
    Promise.all([
      get<Reservation[]>(`/reservations?orderId=${fromHold.orderId}&activeOnly=true`),
      get<{ counterAccountId: string | null; lines: Deliverable[] }>(`/orders/deliverable?kind=Sales&orderId=${fromHold.orderId}`),
    ]).then(([holds, r]) => {
      const hold = holds.find(x => x.id === fromHold.id)
      if (!hold) throw new Error('Phần giữ hàng vừa chọn đã xuất hết hoặc đã được nhả. Hãy tải lại danh sách giữ hàng.')
      const d = r.lines.find(l => l.orderLineNo === hold.orderLineNo && l.itemId === hold.itemId)
      if (!d) throw new Error(`Đơn ${hold.orderNumber} dòng ${hold.orderLineNo} không còn giao được (đã đủ, đã đóng hoặc đã đổi).`)
      setWarehouseId(hold.warehouseId); setPartnerId(d.partnerId)
      setDescription(x => x || `Xuất kho theo đơn ${d.orderNumber} (hàng đang giữ)`)
      setLines([pickOrderLine(emptyLine(), { ...d, outstanding: holdQuantity(d, hold.remaining) }, 'Issue', r.counterAccountId ?? '')])
    }).catch(setError)
  // oxlint-disable-next-line react-hooks/exhaustive-deps -- áp nguồn đúng một lần khi mở màn
  }, [])
  const pickPartner = (id: string) => { if (id !== partnerId) setLines(dropOrderLinks); setPartnerId(id) }
  const pickType = (t: typeof type) => { if (t !== type) setLines(dropOrderLinks); setType(t) }
  const undo = useRef<StockEditLine[]>([])
  const pasteColumns = useMemo<PasteColumn[]>(() => [
    { key: 'item', label: 'Mã vật tư', aliases: ['ma hang', 'vat tu', 'ma'], kind: 'code', codes: items }, { key: 'qty', label: 'Số lượng', aliases: ['sl'], kind: 'quantity' },
    ...(type === 'Receipt' ? [{ key: 'amount', label: 'Giá trị', aliases: ['thanh tien', 'so tien'], kind: 'money' as const }] : []),
    ...(type === 'Transfer' ? [] : [{ key: 'account', label: 'TK đối ứng', aliases: ['tai khoan doi ung', 'tk'], kind: 'code' as const, codes: accounts.map(a => ({ id: a.id, code: a.code, name: a.name, isActive: a.isActive && a.isPostable })) }])], [items, accounts, type])
  const problem = type === 'Transfer' ? null : orderProblem(lines, orderLines, orderReady)
  // Phiếu xuất bán hàng đã ghi sổ, hoặc phiếu nhập từ nhà cung cấp: đi thẳng sang lập hóa đơn. Màn Hóa đơn tự kiểm tra phần còn lập được.
  const invoiceKind = (d: StockDoc): 'Sales' | 'Purchase' | null => { const p = partners.find(x => x.id === d.partnerId); return d.status !== 'Posted' || !p ? null : d.type === 'Issue' && p.isCustomer ? 'Sales' : d.type === 'Receipt' && p.isSupplier ? 'Purchase' : null }
  const wh = (id: string | null) => warehouses.find(w => w.id === id)?.code ?? ''
  /** Điều kiện đang lọc, in dưới tiêu đề bảng Excel. */
  const filterText = () => {
    const { from, to, sel, chip, q } = docs.f, name = (list: { value: string; label: string }[], id?: string) => list.find(o => o.value === id)?.label.trim()
    return [`Ngày ghi sổ từ ${from ? formatDate(from) : 'đầu'} đến ${to ? formatDate(to) : 'nay'}`, sel.type && TYPE_VI[sel.type], sel.warehouseId && `kho ${wh(sel.warehouseId)}`, (chip || sel.status) && `trạng thái ${STATUS_VI[chip || sel.status] ?? (chip || sel.status)}`,
      sel.partnerGroupId && `nhóm đối tượng ${name(partnerGroups.options, sel.partnerGroupId)}`, sel.itemGroupId && `nhóm vật tư ${name(itemGroups.options, sel.itemGroupId)}`, q.trim() && `tìm "${q.trim()}"`].filter(Boolean).join('; ')
  }
  const exportRows = (docs: StockDoc[]) => docs.map(d => [d.postingDate, d.number, TYPE_VI[d.type], wh(d.warehouseId) + (d.toWarehouseId ? ' → ' + wh(d.toWarehouseId) : ''), d.description, STATUS_VI[d.status] ?? d.status])
  const sel = docs.rows.find(d => d.id === selId) ?? null
  const setQty = (i: number, q: string) => setLines(ls => ls.map((l, j) => (j === i ? setQuantity(l, q, byKey(l.orderLine), type) : l)))
  const upd = (i: number, p: Partial<StockEditLine>) => setLines(ls => ls.map((l, j) => (j === i ? { ...l, ...p } : l)))

  const reset = () => { const ls = [emptyLine()]; setEditing(null); setDescription(''); setLines(ls); markSaved([date, partnerId, '', ls]) }
  const stop = async () => { if ((editing || dirty) && await confirmDiscard(dirty)) { reset(); setDone(null) } }
  const addLine = () => setLines(ls => [...ls, emptyLine()])
  /** Sửa đúng phiếu nháp (giữ số phiếu) hoặc chép thành phiếu mới ghi ngày hôm nay, không mang theo liên kết đơn hàng. Đọc lại từ máy chủ để lấy phiên bản mới nhất. */
  const openDraft = async (id: string, copy: boolean) => {
    if (!await confirmDiscard(dirty)) return
    run(async () => {
      const d = await get<StockDoc>(`/stock-documents/${id}`)
      if (!copy && d.status !== 'Draft') throw new Error(`Phiếu ${d.number} không còn là nháp. Tải lại danh sách rồi thử lại.`)
      if (copy && d.lines.some(l => l.sourceInvoiceId)) throw new Error('Phiếu trả hàng gắn với hóa đơn gốc, không nhân bản được. Lập phiếu trả hàng mới từ hóa đơn gốc.')
      const day = copy ? today() : d.postingDate, ls = stockEditLines(d.lines, copy)
      setType(d.type as typeof type); setWarehouseId(d.warehouseId); setToWarehouseId(d.toWarehouseId ?? ''); setDate(day); setPartnerId(d.partnerId ?? ''); setDescription(d.description); setLines(ls)
      setEditing(copy ? null : { id: d.id, rowVersion: d.rowVersion, number: d.number, documentDate: d.documentDate ?? d.postingDate, postingDate: d.postingDate })
      markSaved(copy ? null : [day, d.partnerId ?? '', d.description, ls])
      setInfo(copy ? `Đang lập phiếu mới theo ${d.number}. Liên kết đơn hàng không được chép; kiểm tra lại số lượng rồi lưu.` : `Đang sửa phiếu ${d.number}.`)
      form.current?.scrollIntoView({ block: 'start' })
    })
  }

  const save = () => run(async () => {
    // Dòng đơn còn đang tải thì đợi số mới rồi mới xét, không bắt bấm lưu lần nữa.
    const wait = type !== 'Transfer' && partnerId && !orderReady && lines.some(l => l.orderLine), fresh = wait ? await fetchOrders() : null
    const stop = fresh ? orderProblem(lines, fresh.lines, true) : problem
    if (stop) { setError(new Error(stop)); return }
    const parsed = lines.map(l => ({ q: parseMoney(l.quantity), a: type === 'Receipt' ? parseMoney(l.amount || '0') : null }))
    if (parsed.some(p => !p.q || (type === 'Receipt' && p.a == null))) { setError(new Error('Số lượng/giá trị không hợp lệ.')); return }
    const was = editing
    const body = {
      type, warehouseId, toWarehouseId: type === 'Transfer' ? toWarehouseId : null, documentDate: was && date === was.postingDate ? was.documentDate : date, postingDate: date, description,
      partnerId: type === 'Transfer' ? null : partnerId || null,
      lines: lines.map((l, i) => ({ itemId: l.itemId, quantity: parsed[i].q, amount: parsed[i].a, counterAccountId: type === 'Transfer' ? null : l.counterAccountId || null, description: l.note ?? null,
        orderId: type !== 'Transfer' && l.orderLine ? l.orderLine.split(':')[0] : null, orderLineNo: type !== 'Transfer' && l.orderLine ? Number.parseInt(l.orderLine.split(':')[1], 10) : null })),
    }
    if (!await confirmStockNotDuplicate(body, was?.id)) return
    const d = was ? await put<StockDoc>(`/stock-documents/${was.id}?rowVersion=${was.rowVersion}`, body) : await post<StockDoc>('/stock-documents', body)
    setInfo(`${was ? 'Đã lưu sửa đổi' : 'Đã lập'} ${TYPE_VI[d.type]} ${d.number} (Nháp). ${Who()} có quyền ghi sổ sẽ ghi sổ phiếu.`)
    if (was) reset()
    else { const ls = [emptyLine()]; setLines(ls); markSaved([date, partnerId, description, ls]) }
    docs.pin(d); setSelId(d.id)
    refreshOrders()
    await load()
  })
  useFormShortcuts({ save, addLine, close: stop, busy })
  const act = (fn: () => Promise<unknown>, msg: string) => run(async () => { await fn(); setInfo(msg); refreshOrders(); await load() })

  return (
    <>
      <ErrorBox error={error} />
      {!error && <DoneMsg done={done} />}
      <div className="panel" ref={form} onKeyDown={enterMoves}>
        {editing && <div className="toolbar"><strong>Đang sửa phiếu nháp {editing.number}</strong><button disabled={busy} onClick={stop}>Thôi sửa</button></div>}
        <div className="form-row">
          <label>Loại phiếu<select value={type} disabled={!!editing} onChange={e => pickType(e.target.value as typeof type)}>{Object.entries(TYPE_VI).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select></label>
          <label>{type === 'Transfer' ? 'Kho xuất' : 'Kho'}<select value={warehouseId} onChange={e => setWarehouseId(e.target.value)}><option value="">— chọn —</option>{choices(warehouses, warehouseId).map(w => <option key={w.id} value={w.id}>{whLabel(w)}</option>)}</select></label>
          {type === 'Transfer' && <label>Kho nhận<select value={toWarehouseId} onChange={e => setToWarehouseId(e.target.value)}><option value="">— chọn —</option>{choices(warehouses, toWarehouseId).map(w => <option key={w.id} value={w.id}>{whLabel(w)}</option>)}</select></label>}
          <label>Ngày<input type="date" value={date} onChange={e => setDate(e.target.value)} /></label>
          {type !== 'Transfer' && <label>Đối tượng<PartnerSelect partners={partners} value={partnerId} onChange={pickPartner} /></label>}
          <label style={{ flex: 1, minWidth: 200 }}>Diễn giải<input value={description} onChange={e => setDescription(e.target.value)} /></label>
          <button className="primary" title="Phím tắt Ctrl+S" onClick={save} disabled={busy} style={{ alignSelf: 'flex-end' }}>{editing ? 'Lưu sửa đổi' : 'Lưu nháp'}</button>
        </div>
        <div className="scroll"><table className="grid">
          <thead><tr><th>#</th><th>Vật tư</th><th className="num">Số lượng</th>{type === 'Receipt' && <th className="num">Giá trị</th>}{type !== 'Transfer' && <th>TK đối ứng</th>}{type !== 'Transfer' && <th>Theo đơn hàng</th>}<th /></tr></thead>
          <tbody>{lines.map((l, i) => (
            <tr key={i}><td>{i + 1}</td>
              <td><ItemSelect ariaLabel="Vật tư" items={choices(items, l.itemId)} value={l.itemId} onChange={id => setLines(ls => ls.map((x, j) => (j === i ? changeItem(x, id, orderLines) : x)))} /></td>
              <td><QtyInput className="num" aria-label="Số lượng" value={l.quantity} onChange={e => setQty(i, e.target.value)} />
                {l.orderLine && (d => d && <div className="muted">đặt {formatMoney(d.ordered)}, đã ghi sổ {formatMoney(d.posted)}{d.draft !== '0' ? `, phiếu nháp ${formatMoney(d.draft)}` : ''}, còn {formatMoney(d.outstanding)} {d.unit}</div>)(byKey(l.orderLine))}
                {(() => { const it = items.find(x => x.id === l.itemId); if (!it?.altUnit || !it.altFactor) return null
                  return <AltQuantity unit={it.altUnit} factor={it.altFactor} main={l.quantity} onMain={q => setQty(i, q)} /> })()}</td>
              {type === 'Receipt' && <td><MoneyInput aria-label="Giá trị" value={l.amount} onChange={e => upd(i, { amount: e.target.value })} /></td>}
              {type !== 'Transfer' && <td><AccountSelect accounts={accounts} value={l.counterAccountId} onChange={v => upd(i, { counterAccountId: v })} ariaLabel="TK đối ứng" /></td>}
              {type !== 'Transfer' && <td><select aria-label="Theo đơn hàng" value={l.orderLine} onChange={e => setLines(ls => ls.map((x, j) => (j === i ? pickOrderLine(x, byKey(e.target.value), type, counter) : x)))}><option value="">—</option>
                {l.orderLine && !byKey(l.orderLine) && <option value={l.orderLine}>{orderReady ? 'Dòng đơn không còn hiệu lực — chọn lại' : 'Đang tải đơn hàng…'}</option>}
                {orderLines.filter(o => !l.itemId || o.itemId === l.itemId || orderLineKey(o) === l.orderLine).map(o => <option key={orderLineKey(o)} value={orderLineKey(o)}>{o.orderNumber}/{o.orderLineNo} · {o.itemCode} · còn {formatMoney(o.outstanding)} / {formatMoney(o.ordered)} {o.unit}</option>)}</select></td>}
              <td><button aria-label="Xóa dòng" onClick={() => setLines(ls => ls.filter((_, j) => j !== i))}>✕</button></td></tr>))}
          </tbody>
        </table></div>
        <button style={{ marginTop: 8 }} title="Phím tắt Insert" onClick={addLine}>+ Thêm dòng</button>
        <PasteLines key={type} columns={pasteColumns} disabled={busy} onUndo={() => setLines(undo.current)} onAdd={rows => { undo.current = lines; setLines(ls => [...ls.filter(l => l.itemId || l.quantity.trim()), ...rows.map(r => ({ ...emptyLine(), itemId: r.cells.item.value, quantity: r.cells.qty.value, amount: r.cells.amount?.value ?? '', counterAccountId: r.cells.account?.value ?? '' }))]) }} />
        {orderKind && partnerId && orderReady && orderLines.some(d => d.outstanding !== '0' && !lines.some(l => l.orderLine === orderLineKey(d))) && <button style={{ marginTop: 8, marginLeft: 8 }} onClick={() => setLines(ls => addDeliverables(ls, orderLines, type, counter, emptyLine))}>+ Lấy các dòng đơn còn {type === 'Receipt' ? 'nhận' : 'giao'}</button>}
        {problem && <div className="msg error">{problem}</div>}
        {type === 'Receipt' && lines.some(l => l.orderLine && l.amount && l.amount === l.auto?.amount) && <p className="muted">Giá trị đang tạm tính theo đơn giá mua chưa thuế của đơn, sửa được; chênh lệch với hóa đơn được xử lý khi ghi sổ hóa đơn.</p>}
        <p className="muted">Giá xuất kho do hệ thống tính theo phương pháp của kho; kho bình quân cuối tháng chỉ có giá trị sau khi chạy “Tính giá cuối tháng”.</p>
      </div>
      <SmartFilter label="Phiếu kho" dateLabel="ngày ghi sổ" {...docs.bar} placeholder="Tìm số phiếu, diễn giải, đối tượng, vật tư; ví dụ >500tr" hint={'Tìm trong toàn bộ phiếu của khoảng ngày đã chọn; gõ nhiều từ, không cần dấu; "cụm từ" để khớp nguyên cụm; >500tr, <=2ty để lọc theo giá trị phiếu (cần quyền xem chứng từ).'}
        selects={[{ key: 'type', label: 'Loại phiếu', options: Object.entries(TYPE_VI).map(([value, label]) => ({ value, label })) }, { key: 'warehouseId', label: 'Kho', options: warehouses.map(w => ({ value: w.id, label: whLabel(w) })) },
          { key: 'status', label: 'Trạng thái', options: Object.entries(STATUS_VI).map(([value, label]) => ({ value, label })) }, ...groupSelects(partnerGroups, itemGroups)]}
        chips={[{ key: 'Draft', label: 'Chưa ghi sổ' }]} />
      <ErrorBox error={docs.error} />
      <div className="toolbar">
        <ExportButton fileName={`Phieu_kho_${docs.f.from}_${docs.f.to}`} sheet="Phiếu kho" title="Danh sách phiếu kho" disabled={busy || !docs.ready || docs.list.length === 0} count={docs.total} subtitle={filterText()}
          load={async () => ({ rows: exportRows(await loadEveryPage((skip, take) => fetchPage(where, skip, take), d => d.id, { expected: docs.total })) })}
          columns={[{ header: 'Ngày' }, { header: 'Số' }, { header: 'Loại' }, { header: 'Kho' }, { header: 'Diễn giải', width: 40 }, { header: 'Trạng thái' }]}
          rows={exportRows(docs.list)} />
      </div>
      {sel && <StockDocDetail doc={sel} warehouses={warehouses} items={items} accounts={accounts} />}
      <div className="scroll">
        <table className="grid">
          <thead><tr><th>Ngày</th><th>Số</th><th>Loại</th><th>Kho</th><th>Diễn giải</th><th>Trạng thái</th><th /></tr></thead>
          <tbody>{docs.rows.map(d => (
            <tr key={d.id} className={d.id === selId ? 'selected' : ''} style={{ cursor: 'pointer' }} onClick={() => setSelId(d.id)}><td>{formatDate(d.postingDate)}</td><td>{d.number}</td><td>{TYPE_VI[d.type]}</td><td>{wh(d.warehouseId)}{d.toWarehouseId ? ' → ' + wh(d.toWarehouseId) : ''}</td><td>{d.description}</td>
              <td><span className="badge">{STATUS_VI[d.status] ?? d.status}</span></td>
              <td style={{ display: 'flex', gap: 4 }} onClick={e => e.stopPropagation()}>
                {d.status === 'Draft' && <button disabled={busy} onClick={() => openDraft(d.id, false)}>Sửa</button>}
                {d.status === 'Draft' && <button className="primary" disabled={busy} onClick={() => act(() => post(`/stock-documents/${d.id}/post?rowVersion=${d.rowVersion}`), `Đã ghi sổ ${d.number}.`)}>Ghi sổ</button>}
                {invoiceKind(d) && <button onClick={() => navStore.go?.('trade', invoiceKind(d)!, { from: { type: 'stockDocument', id: d.id } })}>Lập hóa đơn</button>}
                {!d.number.startsWith('DP') && <button disabled={busy} onClick={() => openDraft(d.id, true)}>Nhân bản</button>}
                {d.status === 'Draft' && <button className="danger" onClick={async () => { const r = await askText('Lý do hủy phiếu nháp:'); if (r) act(() => post(`/stock-documents/${d.id}/cancel?rowVersion=${d.rowVersion}`, { reason: r }), `Đã hủy ${d.number}.`) }}>Hủy</button>}
                {d.status === 'Posted' && !d.number.startsWith('DP') && <button className="danger" onClick={async () => {
                  const a = await askReversal(`phiếu ${d.number}`, d.postingDate)
                  if (a) act(() => post(`/stock-documents/${d.id}/reverse?rowVersion=${d.rowVersion}`, { reversalDate: a.date, reason: a.reason }), `Đã đảo ${d.number}.`)
                }}>Đảo</button>}
              </td></tr>))}
            <ListTail list={docs} cols={7} none="Không có phiếu kho khớp bộ lọc." />
          </tbody>
        </table>
      </div>
    </>
  )
}

/** Chi tiết một phiếu kho + in Phiếu nhập kho / xuất kho / điều chuyển (mẫu in nội bộ). */
function StockDocDetail({ doc: d, warehouses, items, accounts }: { doc: StockDoc; warehouses: Warehouse[]; items: Item[]; accounts: { id: string; code: string }[] }) {
  const wh = (id: string | null) => { const w = warehouses.find(x => x.id === id); return w ? `${w.code} – ${w.name}` : '' }
  const it = (id: string) => items.find(x => x.id === id)
  // Phiếu xuất / chuyển không có giá trị nhập tay: lấy giá trị đã tính trong sổ kho. "Chờ tính giá" chỉ khi sổ kho thật sự chưa có giá.
  const { error, run } = useAction()
  const booked = d.status !== 'Draft' && d.status !== 'Cancelled'
  const { value: costed, load: fetchValues } = useFresh<{ lineNo: number; value: string | null }[]>(`${d.id}|${d.rowVersion}`)
  useEffect(() => { if (booked) run(() => fetchValues(() => get(`/stock-documents/${d.id}/values`))) }, [run, fetchValues, booked, d.id])
  const valueOf = (l: StockDoc['lines'][number]) => l.amount ?? costed?.find(v => v.lineNo === l.lineNo)?.value ?? null
  const waiting = booked && !costed ? 'đang tải…' : 'chờ tính giá'
  return (
    <div className="panel">
      <div className="toolbar">
        <strong>{d.number}</strong> <span className="muted">{TYPE_VI[d.type]} · {wh(d.warehouseId)}{d.toWarehouseId ? ' → ' + wh(d.toWarehouseId) : ''} · {formatDate(d.postingDate)} · {STATUS_VI[d.status] ?? d.status}</span>
        <span style={{ marginLeft: 'auto' }} /><FormButtons printLabel="In phiếu" label={`${STOCK_TITLE[d.type] ?? 'PHIẾU KHO'} ${d.number}`} fileName={d.number} load={async () => { const data = await loadPrint('stock', d.id); return { data, form: stockForm(d, data, STATUS_VI[d.status]) } }} />
      </div>
      <ErrorBox error={error} />
      <div className="scroll"><table className="grid">
        <thead><tr><th>#</th><th>Vật tư</th><th>ĐVT</th><th className="num">Số lượng</th><th className="num">Giá trị</th><th>TK đối ứng</th></tr></thead>
        <tbody>{d.lines.map(l => <tr key={l.lineNo}><td>{l.lineNo}</td><td>{it(l.itemId)?.code} – {it(l.itemId)?.name}</td><td>{it(l.itemId)?.unit}</td>
          <td className="num">{formatMoney(l.quantity)}</td><td className="num">{valueOf(l) == null ? <span className="muted">{waiting}</span> : formatMoney(valueOf(l))}</td>
          <td>{accounts.find(a => a.id === l.counterAccountId)?.code ?? ''}</td></tr>)}</tbody>
      </table></div>
    </div>
  )
}

/** Phiếu điều chỉnh của các lần kiểm kê trước: mới nhất trước, bấm một dòng thì xem chi tiết tại chỗ, số thực tế đang nhập vẫn giữ. */
function PastCounts({ warehouseId, reload, ...refs }: { warehouseId: string; reload: unknown; warehouses: Warehouse[]; items: Item[]; accounts: { id: string; code: string }[] }) {
  const [from, setFrom] = useState(`${today().slice(0, 4)}-01-01`), [to, setTo] = useState(today())
  const query = new URLSearchParams({ counted: 'true', take: '100', ...(from ? { from } : {}), ...(to ? { to } : {}) }).toString()
  type Page = ListPage<StockDoc>
  const { value, load } = useFresh<Page>(query)
  const { busy, error, run } = useAction()
  const [openId, setOpenId] = useState('')
  useEffect(() => { run(() => load(() => get<Page>(`/stock-documents/page?${query}`))) }, [run, load, query, reload])
  const all = value?.items ?? [], shown = all.filter(d => !warehouseId || d.warehouseId === warehouseId), sel = shown.find(d => d.id === openId)
  const more = () => run(() => load(async () => appendPage(value ?? { items: [], total: 0 }, await get<Page>(`/stock-documents/page?${query}&${new URLSearchParams(afterParams(value?.next ?? undefined, all.length))}`))))
  return (
    <section className="panel" aria-label="Phiếu kiểm kê đã lập">
      <h3>Phiếu kiểm kê đã lập{warehouseId ? ' của kho đang chọn' : ''}</h3>
      <div className="toolbar"><label>Từ ngày<input type="date" value={from} onChange={e => setFrom(e.target.value)} /></label><label>Đến ngày<input type="date" value={to} onChange={e => setTo(e.target.value)} /></label></div>
      <ErrorBox error={error} />
      {sel && <StockDocDetail doc={sel} {...refs} />}
      <div className="scroll"><table className="grid">
        <thead><tr><th>Ngày</th><th>Số</th><th>Loại</th><th>Kho</th><th>Diễn giải</th><th>Trạng thái</th></tr></thead>
        <tbody>{shown.map(d => <tr key={d.id} className={d.id === openId ? 'selected' : ''} style={{ cursor: 'pointer' }} onClick={() => setOpenId(x => (x === d.id ? '' : d.id))}>
          <td>{formatDate(d.postingDate)}</td><td>{d.number}</td><td>{TYPE_VI[d.type]}</td><td>{refs.warehouses.find(w => w.id === d.warehouseId)?.code}</td><td>{d.description}</td><td><span className={`badge ${d.status}`}>{STATUS_VI[d.status] ?? d.status}</span></td></tr>)}
          {value && shown.length === 0 && <tr><td colSpan={6} className="muted">Không có phiếu kiểm kê trong khoảng ngày đã chọn.</td></tr>}
          {pageState(value).hasMore && <tr><td colSpan={6} className="muted">Đã tải {all.length}/{value!.total} phiếu. <button disabled={busy} onClick={more}>Tải thêm</button></td></tr>}
          {pageState(value).changed && <tr><td colSpan={6} className="muted">Danh sách vừa thay đổi trong lúc tải (đã tải {all.length}, nay có {value!.total} phiếu). <button disabled={busy} onClick={() => run(() => load(() => get<Page>(`/stock-documents/page?${query}`)))}>Tải lại</button></td></tr>}</tbody>
      </table></div>
    </section>
  )
}

/**
 * Kiểm kê kho: tồn sổ sách theo ngày ↔ số lượng thực tế; chênh lệch sinh phiếu nhập (thừa, nhập giá trị) và phiếu xuất (thiếu, hệ thống tính giá)
 * ở trạng thái Nháp, TK đối ứng do người dùng chọn (không tự gán tài khoản xử lý chênh lệch).
 */

function StockCount() {
  const { accounts } = useCatalog()
  const { warehouses, items } = useStockCatalog()
  const [loads, setLoads] = useState(0)   // mỗi lần lấy lại tồn thì bỏ nút hoàn tác dán cũ, vì bảng trước đó mang tồn của lần trước
  const [warehouseId, setWarehouseId] = useState('')
  const [date, setDate] = useState(today())
  const [rows, setRows] = useState<CountRow[] | null>(null)
  const [loadedDate, setLoadedDate] = useState('')   // ngày của cột "Tồn sổ sách" đang hiện; khác ngày kiểm kê đang chọn thì phải lấy lại tồn
  const stale = rows != null && loadedDate !== date
  const [surplusAcc, setSurplusAcc] = useState('')
  const [shortAcc, setShortAcc] = useState('')
  const [info, setInfo] = useState('')
  const { busy, error, setError, run } = useAction()
  const load = () => run(async () => {
    const s = await get<{ itemId: string; itemCode: string; itemName: string; unit: string; closingQty: string }[]>(`/stock/quantities?asOf=${date}&warehouseId=${warehouseId}`)
    // Đổi ngày rồi lấy lại tồn: giữ số thực tế đã nhập theo từng vật tư (đổi kho thì bảng đã xóa trước đó).
    const typed = new Map((rows ?? []).map(r => [r.itemId, r]))
    setRows(s.map(r => ({ itemId: r.itemId, code: r.itemCode, name: r.itemName, unit: r.unit, bookQty: r.closingQty, actual: typed.get(r.itemId)?.actual ?? '', surplusValue: typed.get(r.itemId)?.surplusValue ?? '' })))
    setLoadedDate(date)
    setLoads(n => n + 1)
    setInfo('')
  })
  const pasteColumns = useMemo<PasteColumn[]>(() => [
    { key: 'item', label: 'Mã vật tư', aliases: ['ma hang', 'vat tu', 'ma'], kind: 'code', codes: items.map(({ id, code, name }) => ({ id, code, name })), unique: true }, { key: 'actual', label: 'Thực tế', aliases: ['so luong', 'so luong thuc te', 'sl thuc te', 'kiem ke', 'sl'], kind: 'quantity' },
    { key: 'value', label: 'Giá trị nhập (nếu thừa)', aliases: ['gia tri', 'thanh tien'], kind: 'money', optional: true }], [items])
  const undo = useRef<CountRow[]>([])
  const upd = (i: number, p: Partial<CountRow>) => setRows(rs => rs && rs.map((r, j) => (j === i ? { ...r, ...p } : r)))
  const diff = (r: CountRow) => { const a = parseMoney(r.actual); return a == null ? null : addMoney([a, '-' + r.bookQty]) }
  const counted = (rows ?? []).filter(r => diff(r) != null)
  const surplus = counted.filter(r => !diff(r)!.startsWith('-') && diff(r) !== '0')
  const shortage = counted.filter(r => diff(r)!.startsWith('-'))
  const create = () => run(async () => {
    if (!warehouseId || stale) return
    const unread = (rows ?? []).find(r => r.actual.trim() && parseMoney(r.actual) == null)   // ô gõ sai không được lặng lẽ coi là chưa đếm
    if (unread) throw new Error(`Số thực tế của ${unread.code} không hợp lệ hoặc có hai cách hiểu. Sửa ô đó rồi lập phiếu.`)
    if (surplus.length && !surplusAcc) { setError(new Error('Chọn TK đối ứng cho hàng thừa.')); return }
    if (shortage.length && !shortAcc) { setError(new Error('Chọn TK đối ứng cho hàng thiếu.')); return }
    const sv = surplus.map(r => parseMoney(r.surplusValue))
    if (sv.some(v => v == null)) { setError(new Error('Hàng thừa phải nhập giá trị nhập.')); return }
    // Một lệnh cho cả hai phiếu: máy chủ lập đủ hoặc không lập phiếu nào, nên bấm lại sau khi lỗi không sinh phiếu trùng.
    const made = surplus.length + shortage.length === 0 ? [] : (await post<StockDoc[]>('/stock-documents/count-adjustment', { warehouseId, countDate: date,
      surplus: surplus.map((r, i) => ({ itemId: r.itemId, quantity: diff(r), amount: sv[i], counterAccountId: surplusAcc })),
      shortage: shortage.map(r => ({ itemId: r.itemId, quantity: diff(r)!.slice(1), counterAccountId: shortAcc })) })).map(d => d.number)
    setInfo(made.length ? `Đã lập phiếu Nháp: ${made.join(', ')}. Ghi sổ ở tab Phiếu kho (${who()} ghi sổ).` : 'Không có chênh lệch, không cần lập phiếu.')
    setRows(null)   // lấy lại tồn sổ sách trước khi kiểm kê tiếp: bấm lần nữa sẽ không lập trùng phiếu
  })
  const wname = warehouses.find(w => w.id === warehouseId)
  // Biên bản in giá trị theo sổ của đúng kho, đúng ngày; người in không xem được giá trị, hoặc còn phiếu chưa tính giá, thì cột giá trị để trống.
  const printForm = async () => {
    const unread = (rows ?? []).find(r => r.actual.trim() && parseMoney(r.actual) == null)
    if (unread) throw new Error(`Số thực tế của ${unread.code} không hợp lệ hoặc có hai cách hiểu. Sửa ô đó rồi in.`)
    const values = await get<SummaryRow[]>(`/reports/inventory-summary?from=${date}&to=${date}`).catch(e => { if (e instanceof ApiError && e.status === 403) return []; throw e })
    const worth = new Map(values.filter(v => v.warehouseCode === wname?.code && v.pendingOutQty === '0').map(v => [v.itemCode, v.closingValue])), data = await loadFormPrint('05-VT', date)
    return { data, form: stockCountForm({ warehouse: wname ? `${wname.code} – ${wname.name}` : '', date, rows: (rows ?? []).map(r => ({ code: r.code, name: r.name, unit: r.unit, bookQty: r.bookQty, bookValue: worth.get(r.code) ?? null, actual: r.actual.trim() ? parseMoney(r.actual) : null, surplusValue: parseMoney(r.surplusValue) })) }, data) }
  }
  return (
    <>
      <div className="toolbar">
        <label>Kho<select value={warehouseId} disabled={busy} onChange={e => { setWarehouseId(e.target.value); setRows(null) }}><option value="">— chọn —</option>{warehouses.map(w => <option key={w.id} value={w.id}>{w.code} – {w.name}</option>)}</select></label>
        <label>Ngày kiểm kê<input type="date" value={date} disabled={busy} onChange={e => setDate(e.target.value)} /></label>
        <button className="primary" disabled={busy || !warehouseId} onClick={load}>Lấy tồn sổ sách</button>
        <FormButtons printLabel="In biên bản" label={`Biên bản kiểm kê kho ${wname?.code ?? ''}`} fileName={`Kiem_ke_kho_${wname?.code ?? ''}_${date}`} disabled={!rows || stale} load={printForm} />
      </div>
      <ErrorBox error={error} />
      {stale && <div className="msg error">Tồn sổ sách đang hiện là của ngày {formatDate(loadedDate)}. Bấm "Lấy tồn sổ sách" để lấy tồn ngày {formatDate(date)}; số thực tế đã nhập được giữ lại.</div>}
      {info && !error && <div className="msg ok">{info}</div>}
      {rows && <div className="panel">
        <div className="scroll"><table className="grid">
          <thead><tr><th>Vật tư</th><th>ĐVT</th><th className="num">Tồn sổ sách</th><th className="num">Thực tế</th><th className="num">Chênh lệch</th><th className="num">Giá trị nhập (nếu thừa)</th></tr></thead>
          <tbody>{rows.map((r, i) => { const d = diff(r); return (
            <tr key={r.code}><td>{r.code} – {r.name}</td><td>{r.unit}</td><td className="num">{formatMoney(r.bookQty)}</td>
              <td><QtyInput className="num" aria-label={`Thực tế ${r.code}`} value={r.actual} onChange={e => upd(i, { actual: e.target.value })} /></td>
              <td className="num" style={{ color: d && d !== '0' ? 'var(--danger)' : undefined }}>{d == null ? '' : formatMoney(d)}</td>
              <td>{d && d !== '0' && !d.startsWith('-') && <MoneyInput aria-label={`Giá trị ${r.code}`} value={r.surplusValue} onChange={e => upd(i, { surplusValue: e.target.value })} />}</td></tr>) })}
            {rows.length === 0 && <tr><td colSpan={6} className="muted">Kho chưa có vật tư phát sinh đến ngày này.</td></tr>}</tbody>
        </table></div>
        <PasteLines key={loads} columns={pasteColumns} disabled={busy || stale} onUndo={() => setRows(undo.current)} onAdd={pasted => { undo.current = rows; setRows(applyCount(rows, pasted, items)) }} />
        <div className="form-row" style={{ marginTop: 8 }}>
          <label>TK đối ứng hàng thừa<AccountSelect accounts={accounts} value={surplusAcc} onChange={setSurplusAcc} ariaLabel="TK hàng thừa" /></label>
          <label>TK đối ứng hàng thiếu<AccountSelect accounts={accounts} value={shortAcc} onChange={setShortAcc} ariaLabel="TK hàng thiếu" /></label>
          <button className="primary" style={{ alignSelf: 'flex-end' }} disabled={busy || stale || counted.length === 0} onClick={create}>Lập phiếu điều chỉnh ({surplus.length} thừa, {shortage.length} thiếu)</button>
        </div>
        <p className="muted">Chỉ các dòng đã nhập số thực tế mới được xử lý. Phiếu ở trạng thái Nháp; hệ thống không tự chọn tài khoản xử lý chênh lệch — chị chọn theo quyết định của hội đồng kiểm kê.</p>
      </div>}
      <PastCounts warehouseId={warehouseId} warehouses={warehouses} items={items} accounts={accounts} reload={info} />
    </>
  )
}

interface SummaryRow extends ItemRow { warehouseCode: string; unit: string; openingQty: string; inQty: string; outQty: string; closingQty: string }

/** Số lượng theo đơn vị quy đổi cố định của vật tư (ví dụ 2 tấn); vật tư không có đơn vị quy đổi cố định thì để trống. */
const altText = (item: Item | undefined, mainQty: string) => {
  if (!item?.altUnit || !item.altFactor) return item?.tracksDryness ? <span className="muted" title="Quy đổi theo độ khô từng thời điểm: xem tab MT / BDMT">BDMT</span> : ''
  const v = toAlt(mainQty, item.altFactor)
  return v == null || v === '0' ? '' : `${formatMoney(v)} ${item.altUnit}`
}

function Summary() {
  const { items } = useStockCatalog()
  const [from, setFrom] = useState(() => navStore.intent?.list?.from ?? today().slice(0, 8) + '01')
  const [to, setTo] = useState(() => navStore.intent?.list?.to ?? today())
  const [account, setAccount] = useState('')   // trống: bảng nhập xuất tồn; chọn tài khoản: bảng tổng hợp chi tiết S11
  const { value: data, ready, load: fetchData } = useFresh<{ rows: SummaryRow[]; recon: { accountCode: string; difference: string; pendingIssueQty: string }[]; head: BookHead }>(`${from}|${to}`)
  const rows = data?.rows, recon = data?.recon ?? []
  const { busy, error, run } = useAction()
  const load = () => run(() => fetchData(async () => {
    const [rows, recon, head] = await Promise.all([get<SummaryRow[]>(`/reports/inventory-summary?from=${from}&to=${to}`), get<{ accountCode: string; difference: string; pendingIssueQty: string }[]>(`/reports/inventory-reconciliation?asOf=${to}`), get<BookHead>(`/reports/book-head?asOf=${to}`)])
    return { rows, recon, head }
  }))
  const codes = [...new Set((rows ?? []).flatMap(r => r.accountCode ?? []))].sort(), book = rows && codes.includes(account) ? itemTotalsBook(rows, account, periodText(from, to)) : null
  const f = (v: string) => (v === '0' ? '' : formatMoney(v))
  return (
    <>
      <div className="toolbar">
        <label>Từ ngày<input type="date" value={from} onChange={e => setFrom(e.target.value)} /></label>
        <label>Đến ngày<input type="date" value={to} onChange={e => setTo(e.target.value)} /></label>
        <button className="primary" onClick={load} disabled={busy}>Xem</button>
        {rows && <label>Mẫu sổ<select value={book ? account : ''} onChange={e => setAccount(e.target.value)}><option value="">Bảng nhập xuất tồn theo kho</option>{codes.map(c => <option key={c} value={c}>S11-DN – Tổng hợp chi tiết tài khoản {c}</option>)}</select></label>}
        {book ? <BookExport book={book} regime={data?.head.regime} fileName={`S11_${account}_${from}_${to}`} sheet="S11-DN" disabled={!ready} />
          : <ExportButton fileName={'NXT_' + from + '_' + to} sheet="Nhập xuất tồn" title="Bảng tổng hợp nhập xuất tồn" subtitle={`Từ ngày ${formatDate(from)} đến ngày ${formatDate(to)}`} disabled={!ready}
          columns={[{ header: 'Kho' }, { header: 'Mã vật tư' }, { header: 'Tên vật tư', width: 30 }, { header: 'ĐVT' }, ...['Tồn đầu SL', 'Tồn đầu GT', 'Nhập SL', 'Nhập GT', 'Xuất SL', 'Xuất GT', 'Tồn cuối SL', 'Tồn cuối GT', 'Chờ tính giá'].map(h => ({ header: h, numeric: true }))]}
          rows={(rows ?? []).map(r => [r.warehouseCode, r.itemCode, r.itemName, r.unit, r.openingQty, r.openingValue, r.inQty, r.inValue, r.outQty, r.outValue, r.closingQty, r.closingValue, r.pendingOutQty])} />}
        <MonthFormButtons name="Phan_bo_vat_lieu" label="Bảng phân bổ vật liệu, dụng cụ" printLabel="In bảng phân bổ vật liệu, dụng cụ" excelLabel="Excel bảng phân bổ" load={async m => { const [t, data] = await Promise.all([get<MaterialPrint>(`/voucher-forms/materials?month=${m}`), loadFormPrint('07-VT', m)]); return { data, form: materialForm(t, data) } }} />
      </div>
      <ErrorBox error={error} />
      {recon.map(r => <div key={r.accountCode} className={`msg ${r.difference === '0' ? 'ok' : 'error'}`}>
        TK {r.accountCode}: {r.difference === '0' ? 'sổ kho khớp sổ cái' : `sổ kho lệch sổ cái ${formatMoney(r.difference)}`}{r.pendingIssueQty !== '0' ? ` · ${formatMoney(r.pendingIssueQty)} đơn vị xuất chờ tính giá cuối tháng` : ''}</div>)}
      {book && <BookTable book={book} />}
      {rows && !book && <div className="scroll"><table className="grid">
        <thead><tr><th>Kho</th><th>Vật tư</th><th>ĐVT</th><th className="num">Tồn đầu SL</th><th className="num">Tồn đầu GT</th><th className="num">Nhập SL</th><th className="num">Nhập GT</th><th className="num">Xuất SL</th><th className="num">Xuất GT</th><th className="num">Tồn cuối SL</th><th className="num" title="Tồn cuối theo đơn vị quy đổi cố định của vật tư (1 đơn vị quy đổi = hệ số × đơn vị chính)">Tồn quy đổi</th><th className="num">Tồn cuối GT</th><th className="num">Chờ tính giá</th></tr></thead>
        <tbody>{rows.map(r => <tr key={r.warehouseCode + r.itemCode}><td>{r.warehouseCode}</td><td>{r.itemCode} – {r.itemName}</td><td>{r.unit}</td>
          {[r.openingQty, r.openingValue, r.inQty, r.inValue, r.outQty, r.outValue, r.closingQty].map((v, i) => <td key={i} className="num">{f(v)}</td>)}
          <td className="num">{altText(items.find(i => i.code === r.itemCode), r.closingQty)}</td>
          {[r.closingValue, r.pendingOutQty].map((v, i) => <td key={i} className="num">{f(v)}</td>)}</tr>)}</tbody>
      </table></div>}
    </>
  )
}

interface IssueCost { documentNumber: string; lineNo: number; itemCode: string; unit: string; warehouseCode: string; method: string; quantity: string; value: string | null; baseQuantity: string; baseValue: string; unitCost: string | null; rounding: string
  layers: { receiptNumber: string | null; receiptDate: string | null; quantity: string; value: string }[]; voucherId: string | null; voucherNumber: string | null }

/** Vì sao dòng xuất có giá này: lớp nhập đã dùng (FIFO) hoặc cơ sở bình quân, phần làm tròn và bút toán sổ cái. */
function IssueCostModal({ cost, onClose }: { cost: IssueCost; onClose: () => void }) {
  return (
    <Modal title={`Giá xuất ${cost.itemCode} – phiếu ${cost.documentNumber}`} onClose={onClose}>
      <p>Kho {cost.warehouseCode}, {METHOD_VI[cost.method] ?? cost.method}. Xuất {formatMoney(cost.quantity)} {cost.unit}{cost.value == null ? ': chưa tính giá, chạy tính giá cuối tháng của kho.' : ` = ${formatMoney(cost.value)}${cost.unitCost ? ` (${formatMoney(cost.unitCost)} một ${cost.unit})` : ''}.`}</p>
      {cost.method === 'Fifo'
        ? <table className="grid"><thead><tr><th>Phiếu nhập</th><th>Ngày</th><th className="num">Lượng lấy ra</th><th className="num">Giá trị</th></tr></thead>
          <tbody>{cost.layers.map((l, i) => <tr key={i}><td>{l.receiptNumber}</td><td>{l.receiptDate ? formatDate(l.receiptDate) : ''}</td><td className="num">{formatMoney(l.quantity)}</td><td className="num">{formatMoney(l.value)}</td></tr>)}</tbody></table>
        : cost.value != null && <p>Cơ sở bình quân {cost.method === 'MonthlyAverage' ? '(tồn đầu kỳ cộng nhập cả kỳ)' : '(tồn ngay trước khi xuất)'}: {formatMoney(cost.baseValue)} ÷ {formatMoney(cost.baseQuantity)} {cost.unit}. Làm tròn {formatMoney(cost.rounding)}.</p>}
      {cost.voucherId && <DoneMsg done={{ text: `Bút toán ${cost.voucherNumber ?? ''}`, links: [voucherLink(cost.voucherId, 'bút toán')] }} />}
    </Modal>
  )
}

function StockCard() {
  const { warehouses, items } = useStockCatalog()
  const [warehouseId, setWarehouseId] = useState('')
  const [itemId, setItemId] = useState('')
  const [from, setFrom] = useState(today().slice(0, 8) + '01')
  const [to, setTo] = useState(today())
  const [form, setForm] = useState<StockForm>('S10-DN')
  const { value: data, ready, load: fetchData } = useFresh<{ stock: StockBook; head: BookHead }>([warehouseId, itemId, from, to].join('|'))
  const [cost, setCost] = useState<IssueCost | null>(null)
  const selItem = items.find(i => i.id === itemId)
  const { busy, error, run } = useAction()
  const load = () => run(() => fetchData(async () => {
    const [stock, head] = await Promise.all([get<StockBook>(`/reports/stock-book?warehouseId=${warehouseId}&itemId=${itemId}&from=${from}&to=${to}`), get<BookHead>(`/reports/book-head?asOf=${to}`)])
    return { stock, head }
  }))
  const book = data && stockBook(form, data.stock, periodText(from, to)), row = (i: number) => data!.stock.rows[i]
  return (
    <>
      <div className="toolbar">
        <label>Kho<select value={warehouseId} onChange={e => setWarehouseId(e.target.value)}><option value="">— chọn —</option>{warehouses.map(w => <option key={w.id} value={w.id}>{w.code}</option>)}</select></label>
        <label>Vật tư<ItemSelect ariaLabel="Vật tư" items={items} value={itemId} onChange={setItemId} /></label>
        <label>Mẫu sổ<select value={form} onChange={e => setForm(e.target.value as StockForm)}>{Object.entries(stockForms).map(([k, name]) => <option key={k} value={k}>{k} – {name}</option>)}</select></label>
        <label>Từ ngày<input type="date" value={from} onChange={e => setFrom(e.target.value)} /></label>
        <label>Đến ngày<input type="date" value={to} onChange={e => setTo(e.target.value)} /></label>
        <button className="primary" onClick={load} disabled={busy || !warehouseId || !itemId}>Xem</button>
        {book && <BookExport book={book} regime={data.head.regime} fileName={`${form.replace('-DN', '')}_${data.stock.warehouseCode}_${data.stock.itemCode}_${from}_${to}`} sheet={form} disabled={!ready} />}
      </div>
      <ErrorBox error={error} />
      {book && <BookTable book={book} extra={[...(selItem?.altUnit ? [{ header: `Tồn quy đổi (${selItem.altUnit})`, cell: (i: number) => altText(selItem, row(i).balanceQty) }] : []),
        { header: 'Giá xuất', cell: i => row(i).documentId && row(i).outQty !== '0' && <button disabled={busy} onClick={() => run(async () => setCost(await get<IssueCost>(`/reports/issue-cost?documentId=${row(i).documentId}&lineNo=${row(i).lineNo}`)))}>Cách tính giá</button> }]} />}
      {cost && <IssueCostModal cost={cost} onClose={() => setCost(null)} />}
    </>
  )
}

interface Run { id: string; warehouseId: string; periodStart: string; status: string; resultJson: string }

function Costing() {
  const { warehouses } = useStockCatalog()
  const [periods, setPeriods] = useState<Period[]>([])
  const [runs, setRuns] = useState<Run[]>([])
  const [warehouseId, setWarehouseId] = useState('')
  const [periodId, setPeriodId] = useState(() => navStore.intent?.periodId ?? '')
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => { setRuns(await get('/costing-runs')); setPeriods(await get('/periods')) }), [run])
  useEffect(() => { load() }, [load])
  const monthly = warehouses.filter(w => w.policies.some(p => p.method === 'MonthlyAverage'))
  return (
    <>
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok">{info}</div>}
      <div className="toolbar">
        <label>Kho (bình quân cuối tháng)<select value={warehouseId} onChange={e => setWarehouseId(e.target.value)}><option value="">— chọn —</option>{monthly.map(w => <option key={w.id} value={w.id}>{w.code} – {w.name}</option>)}</select></label>
        <label>Kỳ<select value={periodId} onChange={e => setPeriodId(e.target.value)}><option value="">— chọn —</option>{periods.map(p => <option key={p.id} value={p.id}>{formatMonth(p.startDate)}{p.status === 'Locked' ? ' (đã khóa)' : ''}</option>)}</select></label>
        <button className="primary" disabled={busy || !warehouseId || !periodId} onClick={() => run(async () => { await post('/costing-runs', { warehouseId, periodId }); setInfo('Đã tính giá và ghi sổ giá vốn xuất kho của kỳ.'); await load() })}>Tính giá</button>
      </div>
      <table className="grid">
        <thead><tr><th>Kỳ</th><th>Kho</th><th>Trạng thái</th><th>Kết quả</th><th /></tr></thead>
        <tbody>{runs.map(r => (
          <tr key={r.id}><td>{formatMonth(r.periodStart)}</td><td>{warehouses.find(w => w.id === r.warehouseId)?.code}</td><td>{r.status === 'Active' ? 'Hiệu lực' : 'Đã hủy'}</td>
            <td style={{ whiteSpace: 'normal' }}>{(JSON.parse(r.resultJson || '[]') as { item: string; issuedQty: number | string; issuedValue: number | string }[])
              .map(x => `${x.item}: xuất ${formatMoney(String(x.issuedQty))} = ${formatMoney(String(x.issuedValue))}`).join('; ')}</td>
            <td>{r.status === 'Active' && <button className="danger" onClick={async () => { const reason = await askText('Lý do hủy lần tính giá:'); if (reason) run(async () => { await post(`/costing-runs/${r.id}/reverse`, { reason }); await load() }) }}>Hủy</button>}</td></tr>))}
          {runs.length === 0 && <tr><td colSpan={5} className="muted">Chưa có lần tính giá nào.</td></tr>}
        </tbody>
      </table>
    </>
  )
}

interface Pending { documentId: string; documentNumber: string; type: string; postingDate: string; lineNo: number; itemCode: string; quantity: string; expectedKind: string }
interface Measurement { id: string; documentId: string; documentNumber: string; lineNo: number; kind: string; measuredMt: string; lineMt: string; drynessPercent: string; bdmt: string; methodCode: string; evidenceType: string; evidenceNo: string; evidenceIssuer: string | null; evidenceDate: string; supersededAt: string | null; supersedeReason: string | null }
interface DrySummary { warehouseCode: string; itemCode: string; openingMt: string; openingBdmt: string; inMt: string; inBdmt: string; outMt: string; outBdmt: string; closingMt: string; closingBdmt: string; unmeasuredInMt: string; unmeasuredOutMt: string; estimatedInBdmt: string; estimatedOutBdmt: string; estimatedClosingBdmt: string; closingDrynessPercent: string | null }

const KIND_VI: Record<string, string> = { Receipt: 'Đo khi nhập', Shipment: 'Đo ở tàu (xuất)', Other: 'Khác' }

/** BDMT = MT × độ khô% / 100 (phương pháp đã được doanh nghiệp phê duyệt). Đo khi nhập và đo ở tàu khi xuất (chứng thư). */
interface DailyRate { id: string; itemId: string; itemCode: string; date: string; drynessPercent: string; note: string | null }

/** Độ khô công bố theo ngày: đơn vị tính phụ BDMT dùng như tỷ giá (ngày không có số thì lấy ngày gần nhất trước đó). */
function DailyRates() {
  const { items } = useStockCatalog()
  const tracked = items.filter(i => i.tracksDryness)
  const [rows, setRows] = useState<DailyRate[]>([])
  const [picked, setItemId] = useState<string | null>(null)
  const itemId = picked ?? tracked[0]?.id ?? ''   // chưa chạm vào ô thì lấy vật tư đầu tiên; đã xóa ô thì phải chọn lại
  const [date, setDate] = useState(today())
  const [pct, setPct] = useState('')
  const [note, setNote] = useState('')
  const { busy, error, setError, run } = useAction()
  const load = useCallback(() => run(async () => setRows(await get('/dryness-rates'))), [run])
  useEffect(() => { load() }, [load])
  const save = () => run(async () => {
    const v = parseMoney(pct)
    if (!v || !itemId) { setError(new Error('Chọn vật tư và nhập độ khô % (dùng dấu phẩy, ví dụ 52,35).')); return }
    await post('/dryness-rates', { itemId, date, drynessPercent: v, note: note || null })
    setPct(''); setNote(''); await load()
  })
  const del = (r: DailyRate) => run(async () => { await api('DELETE', `/dryness-rates/${r.id}`); await load() })
  return (
    <div className="panel">
      <strong>Độ khô theo ngày (đơn vị phụ BDMT, như tỷ giá)</strong>
      <p className="muted">Nhập độ khô công bố hằng ngày. Dòng nhập chưa có kết quả đo được tạm tính BDMT theo độ khô của ngày nhập (ngày không có số lấy ngày gần nhất trước đó). Kết quả đo / chứng thư luôn được ưu tiên. Không ghi sổ cái.</p>
      <ErrorBox error={error} />
      <div className="toolbar">
        <label>Vật tư<ItemSelect ariaLabel="Vật tư" items={tracked} value={itemId} onChange={setItemId} /></label>
        <label>Ngày<input type="date" value={date} onChange={e => setDate(e.target.value)} /></label>
        <label>Độ khô %<QtyInput className="num" size={7} value={pct} onChange={e => setPct(e.target.value)} /></label>
        <label>Ghi chú<input value={note} onChange={e => setNote(e.target.value)} /></label>
        <button className="primary" disabled={busy || tracked.length === 0} onClick={save}>Ghi độ khô</button>
      </div>
      <table className="grid">
        <thead><tr><th>Ngày</th><th>Vật tư</th><th className="num">Độ khô %</th><th>Ghi chú</th><th /></tr></thead>
        <tbody>{rows.slice(0, 60).map(r => <tr key={r.id}><td>{formatDate(r.date)}</td><td>{r.itemCode}</td><td className="num">{formatMoney(r.drynessPercent)}</td><td>{r.note}</td><td><button disabled={busy} onClick={() => del(r)}>Xóa</button></td></tr>)}
          {rows.length === 0 && <tr><td colSpan={5} className="muted">Chưa có độ khô theo ngày.</td></tr>}</tbody>
      </table>
    </div>
  )
}

function Bdmt() {
  const [from, setFrom] = useState(today().slice(0, 8) + '01')
  const [to, setTo] = useState(today())
  const [rows, setRows] = useState<DrySummary[]>([])
  const [pending, setPending] = useState<Pending[]>([])
  const [history, setHistory] = useState<Measurement[]>([])
  const [form, setForm] = useState<Record<string, { dryness: string; evidenceNo: string; issuer: string; date: string; mt: string }>>({})
  const [info, setInfo] = useState('')
  const { busy, error, setError, run } = useAction()
  const load = useCallback(() => run(async () => {
    setRows(await get(`/reports/dryness-summary?from=${from}&to=${to}`))
    setPending(await get('/measurements/pending'))
    setHistory(await get('/measurements'))
  }), [run, from, to])
  useEffect(() => { load() }, [load])
  const key = (p: Pending) => `${p.documentId}:${p.lineNo}`
  const f = (p: Pending) => form[key(p)] ?? { dryness: '', evidenceNo: '', issuer: '', date: p.postingDate, mt: '' }
  const setF = (p: Pending, patch: Partial<ReturnType<typeof f>>) => setForm(s => ({ ...s, [key(p)]: { ...f(p), ...patch } }))

  const save = (p: Pending) => run(async () => {
    const v = f(p)
    const dryness = parseMoney(v.dryness)
    const mt = v.mt ? parseMoney(v.mt) : null
    if (!dryness || (v.mt && !mt)) { setError(new Error('Độ khô / MT không hợp lệ (dùng dấu phẩy cho phần thập phân, ví dụ 52,35).')); return }
    const r = await post<{ bdmt: string }>('/measurements', {
      documentId: p.documentId, lineNo: p.lineNo, drynessPercent: dryness, evidenceType: p.expectedKind === 'Shipment' ? 'Certificate' : 'InternalReport',
      evidenceNo: v.evidenceNo, evidenceDate: v.date, evidenceIssuer: v.issuer || null, measuredMt: mt, note: null,
    })
    setInfo(`${p.documentNumber} dòng ${p.lineNo}: ${formatMoney(r.bdmt)} BDMT.`)
    await load()
  })

  const supersede = async (m: Measurement) => {
    const a = await askForm({ title: 'Thay kết quả đo độ khô', fields: [
      { key: 'dryness', type: 'quantity', label: 'Độ khô (%) mới', initial: m.drynessPercent.replace('.', ','), check: v => (parseMoney(v) ? null : 'Độ khô không hợp lệ.') },
      { key: 'evidenceNo', label: 'Số chứng thư / phiếu đo mới', initial: m.evidenceNo }, { key: 'reason', label: 'Lý do thay thế' }] })
    if (!a) return
    const dryness = parseMoney(a.dryness)!, { evidenceNo, reason } = a
    run(async () => {
      await post(`/measurements/${m.id}/supersede`, {
        reason, measurement: { documentId: m.documentId, lineNo: m.lineNo, drynessPercent: dryness, evidenceType: m.evidenceType, evidenceNo, evidenceDate: m.evidenceDate, evidenceIssuer: m.evidenceIssuer, measuredMt: m.measuredMt, note: null },
      })
      setInfo(`Đã thay thế kết quả đo ${m.documentNumber} dòng ${m.lineNo}.`)
      await load()
    })
  }

  const n = (v: string) => (v === '0' ? '' : formatMoney(v))
  return (
    <>
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok">{info}</div>}
      <div className="toolbar">
        <label>Từ ngày<input type="date" value={from} onChange={e => setFrom(e.target.value)} /></label>
        <label>Đến ngày<input type="date" value={to} onChange={e => setTo(e.target.value)} /></label>
        <button onClick={() => load()} disabled={busy}>Xem</button>
        <span className="muted">BDMT = MT × độ khô % ÷ 100 · không tự hạch toán chênh lệch BDMT</span>
      </div>
      <div className="panel">
        <strong>Tồn MT / BDMT</strong>
        <div className="scroll"><table className="grid">
          <thead><tr><th>Kho</th><th>Vật tư</th><th className="num">Đầu MT</th><th className="num">Đầu BDMT</th><th className="num">Nhập MT</th><th className="num">Nhập BDMT</th><th className="num">Xuất MT</th><th className="num">Xuất BDMT</th><th className="num">Cuối MT</th><th className="num">Cuối BDMT (đã đo)</th><th className="num" title="Tồn BDMT gồm cả phần xuất, chuyển kho chưa đo được tính tạm theo độ khô bình quân của kho lúc xuất">Cuối BDMT (kể cả tạm tính)</th><th className="num">Độ khô bình quân tồn %</th><th className="num">MT chưa có kết quả đo</th></tr></thead>
          <tbody>{rows.map(r => <tr key={r.warehouseCode + r.itemCode}><td>{r.warehouseCode}</td><td>{r.itemCode}</td>
            {[r.openingMt, r.openingBdmt, r.inMt, r.inBdmt, r.outMt, r.outBdmt, r.closingMt, r.closingBdmt].map((v, i) => <td key={i} className="num">{n(v)}</td>)}
            <td className="num" title={r.estimatedOutBdmt !== '0' ? `Xuất tạm tính ${formatMoney(r.estimatedOutBdmt)} BDMT theo bình quân thời điểm` : undefined}>{n(r.estimatedClosingBdmt)}{r.estimatedOutBdmt !== '0' || r.estimatedInBdmt !== '0' ? ' *' : ''}</td>
            <td className="num">{r.closingDrynessPercent == null ? '' : formatMoney(r.closingDrynessPercent)}</td>
            <td className="num">{n(r.unmeasuredInMt)}{r.unmeasuredOutMt !== '0' ? ` / xuất ${formatMoney(r.unmeasuredOutMt)}` : ''}</td></tr>)}</tbody>
        </table></div>
        {rows.some(r => r.estimatedOutBdmt !== '0' || r.estimatedInBdmt !== '0') && <p className="muted">* Có phần tạm tính: xuất và chuyển kho chưa có kết quả đo được tính BDMT theo <b>độ khô bình quân thời điểm</b> của kho lúc xuất (BDMT tồn ÷ MT tồn); hàng chuyển kho mang đúng BDMT đó sang kho nhận. Có chứng thư hoặc kết quả đo thì số đo thay số tạm tính. Không ghi sổ cái.</p>}
      </div>
      <div className="panel">
        <strong>Chờ kết quả đo / chứng thư ({pending.length})</strong>
        <div className="scroll"><table className="grid">
          <thead><tr><th>Ngày</th><th>Phiếu</th><th>Vật tư</th><th className="num">MT trên phiếu</th><th>Loại đo</th><th>Độ khô %</th><th>MT theo chứng thư</th><th>Số chứng thư / phiếu đo</th><th>Đơn vị giám định</th><th>Ngày</th><th /></tr></thead>
          <tbody>{pending.map(p => (
            <tr key={key(p)}><td>{formatDate(p.postingDate)}</td><td>{p.documentNumber}/{p.lineNo}</td><td>{p.itemCode}</td><td className="num">{formatMoney(p.quantity)}</td><td>{KIND_VI[p.expectedKind]}</td>
              <td><QtyInput className="num" aria-label="Độ khô %" size={6} value={f(p).dryness} onChange={e => setF(p, { dryness: e.target.value })} /></td>
              <td><QtyInput className="num" aria-label="MT theo chứng thư" size={8} placeholder="= phiếu" value={f(p).mt} onChange={e => setF(p, { mt: e.target.value })} /></td>
              <td><input aria-label="Số chứng thư" value={f(p).evidenceNo} onChange={e => setF(p, { evidenceNo: e.target.value })} placeholder={p.expectedKind === 'Shipment' ? 'Chứng thư (bắt buộc)' : 'Phiếu đo'} /></td>
              <td><input aria-label="Đơn vị giám định" value={f(p).issuer} onChange={e => setF(p, { issuer: e.target.value })} /></td>
              <td><input type="date" aria-label="Ngày chứng từ" value={f(p).date} onChange={e => setF(p, { date: e.target.value })} /></td>
              <td><button className="primary" disabled={busy} onClick={() => save(p)}>Ghi nhận</button></td></tr>))}
            {pending.length === 0 && <tr><td colSpan={11} className="muted">Không có dòng chờ kết quả đo.</td></tr>}
          </tbody>
        </table></div>
      </div>
      <div className="panel">
        <strong>Lịch sử kết quả đo</strong>
        <div className="scroll"><table className="grid">
          <thead><tr><th>Phiếu</th><th>Loại</th><th className="num">MT</th><th className="num">Độ khô %</th><th className="num">BDMT</th><th>Chứng từ</th><th>Trạng thái</th><th /></tr></thead>
          <tbody>{history.map(m => (
            <tr key={m.id} style={m.supersededAt ? { opacity: .6 } : undefined}><td>{m.documentNumber}/{m.lineNo}</td><td>{KIND_VI[m.kind]}</td>
              <td className="num">{formatMoney(m.measuredMt)}{m.measuredMt !== m.lineMt ? ` (phiếu ${formatMoney(m.lineMt)})` : ''}</td>
              <td className="num">{formatMoney(m.drynessPercent)}</td><td className="num">{formatMoney(m.bdmt)}</td>
              <td>{m.evidenceType === 'Certificate' ? 'Chứng thư' : 'Phiếu đo'} {m.evidenceNo}{m.evidenceIssuer ? ` · ${m.evidenceIssuer}` : ''} · {formatDate(m.evidenceDate)}</td>
              <td>{m.supersededAt ? `Đã thay thế: ${m.supersedeReason}` : 'Hiệu lực'}</td>
              <td>{!m.supersededAt && <button onClick={() => supersede(m)}>Thay thế</button>}</td></tr>))}
          </tbody>
        </table></div>
      </div>
    </>
  )
}