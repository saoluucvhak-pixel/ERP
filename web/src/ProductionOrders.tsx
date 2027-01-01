import { ExportButton } from './common'
import { choices } from './active'
import { cappedNote } from './listpages'
import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { get, post, put } from './api'
import { askText } from './ask'
import { ErrorBox, FlowStrip, DoneMsg } from './common'
import { navStore } from './nav'
import { useAction } from './hooks'
import { doneOf, type DoneOf, type Info } from './done'
import { focusRowProps, useOpenTarget, intentTab } from './opentarget'
import { addMoney, formatDate, formatMoney, optionalQuantity, parseMoney, subMoney, today } from './money'
import { PeriodCostingView } from './Production'
import { who } from './approval'
import { QtyInput } from './QtyInput'
import { MoneyInput } from './MoneyInput'
import { ItemSelect } from './ItemSelect'
import { PasteLines } from './PasteLines'
import type { PasteColumn } from './pastetable'
import { enterMoves } from './enternav'
import { useFormShortcuts } from './shortcuts'
import { confirmDiscard, confirmLeave, useDraftGuard, useUnsavedGuard } from './unsaved'
import { SmartFilter } from './SmartFilter'
import { useListFilter } from './serverlist'
import { useGroups } from './groupdata'
import { CostCenterSelect } from './CostCenterSelect'
import { useCostCenters } from './costcenters'
import { lineLots, tracksLots, typedQuantity, type LotPick } from './lots'
import { LotField } from './LotField'

interface Item { id: string; code: string; name: string; unit: string; tracksLot?: boolean; tracksSerial?: boolean }
interface Warehouse { id: string; code: string; name: string }
interface CostObject { id: string; code: string; name: string; itemId: string }
interface Bom { id: string; itemId: string; itemCode: string; itemName: string; note: string | null; lines: { rawItemId: string; rawCode: string; rawName: string; unit: string; quantityPerUnit: string; scrapRate: string }[] }
interface WorkCenter { id: string; code: string; name: string; laborRatePerHour: string; overheadRatePerHour: string; isActive: boolean }
type OrderStatus = 'Draft' | 'Released' | 'InProgress' | 'Completed' | 'Closed' | 'Cancelled'
interface Order { id: string; number: string; itemId: string; itemCode: string; itemName: string; unit: string; plannedQuantity: string; actualQuantity: string | null; plannedStart: string; completedDate: string | null; status: OrderStatus; totalCost: string; unitCost: string; receiptDocumentId: string | null; note: string | null; warehouseId?: string | null }
interface Requirement { rawItemId: string; code: string; name: string; unit: string; required: string; issued: string; remaining: string; onHand: string; shortage: string }
interface Confirmation { id: string; workDate: string; workCenterCode: string; workCenterName: string; laborHours: string; machineHours: string; laborCost: string; overheadCost: string; note: string | null; voided: boolean; voidReason: string | null }
interface Issue { stockDocumentId: string; number: string; status: string; date: string; kind: 'MaterialIssue' | 'MaterialReturn' | 'Output' | 'ScrapRecovery'; quantity: string | null; value: string | null }
interface Returnable { rawItemId: string; code: string; name: string; unit: string; quantity: string; value: string | null; lots?: LotPick[] | null }
interface Usage { rawItemId: string; code: string; name: string; unit: string; standardQuantity: string; issuedQuantity: string; variance: string; cost: string }
interface ExplodedRow { level: number; parentCode: string; itemId: string; code: string; name: string; unit: string; required: string; isSemiFinished: boolean }
interface ExplodedMaterial { itemId: string; code: string; name: string; unit: string; required: string; onHand: string; reserved: string; available: string; shortage: string }
interface Explosion { code: string; name: string; unit: string; quantity: string; levels: ExplodedRow[]; materials: ExplodedMaterial[] }
interface Sheet { quantity: number | string; quantityIsActual: boolean; materialCost: string; laborCost: string; overheadCost: string; totalCost: string; unitCost: string; materials: Usage[]; laborHours: string; machineHours: string; scrapRecovery?: string }

const STATUS_VI: Record<OrderStatus, string> = { Draft: 'Đang lập', Released: 'Đã ban hành', InProgress: 'Đang sản xuất', Completed: 'Đã hoàn thành, chờ ghi sổ nhập kho', Closed: 'Đã đóng', Cancelled: 'Đã hủy' }
const DOC_VI: Record<string, string> = { Draft: 'Nháp', Posted: 'Đã ghi sổ', Reversed: 'Đã đảo', Cancelled: 'Đã hủy' }
const KIND_VI = { MaterialIssue: 'Xuất nguyên vật liệu', MaterialReturn: 'Trả nguyên vật liệu thừa', Output: 'Nhập thành phẩm từng đợt', ScrapRecovery: 'Nhập phế liệu thu hồi' }
const STEPS = [{ key: 'Draft', label: 'Lập' }, { key: 'Released', label: 'Ban hành' }, { key: 'InProgress', label: 'Sản xuất' }, { key: 'Completed', label: 'Hoàn thành' }, { key: 'Closed', label: 'Đóng' }]

/** Chu trình sản xuất (tài liệu thiết kế chu trình sản xuất): định mức → lệnh sản xuất → xuất nguyên vật liệu → báo công → nhập thành phẩm và giá thành. */
export function ProductionView() {
  const [tab, showTab] = useState(() => intentTab(['orders', 'master', 'period'], 'orders'))
  const setTab = async (t: typeof tab) => { if (t !== tab && await confirmLeave()) showTab(t) }
  return (
    <>
      <div className="toolbar">
        <h2>Sản xuất</h2>
        <button className={tab === 'orders' ? 'primary' : ''} onClick={() => setTab('orders')}>Lệnh sản xuất</button>
        <button className={tab === 'master' ? 'primary' : ''} onClick={() => setTab('master')}>Định mức &amp; tổ xưởng</button>
        <button className={tab === 'period' ? 'primary' : ''} onClick={() => setTab('period')}>Giá thành cuối kỳ</button>
      </div>
      {tab === 'orders' && <Orders />}
      {tab === 'master' && <Master />}
      {tab === 'period' && <PeriodCostingView />}
    </>
  )
}

function useMaster() {
  const [items, setItems] = useState<Item[]>([])
  const [warehouses, setWarehouses] = useState<Warehouse[]>([])
  const [objects, setObjects] = useState<CostObject[]>([])
  const [boms, setBoms] = useState<Bom[]>([])
  const [centers, setCenters] = useState<WorkCenter[]>([])
  const load = useCallback(async () => {
    setItems(await get<Item[]>('/items')); setWarehouses(await get<Warehouse[]>('/warehouses')); setObjects(await get<CostObject[]>('/production/cost-objects'))
    setBoms(await get<Bom[]>('/production/boms')); setCenters(await get<WorkCenter[]>('/production/work-centers'))
  }, [])
  return { items, warehouses, objects, boms, centers, load }
}

const blankOrder = () => ({ itemId: '', costObjectId: '', warehouseId: '', qty: '', start: today(), note: '', costCenterId: '' })

function Orders() {
  const centers = useCostCenters()
  const m = useMaster()
  const [orders, setOrders] = useState<Order[]>([])
  const openId = useOpenTarget('productionOrder')
  const [sel, setSel] = useState<string | null>(openId ?? null)
  const [form, setForm] = useState(blankOrder)
  const [info, setInfo] = useState<Info>(null)
  const { busy, error, run, setError } = useAction()
  const [dirty, markSaved] = useDraftGuard(form)
  const detailDirty = useRef(false)   // khung chi tiết của lệnh đang chọn còn số chưa ghi
  const load = useCallback(() => run(async () => { await m.load(); setOrders(await get<Order[]>('/production/orders')) }), [run, m.load])  // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(() => { load() }, [load])
  const act = (msg: DoneOf, fn: () => Promise<unknown>) => run(async () => { const r = await fn(); setInfo(doneOf(msg, r)); await load() })
  const ask = (q: string) => askText(q)
  const order = orders.find(o => o.id === sel) ?? null
  const itemGroups = useGroups('Item')
  const lf = useListFilter('production-orders', orders, {
    text: o => `${o.number} ${o.itemCode} ${o.itemName} ${o.note ?? ''}`, date: o => o.plannedStart, selects: { status: (o, v) => o.status === v, group: (o, v) => itemGroups.inGroup(o.itemId, v) },
    chips: { running: o => o.status === 'Released' || o.status === 'InProgress' },
  }, { keep: o => o.id === sel })
  const count = (s: OrderStatus) => orders.filter(o => o.status === s).length
  // Một thành phẩm có thể có nhiều đối tượng tính giá thành (nhiều dây chuyền): chỉ tự điền khi có đúng một.
  const objectsOf = (itemId: string) => m.objects.filter(o => o.itemId === itemId)
  const onlyObject = (itemId: string) => { const l = objectsOf(itemId); return l.length === 1 ? l[0].id : '' }
  const fgItems = m.boms.map(b => m.items.find(i => i.id === b.itemId)).filter((i): i is Item => !!i)
  const pick = async (id: string) => { if (id !== sel && await confirmDiscard(detailDirty.current)) setSel(id) }
  const save = async () => {
    const qty = parseMoney(form.qty)
    if (!form.itemId || !form.costObjectId || !form.warehouseId) { setError(new Error('Chọn thành phẩm, đối tượng tính giá thành và kho.')); return }
    if (!qty) { setError(new Error('Số lượng kế hoạch không hợp lệ.')); return }
    if (!await confirmDiscard(detailDirty.current)) return   // lập xong sẽ chuyển sang lệnh mới
    act(`Đã lập lệnh sản xuất; ${who()} ban hành.`, async () => {
      const o = await post<{ id: string }>('/production/orders', { itemId: form.itemId, costObjectId: form.costObjectId, warehouseId: form.warehouseId, plannedQuantity: qty, plannedStart: form.start, note: form.note || null, costCenterId: form.costCenterId || null })
      const next = { ...form, qty: '', note: '' }
      setSel(o.id); setForm(next); markSaved(next)
    })
  }
  useFormShortcuts({ busy, save: () => { if (dirty) void save() }, close: async () => { if (dirty && await confirmDiscard(true)) { const next = blankOrder(); setForm(next); markSaved(next) } } })

  return (
    <>
      <FlowStrip steps={[
        { label: 'Lập kế hoạch sản xuất và định mức nguyên vật liệu', journal: false, count: `${m.boms.length} thành phẩm có định mức` },
        { label: 'Ban hành lệnh sản xuất', journal: false, count: `${count('Draft')} lệnh chờ ban hành` },
        { label: 'Xuất nguyên vật liệu (phiếu kho, đối ứng TK dở dang)', journal: true, screen: 'stock', count: `${count('Released') + count('InProgress')} lệnh đang chạy` },
        { label: 'Báo công: giờ nhân công, giờ máy', journal: false },
        { label: 'Nhập thành phẩm và phân bổ chi phí chế biến → giá thành', journal: true, count: `${count('Completed')} lệnh chờ ghi sổ nhập kho` },
        { label: 'Đóng lệnh', journal: false },
      ]} />
      <ErrorBox error={error} />
      {!error && <DoneMsg done={info} />}

      <section className="panel" onKeyDown={enterMoves}>
        <h3>Lập lệnh sản xuất</h3>
        <div className="form-row">
          <label>Thành phẩm (đã có định mức)<ItemSelect ariaLabel="Thành phẩm (đã có định mức)" items={choices(fgItems, form.itemId)} value={form.itemId} onChange={id => setForm({ ...form, itemId: id, costObjectId: onlyObject(id) })} /></label>
          <label>Đối tượng tính giá thành<select value={form.costObjectId} onChange={e => setForm({ ...form, costObjectId: e.target.value })}>
            <option value="">— chọn —</option>{m.objects.filter(o => !form.itemId || o.itemId === form.itemId).map(o => <option key={o.id} value={o.id}>{o.code} – {o.name}</option>)}</select></label>
          {form.itemId && !form.costObjectId && objectsOf(form.itemId).length > 1 && <span className="muted">Thành phẩm này có {objectsOf(form.itemId).length} đối tượng tính giá thành, chọn đúng đối tượng của lệnh này.</span>}
          <label>Kho<select value={form.warehouseId} onChange={e => setForm({ ...form, warehouseId: e.target.value })}>
            <option value="">— chọn —</option>{choices(m.warehouses).map(w => <option key={w.id} value={w.id}>{w.code} – {w.name}</option>)}</select></label>
          <label>Số lượng kế hoạch<QtyInput inputMode="decimal" value={form.qty} onChange={e => setForm({ ...form, qty: e.target.value })} /></label>
          <label>Ngày bắt đầu<input type="date" value={form.start} onChange={e => setForm({ ...form, start: e.target.value })} /></label>
          {centers.length > 0 && <label title="Bộ phận nhận chi phí nguyên vật liệu xuất cho lệnh. Để trống thì theo bộ phận của kho.">Bộ phận<CostCenterSelect centers={centers} value={form.costCenterId} onChange={id => setForm({ ...form, costCenterId: id })} empty="— theo kho —" /></label>}
          <label>Ghi chú<input value={form.note} onChange={e => setForm({ ...form, note: e.target.value })} /></label>
          <button className="primary" title="Phím tắt Ctrl+S" disabled={busy || !form.itemId || !form.costObjectId || !form.warehouseId} onClick={save}>Lập lệnh</button>
        </div>
      </section>

      <SmartFilter label="Lệnh sản xuất" dateLabel="ngày bắt đầu" allDates {...lf.bar} note={cappedNote(orders.length)} placeholder="Tìm số lệnh, thành phẩm, ghi chú"
        selects={[{ key: 'status', label: 'Trạng thái', options: Object.entries(STATUS_VI).map(([value, label]) => ({ value, label })) }, ...(itemGroups.options.length ? [{ key: 'group', label: 'Nhóm vật tư', options: itemGroups.options }] : [])]}
        chips={[{ key: 'running', label: 'Đang chạy', count: count('Released') + count('InProgress') }]} />
      <div className="scroll"><table className="grid">
        <thead><tr><th>Số lệnh</th><th>Thành phẩm</th><th className="num">Kế hoạch</th><th className="num">Thực nhập</th><th>Bắt đầu</th><th>Trạng thái</th><th className="num">Giá thành</th><th className="num">Giá thành đơn vị</th></tr></thead>
        <tbody>{lf.shown.map(o => <tr key={o.id} {...(o.id === openId && o.id !== sel ? focusRowProps(o.id, openId) : { className: o.id === sel ? 'selected' : '' })} style={{ cursor: 'pointer' }} onClick={() => pick(o.id)}>
          <td>{o.number}</td><td>{o.itemCode} – {o.itemName}</td><td className="num">{formatMoney(o.plannedQuantity)} {o.unit}</td><td className="num">{o.actualQuantity ? `${formatMoney(o.actualQuantity)} ${o.unit}` : ''}</td>
          <td>{formatDate(o.plannedStart)}</td><td>{STATUS_VI[o.status]}</td><td className="num">{o.status === 'Completed' || o.status === 'Closed' ? formatMoney(o.totalCost) : ''}</td><td className="num">{o.status === 'Completed' || o.status === 'Closed' ? formatMoney(o.unitCost) : ''}</td></tr>)}
          {orders.length > 0 && lf.shown.length === 0 && <tr><td colSpan={8} className="muted">{lf.empty}</td></tr>}
          {orders.length === 0 && <tr><td colSpan={8} className="muted">Chưa có lệnh sản xuất. Lập định mức ở tab &quot;Định mức &amp; tổ xưởng&quot; trước.</td></tr>}</tbody>
      </table></div>

      {order && <OrderDetail key={order.id} order={order} centers={m.centers} items={m.items} busy={busy} act={act} ask={ask} onError={setError} dirtyRef={detailDirty} />}
    </>
  )
}

function OrderDetail({ order: o, centers, items, busy, act, ask, onError, dirtyRef }: { dirtyRef: { current: boolean }; order: Order; centers: WorkCenter[]; items: Item[]; busy: boolean; act: (msg: DoneOf, fn: () => Promise<unknown>) => void; ask: (q: string) => Promise<string | null>; onError: (e: unknown) => void }) {
  const [reqs, setReqs] = useState<Requirement[]>([])
  const [confs, setConfs] = useState<Confirmation[]>([])
  const [issues, setIssues] = useState<Issue[]>([])
  const [sheet, setSheet] = useState<Sheet | null>(null)
  const [conf, setConf] = useState({ centerId: '', date: today(), labor: '', machine: '', note: '' })
  const [actual, setActual] = useState('')
  const [returnable, setReturnable] = useState<Returnable[]>([])
  const [back, setBack] = useState<Record<string, string>>({})
  const [batch, setBatch] = useState('')
  const [docDate, setDocDate] = useState(today())
  const [scrap, setScrap] = useState({ itemId: '', quantity: '', value: '', lots: '' })
  // Ô lô, số sê-ri (chỉ vật tư theo dõi lô, số sê-ri): xuất nguyên vật liệu theo từng vật tư, trả nguyên vật liệu, thành phẩm nhập đợt, phần nhập lúc hoàn thành.
  const [issueLots, setIssueLots] = useState<Record<string, string>>({})
  const [backLots, setBackLots] = useState<Record<string, string>>({})
  const [batchLots, setBatchLots] = useState('')
  const [actualLots, setActualLots] = useState('')
  const itemOf = (id: string) => items.find(i => i.id === id)
  const product = itemOf(o.itemId)
  const toIssue = reqs.filter(r => r.remaining !== '0' && !r.remaining.startsWith('-'))
  useEffect(() => {
    let stop = false
    Promise.all([get<Requirement[]>(`/production/orders/${o.id}/requirements`), get<Confirmation[]>(`/production/orders/${o.id}/confirmations`), get<Issue[]>(`/production/orders/${o.id}/issues`), get<Sheet>(`/production/orders/${o.id}/cost-sheet`), get<Returnable[]>(`/production/orders/${o.id}/returnable`)])
      .then(([r, c, i, s, b]) => { if (!stop) { setReqs(r); setConfs(c); setIssues(i); setSheet(s); setReturnable(b) } }).catch(onError)
    return () => { stop = true }
  }, [o.id, o.status, o.totalCost, busy, onError])
  const running = o.status === 'Released' || o.status === 'InProgress'
  const lotCol = running && toIssue.some(r => tracksLots(itemOf(r.rawItemId)))
  const dirty = running && [conf.labor, conf.machine, conf.note, batch, actual, scrap.quantity, scrap.value, scrap.lots, batchLots, actualLots, ...Object.values(back), ...Object.values(backLots), ...Object.values(issueLots)].some(v => v.trim())
  useUnsavedGuard(dirty)
  useEffect(() => { dirtyRef.current = dirty; return () => { dirtyRef.current = false } }, [dirtyRef, dirty])
  const received = addMoney(issues.filter(i => i.kind === 'Output' && i.status === 'Posted').map(i => i.quantity ?? '0'))
  const made = (text: string) => (d: { id: string; number: string }) => ({ text: `${text} ${d.number} (nháp); ghi sổ ở màn Kho.`, links: [{ label: `Mở ${d.number}`, screen: 'stock', intent: { stockTab: 'docs' as const, open: { type: 'stockDocument' as const, id: d.id } } }] })
  return (
    <section className="panel">
      <div className="toolbar"><strong>{o.number}</strong><span className="muted">{o.itemCode} – {o.itemName} · kế hoạch {formatMoney(o.plannedQuantity)} {o.unit}</span></div>
      <div className="statusbar" role="group" aria-label="Trạng thái lệnh">
        {STEPS.map((s, i) => { const idx = STEPS.findIndex(x => x.key === o.status); return <span key={s.key} className={`step${o.status === 'Cancelled' ? '' : i < idx ? ' done' : i === idx ? ' current' : ''}`}>{s.label}</span> })}
        {o.status === 'Cancelled' && <span className="step stopped">Đã hủy</span>}
        <span className="actions">
          {o.status === 'Draft' && <button className="primary" disabled={busy} onClick={() => act(`Đã ban hành ${o.number}.`, () => post(`/production/orders/${o.id}/release`))}>Ban hành</button>}
          {(o.status === 'Draft' || o.status === 'Released') && <button className="danger" disabled={busy} onClick={async () => { const reason = await ask('Lý do hủy lệnh:'); if (reason) act(`Đã hủy ${o.number}.`, () => post(`/production/orders/${o.id}/cancel`, { reason })) }}>Hủy</button>}
          {o.status === 'Completed' && <button className="primary" disabled={busy} onClick={() => act(`Đã đóng ${o.number}.`, () => post(`/production/orders/${o.id}/close`))}>Đóng lệnh</button>}
        </span>
      </div>

      <h4>Nhu cầu nguyên vật liệu theo định mức</h4>
      <div className="scroll"><table className="grid"><thead><tr><th>Nguyên vật liệu</th><th className="num">Cần theo định mức</th><th className="num">Đã xuất</th><th className="num">Còn phải xuất</th><th className="num">Tồn kho</th><th className="num">Thiếu</th>{lotCol && <th title="Vật tư theo số sê-ri phải ghi số; vật tư theo lô để trống thì lúc ghi sổ tự chọn lô hạn gần nhất">Lô, số sê-ri xuất</th>}</tr></thead>
        <tbody>{reqs.map(r => <tr key={r.rawItemId}><td>{r.code} – {r.name}</td><td className="num">{formatMoney(r.required)} {r.unit}</td><td className="num">{formatMoney(r.issued)}</td><td className="num">{formatMoney(r.remaining)}</td><td className="num">{formatMoney(r.onHand)}</td>
          <td className="num" style={{ color: r.shortage !== '0' ? 'var(--danger)' : undefined }}>{r.shortage !== '0' ? formatMoney(r.shortage) : ''}</td>
          {lotCol && <td>{(it => it && tracksLots(it) && toIssue.includes(r) && <LotField item={it} use="issue" label={`Lô, số sê-ri xuất ${r.code}`} quantity={r.remaining} value={issueLots[r.rawItemId] ?? ''}
            onChange={v => setIssueLots(x => ({ ...x, [r.rawItemId]: v }))} suggest={o.warehouseId ? { warehouseId: o.warehouseId, date: today() } : null} disabled={busy} onError={onError} />)(itemOf(r.rawItemId))}</td>}</tr>)}</tbody></table></div>

      <h4>Phiếu kho của lệnh</h4>
      <table className="grid"><thead><tr><th>Phiếu kho</th><th>Loại</th><th>Ngày</th><th className="num">Thành phẩm</th><th>Trạng thái</th></tr></thead>
        <tbody>{issues.map(i => <tr key={i.stockDocumentId}><td><a href="#kho" onClick={e => { e.preventDefault(); navStore.go?.('stock', undefined, { stockTab: 'docs', open: { type: 'stockDocument', id: i.stockDocumentId } }) }}>{i.number}</a></td><td>{KIND_VI[i.kind]}</td><td>{formatDate(i.date)}</td><td className="num">{i.quantity ? `${formatMoney(i.quantity)} ${o.unit}` : ''}</td><td>{DOC_VI[i.status] ?? i.status}{i.status === 'Draft' ? ' — ghi sổ ở màn Kho' : ''}</td></tr>)}
          {issues.length === 0 && <tr><td colSpan={5} className="muted">Chưa xuất nguyên vật liệu.</td></tr>}</tbody></table>
      {running && <div className="toolbar"><button disabled={busy || reqs.every(r => r.remaining === '0')} onClick={() => act((d: { id: string; number: string }) => ({ text: `Đã lập phiếu xuất nguyên vật liệu ${d.number} (nháp) theo phần còn phải xuất; ghi sổ ở màn Kho.`, links: [{ label: `Mở ${d.number}`, screen: 'stock', intent: { stockTab: 'docs', open: { type: 'stockDocument', id: d.id } } }] }), async () => {
        const lots = toIssue.flatMap(r => { const l = lineLots(issueLots[r.rawItemId] ?? '', itemOf(r.rawItemId), r.remaining, 'issue', `Lô, số sê-ri xuất ${r.code}`); return l ? [{ itemId: r.rawItemId, lots: l }] : [] })
        const d = await post(`/production/orders/${o.id}/issues`, { date: today(), lines: null, lots }); setIssueLots({}); return d
      })}>Lập phiếu xuất nguyên vật liệu theo định mức</button></div>}

      {o.status === 'InProgress' && <div className="form-row">
        <label>Ngày phiếu<input type="date" aria-label="Ngày phiếu trả và phiếu nhập từng đợt" value={docDate} onChange={e => setDocDate(e.target.value)} /></label>
        <label>Thành phẩm nhập đợt này ({o.unit})<QtyInput inputMode="decimal" value={batch} onChange={e => setBatch(e.target.value)} /></label>
        {tracksLots(product) && <label>{product!.tracksSerial ? 'Số sê-ri thành phẩm' : 'Lô thành phẩm'}<LotField item={product!} use="receipt" label="Lô, số sê-ri thành phẩm nhập đợt này" quantity={null} value={batchLots} onChange={setBatchLots} disabled={busy} /></label>}
        <button disabled={busy || !batch} title="Nhập theo giá thành kế hoạch; khi hoàn thành lệnh, các đợt được đưa về giá thành thực tế" onClick={() => {
          const q = parseMoney(batch)
          if (!q) { onError(new Error('Số lượng nhập đợt này không hợp lệ.')); return }
          act(made('Đã lập phiếu nhập thành phẩm'), async () => {
            const lots = lineLots(batchLots, product, q, 'receipt', 'Lô, số sê-ri thành phẩm nhập đợt này')
            const d = await post(`/production/orders/${o.id}/outputs`, { quantity: q, date: docDate, lots }); setBatch(''); setBatchLots(''); return d
          })
        }}>Nhập thành phẩm một đợt</button></div>}
      {o.status === 'InProgress' && returnable.length > 0 && <details><summary>Trả nguyên vật liệu thừa về kho</summary>
        <table className="grid"><thead><tr><th>Nguyên vật liệu</th><th className="num">Còn trả được</th><th className="num">Giá trị theo giá đã xuất</th><th className="num">Trả lại</th>{returnable.some(r => tracksLots(itemOf(r.rawItemId))) && <th>Lô, số sê-ri trả</th>}</tr></thead>
          <tbody>{returnable.map(r => <tr key={r.rawItemId}><td>{r.code} – {r.name}</td><td className="num">{formatMoney(r.quantity)} {r.unit}</td><td className="num">{r.value === null ? 'chưa tính giá xuất' : formatMoney(r.value)}</td>
            <td className="num"><QtyInput className="num" aria-label={`Trả lại ${r.code}`} disabled={r.value === null} value={back[r.rawItemId] ?? ''} onChange={e => setBack({ ...back, [r.rawItemId]: e.target.value })} /></td>
            {returnable.some(x => tracksLots(itemOf(x.rawItemId))) && <td>{(it => it && tracksLots(it) && <LotField item={it} use="return" label={`Lô, số sê-ri trả ${r.code}`} quantity={typedQuantity(back[r.rawItemId] ?? '')} options={r.lots}
              value={backLots[r.rawItemId] ?? ''} onChange={v => setBackLots(x => ({ ...x, [r.rawItemId]: v }))} disabled={busy || r.value === null} />)(itemOf(r.rawItemId))}</td>}</tr>)}</tbody></table>
        <button disabled={busy || !Object.values(back).some(v => v.trim())} onClick={() => {
          act(made('Đã lập phiếu trả nguyên vật liệu'), async () => {
            const lines = Object.entries(back).filter(([, v]) => v.trim()).map(([rawItemId, v]) => {
              const code = returnable.find(r => r.rawItemId === rawItemId)?.code ?? '', quantity = optionalQuantity(v, `Trả lại ${code}`)
              if (!quantity) throw new Error(`Số lượng trả lại ${code} không hợp lệ.`)
              return { rawItemId, quantity, lots: lineLots(backLots[rawItemId] ?? '', itemOf(rawItemId), quantity, 'return', `Lô, số sê-ri trả ${code}`) }
            })
            const d = await post(`/production/orders/${o.id}/returns`, { lines, date: docDate }); setBack({}); setBackLots({}); return d
          })
        }}>Lập phiếu trả nguyên vật liệu</button></details>}
      {o.status === 'InProgress' && <details><summary>Nhập phế liệu, sản phẩm phụ thu hồi</summary>
        <p className="muted">Giá trị thu hồi ước tính ghi Có dở dang của lệnh, trừ khỏi giá thành thành phẩm; không tính vào sản lượng thành phẩm.</p>
        <div className="form-row">
          <label>Phế liệu<ItemSelect ariaLabel="Phế liệu thu hồi" items={choices(items.filter(i => i.id !== o.itemId), scrap.itemId)} value={scrap.itemId} onChange={id => setScrap({ ...scrap, itemId: id })} /></label>
          <label>Số lượng<QtyInput inputMode="decimal" value={scrap.quantity} onChange={e => setScrap({ ...scrap, quantity: e.target.value })} /></label>
          <label>Giá trị thu hồi ước tính<MoneyInput value={scrap.value} onChange={e => setScrap({ ...scrap, value: e.target.value })} /></label>
          {(it => it && tracksLots(it) && <label>{it.tracksSerial ? 'Số sê-ri' : 'Lô'}<LotField item={it} use="receipt" label="Lô, số sê-ri phế liệu" quantity={null} value={scrap.lots} onChange={v => setScrap({ ...scrap, lots: v })} disabled={busy} /></label>)(itemOf(scrap.itemId))}
          <button disabled={busy || !scrap.itemId || !scrap.quantity || !scrap.value} onClick={() => {
            const quantity = parseMoney(scrap.quantity), value = parseMoney(scrap.value)
            if (!quantity || !value) { onError(new Error('Số lượng hoặc giá trị thu hồi không hợp lệ.')); return }
            act(made('Đã lập phiếu nhập phế liệu thu hồi'), async () => {
              const lots = lineLots(scrap.lots, itemOf(scrap.itemId), quantity, 'receipt', 'Lô, số sê-ri phế liệu')
              const d = await post(`/production/orders/${o.id}/scrap`, { lines: [{ itemId: scrap.itemId, quantity, value, lots }], date: docDate }); setScrap({ itemId: '', quantity: '', value: '', lots: '' }); return d
            })
          }}>Lập phiếu nhập phế liệu</button></div></details>}

      <h4>Báo công</h4>
      <div className="scroll"><table className="grid"><thead><tr><th>Ngày</th><th>Tổ xưởng</th><th className="num">Giờ công</th><th className="num">Giờ máy</th><th className="num">CP nhân công</th><th className="num">CP máy, SXC</th><th>Ghi chú</th><th /></tr></thead>
        <tbody>{confs.map(c => <tr key={c.id} style={{ opacity: c.voided ? 0.5 : 1, textDecoration: c.voided ? 'line-through' : undefined }}><td>{formatDate(c.workDate)}</td><td>{c.workCenterCode} – {c.workCenterName}</td><td className="num">{c.laborHours}</td><td className="num">{c.machineHours}</td>
          <td className="num">{formatMoney(c.laborCost)}</td><td className="num">{formatMoney(c.overheadCost)}</td><td>{c.voided ? `Đã hủy: ${c.voidReason}` : c.note ?? ''}</td>
          <td>{running && !c.voided && <button disabled={busy} onClick={async () => { const reason = await ask('Lý do hủy báo công:'); if (reason) act('Đã hủy báo công.', () => post(`/production/confirmations/${c.id}/void`, { reason })) }}>Hủy</button>}</td></tr>)}
          {confs.length === 0 && <tr><td colSpan={8} className="muted">Chưa có báo công.</td></tr>}</tbody></table></div>
      {running && <div className="form-row">
        <label>Tổ xưởng<select value={conf.centerId} onChange={e => setConf({ ...conf, centerId: e.target.value })}><option value="">— chọn —</option>{centers.filter(c => c.isActive).map(c => <option key={c.id} value={c.id}>{c.code} – {c.name}</option>)}</select></label>
        <label>Ngày<input type="date" value={conf.date} onChange={e => setConf({ ...conf, date: e.target.value })} /></label>
        <label>Giờ nhân công<QtyInput inputMode="decimal" value={conf.labor} onChange={e => setConf({ ...conf, labor: e.target.value })} /></label>
        <label>Giờ máy<QtyInput inputMode="decimal" value={conf.machine} onChange={e => setConf({ ...conf, machine: e.target.value })} /></label>
        <label>Ghi chú<input value={conf.note} onChange={e => setConf({ ...conf, note: e.target.value })} /></label>
        <button disabled={busy || !conf.centerId || (!conf.labor && !conf.machine)} onClick={() => {
          const labor = parseMoney(conf.labor || '0'); const machine = parseMoney(conf.machine || '0')
          if (labor == null || machine == null) { onError(new Error('Số giờ không hợp lệ.')); return }
          act('Đã ghi nhận báo công.', async () => { await post(`/production/orders/${o.id}/confirmations`, { workCenterId: conf.centerId, date: conf.date, laborHours: labor, machineHours: machine, note: conf.note || null }); setConf({ ...conf, labor: '', machine: '', note: '' }) })
        }}>Ghi nhận báo công</button></div>}

      {sheet && <>
        <h4>Giá thành {sheet.quantityIsActual ? '(đã chốt)' : '(tạm tính theo số lượng kế hoạch)'}</h4>
        <ExportButton showCurrency fileName={'Gia_thanh_' + o.number} sheet="Chi phí lệnh" title="Thẻ giá thành lệnh sản xuất"
          subtitle={o.number + ' · ' + o.itemCode + (sheet.quantityIsActual ? ' · Đã chốt' : ' · Tạm tính')}
          columns={[{ header: 'Khoản mục' }, { header: 'Số tiền', numeric: true }]}
          rows={[['Nguyên vật liệu', sheet.materialCost], ['Nhân công', sheet.laborCost], ['Máy và chi phí chung', sheet.overheadCost], ['Phế liệu thu hồi', sheet.scrapRecovery && sheet.scrapRecovery !== '0' ? '-' + sheet.scrapRecovery : '0']]}
          totals={[[ 'Tổng cộng', sheet.totalCost ]]}
          sections={[{ name: 'Giá thành đơn vị', columns: [{ header: 'Sản lượng', numeric: true }, { header: 'ĐVT' }, { header: 'Giá thành đơn vị', numeric: true }],
            rows: [[String(sheet.quantity), o.unit, sheet.unitCost]] },
          { name: 'Định mức và thực tế', columns: [{ header: 'Mã' }, { header: 'Vật tư' }, { header: 'ĐVT' }, { header: 'Định mức', numeric: true }, { header: 'Thực tế', numeric: true }, { header: 'Chênh lệch', numeric: true }, { header: 'Chi phí', numeric: true }],
            rows: sheet.materials.filter(m => m.issuedQuantity !== '0' || m.standardQuantity !== '0').map(m => [m.code, m.name, m.unit, m.standardQuantity, m.issuedQuantity, m.variance, m.cost]) }].filter(s => s.rows.length)} />
        <table className="grid"><thead><tr><th>Khoản mục</th><th className="num">Số tiền</th></tr></thead>
          <tbody>
            <tr><td>Nguyên vật liệu trực tiếp</td><td className="num">{formatMoney(sheet.materialCost)}</td></tr>
            <tr><td>Nhân công trực tiếp ({sheet.laborHours} giờ)</td><td className="num">{formatMoney(sheet.laborCost)}</td></tr>
            <tr><td>Máy và sản xuất chung ({sheet.machineHours} giờ máy)</td><td className="num">{formatMoney(sheet.overheadCost)}</td></tr>
            {sheet.scrapRecovery && sheet.scrapRecovery !== '0' && <tr><td>Trừ phế liệu thu hồi đã nhập kho</td><td className="num">−{formatMoney(sheet.scrapRecovery)}</td></tr>}
          </tbody>
          <tfoot><tr><td><b>Tổng chi phí dồn vào dở dang</b></td><td className="num"><b>{formatMoney(sheet.totalCost)}</b></td></tr>
            <tr><td><b>Giá thành đơn vị</b> (÷ {formatMoney(String(sheet.quantity))} {o.unit})</td><td className="num"><b>{formatMoney(sheet.unitCost)}</b></td></tr></tfoot></table>
        {sheet.materials.some(u => u.issuedQuantity !== '0' || u.standardQuantity !== '0') && <table className="grid"><thead><tr><th>Nguyên vật liệu</th><th className="num">Theo định mức</th><th className="num">Thực xuất</th><th className="num">Chênh lệch</th><th className="num">Giá trị xuất</th></tr></thead>
          <tbody>{sheet.materials.map(u => <tr key={u.rawItemId}><td>{u.code} – {u.name}</td><td className="num">{formatMoney(u.standardQuantity)}</td><td className="num">{formatMoney(u.issuedQuantity)}</td>
            <td className="num" style={{ color: u.variance.startsWith('-') || u.variance === '0' ? undefined : 'var(--danger)' }}>{formatMoney(u.variance)}</td><td className="num">{formatMoney(u.cost)}</td></tr>)}</tbody></table>}
      </>}

      {o.status === 'InProgress' && <div className="form-row">
        <label>{received !== '0' ? `Tổng thành phẩm của cả lệnh, gồm ${formatMoney(received)} đã nhập` : 'Số lượng thành phẩm thực nhập'} ({o.unit})<QtyInput inputMode="decimal" value={actual} onChange={e => setActual(e.target.value)} /></label>
        {tracksLots(product) && <label title="Lô, số sê-ri của phần thành phẩm nhập thêm lúc hoàn thành (tổng trừ các đợt đã nhập)">{product!.tracksSerial ? 'Số sê-ri phần nhập thêm' : 'Lô phần nhập thêm'}<LotField item={product!} use="receipt" label="Lô, số sê-ri thành phẩm nhập lúc hoàn thành" quantity={null} value={actualLots} onChange={setActualLots} disabled={busy} /></label>}
        <button className="primary" disabled={busy || !actual} title="Ghi Nhật ký phân bổ chi phí chế biến và lập phiếu nhập thành phẩm Nháp" onClick={() => {
          const q = parseMoney(actual)
          if (!q) { onError(new Error('Số lượng thực nhập không hợp lệ.')); return }
          const extra = subMoney(q, received)
          act(q === received ? `Đã hoàn thành ${o.number}; thành phẩm đã nhập đủ theo các đợt.` : `Đã hoàn thành ${o.number}; phiếu nhập thành phẩm nháp chờ ${who()} ghi sổ ở màn Kho.`, async () => {
            // Phần nhập thêm lúc hoàn thành mới có lô; đã nhập đủ qua các đợt thì không gửi lô (máy chủ báo nếu có).
            const lots = extra === '0' || extra.startsWith('-') ? null : lineLots(actualLots, product, extra, 'receipt', 'Lô, số sê-ri thành phẩm nhập lúc hoàn thành')
            await post(`/production/orders/${o.id}/complete`, { actualQuantity: q, date: today(), lots }); setActualLots('')
          })
        }}>Hoàn thành lệnh</button>
        <span className="muted">Cần mọi phiếu kho của lệnh đã ghi sổ và nguyên vật liệu đã có giá xuất. Các đợt đã nhập được đưa về cùng giá thành thực tế: phần còn tồn vào tồn kho, phần đã xuất vào giá vốn.</span></div>}
    </section>
  )
}

interface BomLine { rawItemId: string; qty: string; scrap: string }
const blankLine = (): BomLine => ({ rawItemId: '', qty: '', scrap: '0' })
const usedLine = (l: BomLine) => !!l.rawItemId || !!l.qty.trim()
const blankCenter = () => ({ code: '', name: '', labor: '', overhead: '' })

function Master() {
  const m = useMaster()
  const [bomItem, setBomItem] = useState('')
  const [lines, setLines] = useState<BomLine[]>([blankLine()])
  const [bomNote, setBomNote] = useState('')
  const [wc, setWc] = useState(blankCenter)
  const [explode, setExplode] = useState({ itemId: '', quantity: '' })
  const [exploded, setExploded] = useState<Explosion | null>(null)
  const [info, setInfo] = useState<Info>(null)
  const { busy, error, run, setError } = useAction()
  const load = useCallback(() => run(async () => { await m.load() }), [run, m.load])  // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(() => { load() }, [load])
  const act = (msg: DoneOf, fn: () => Promise<unknown>) => run(async () => { const r = await fn(); setInfo(doneOf(msg, r)); await load() })
  const [bomDirty, markBom] = useDraftGuard([bomItem, lines, bomNote])
  const [wcDirty, markCenter] = useDraftGuard(wc)
  const show = (item: string, ls: BomLine[], note: string) => { setBomItem(item); setLines(ls); setBomNote(note); markBom([item, ls, note]) }
  const edit = async (b: Bom) => { if (await confirmDiscard(bomDirty)) show(b.itemId, b.lines.map(l => ({ rawItemId: l.rawItemId, qty: formatMoney(l.quantityPerUnit), scrap: formatMoney(l.scrapRate) })), b.note ?? '') }
  const showCenter = (next: typeof wc) => { setWc(next); markCenter(next) }
  const editCenter = async (c: WorkCenter) => { if (await confirmDiscard(wcDirty)) showCenter({ code: c.code, name: c.name, labor: formatMoney(c.laborRatePerHour), overhead: formatMoney(c.overheadRatePerHour) }) }
  const saveBom = () => {
    const list = lines.filter(usedLine), noItem = lines.findIndex(l => !l.rawItemId && usedLine(l))
    const parsed = list.map(l => ({ rawItemId: l.rawItemId, quantityPerUnit: parseMoney(l.qty), scrapRate: parseMoney(l.scrap || '0') }))
    if (!bomItem || list.length === 0) { setError(new Error('Chọn thành phẩm và nhập ít nhất một nguyên vật liệu.')); return }
    if (noItem >= 0) { setError(new Error(`Dòng ${noItem + 1}: chưa chọn nguyên vật liệu.`)); return }
    if (parsed.some(l => l.quantityPerUnit == null || l.scrapRate == null)) { setError(new Error('Số lượng hoặc tỷ lệ hao hụt không hợp lệ.')); return }
    act('Đã lưu định mức.', async () => { await put(`/production/boms/${bomItem}`, { lines: parsed, note: bomNote || null }); show(bomItem, list, bomNote) })
  }
  const saveCenter = () => {
    const l = parseMoney(wc.labor || '0'); const o = parseMoney(wc.overhead || '0')
    if (!wc.code || !wc.name) { setError(new Error('Nhập mã và tên tổ xưởng.')); return }
    if (l == null || o == null) { setError(new Error('Đơn giá không hợp lệ.')); return }
    act('Đã lưu tổ xưởng.', async () => { await post('/production/work-centers', { id: m.centers.find(c => c.code === wc.code)?.id ?? null, code: wc.code, name: wc.name, laborRatePerHour: l, overheadRatePerHour: o, isActive: true }); showCenter(blankCenter()) })
  }
  const setLine = (i: number, p: Partial<BomLine>) => setLines(lines.map((x, j) => (j === i ? { ...x, ...p } : x)))
  const addLine = () => setLines(ls => [...ls, blankLine()])
  // Hai khung trên cùng màn: Ctrl+S và Esc tác động lên khung đang nhập dở, định mức trước.
  useFormShortcuts({ busy, addLine, save: () => { if (bomDirty) saveBom(); else if (wcDirty) saveCenter() },
    close: async () => { if ((bomDirty || wcDirty) && await confirmDiscard(true)) { if (bomDirty) show('', [blankLine()], ''); else showCenter(blankCenter()) } } })
  const undo = useRef<BomLine[]>([])
  const rawItems = useMemo(() => m.items.filter(i => i.id !== bomItem), [m.items, bomItem])
  const pasteColumns = useMemo<PasteColumn[]>(() => [
    { key: 'item', label: 'Mã nguyên vật liệu', aliases: ['ma vat tu', 'nguyen vat lieu', 'vat tu', 'ma hang', 'ma'], kind: 'code', codes: choices(rawItems), unique: true },
    { key: 'qty', label: 'Số lượng / 1 đơn vị TP', aliases: ['so luong', 'sl', 'dinh muc', 'so luong / 1 dv'], kind: 'quantity' },
    { key: 'scrap', label: 'Hao hụt %', aliases: ['hao hut', 'ty le hao hut', 'hao hut cho phep (%)'], kind: 'rate', optional: true }], [rawItems])
  return (
    <>
      <ErrorBox error={error} />
      {!error && <DoneMsg done={info} />}
      <section className="panel" aria-label="Soạn định mức" onKeyDown={enterMoves}>
        <h3>Định mức nguyên vật liệu <span className="muted">· số lượng nguyên vật liệu cho 1 đơn vị thành phẩm và tỷ lệ hao hụt cho phép; mỗi thành phẩm một định mức hiện hành, sửa được và có nhật ký kiểm toán</span></h3>
        <div className="form-row">
          <label>Thành phẩm<ItemSelect ariaLabel="Thành phẩm" items={choices(m.items, bomItem)} value={bomItem} onChange={setBomItem} /></label>
          <label>Ghi chú<input value={bomNote} onChange={e => setBomNote(e.target.value)} /></label>
        </div>
        {lines.map((l, i) => <div className="form-row" key={i}>
          <label>Nguyên vật liệu<ItemSelect ariaLabel="Nguyên vật liệu" items={choices(rawItems, l.rawItemId)} value={l.rawItemId} onChange={id => setLine(i, { rawItemId: id })} /></label>
          <label>Số lượng / 1 đơn vị TP<QtyInput inputMode="decimal" value={l.qty} onChange={e => setLine(i, { qty: e.target.value })} /></label>
          <label>Hao hụt cho phép (%)<QtyInput inputMode="decimal" value={l.scrap} onChange={e => setLine(i, { scrap: e.target.value })} /></label>
          {lines.length > 1 && <button onClick={() => setLines(lines.filter((_, j) => j !== i))}>Bỏ dòng</button>}
        </div>)}
        <div className="toolbar">
          <button title="Phím tắt Insert" onClick={addLine}>Thêm nguyên vật liệu</button>
          <PasteLines columns={pasteColumns} disabled={busy} onUndo={() => setLines(undo.current)} onAdd={rows => { undo.current = lines
            setLines([...lines.filter(usedLine), ...rows.map(r => ({ rawItemId: r.cells.item.value, qty: r.cells.qty.value, scrap: r.cells.scrap.value || '0' }))]) }} />
          <button className="primary" title="Phím tắt Ctrl+S" disabled={busy || !bomItem || !lines.some(usedLine)} onClick={saveBom}>Lưu định mức</button></div>
        <table className="grid"><thead><tr><th>Thành phẩm</th><th>Nguyên vật liệu</th><th className="num">Số lượng / 1 ĐV</th><th className="num">Hao hụt %</th><th /></tr></thead>
          <tbody>{m.boms.flatMap(b => b.lines.map((l, i) => <tr key={b.id + l.rawItemId}><td>{i === 0 ? `${b.itemCode} – ${b.itemName}` : ''}</td><td>{l.rawCode} – {l.rawName}</td><td className="num">{l.quantityPerUnit} {l.unit}</td><td className="num">{l.scrapRate}</td>
            <td>{i === 0 && <button onClick={() => edit(b)}>Sửa</button>}</td></tr>))}
            {m.boms.length === 0 && <tr><td colSpan={5} className="muted">Chưa có định mức.</td></tr>}</tbody></table>
      </section>
      <section className="panel" aria-label="Nổ định mức nhiều cấp">
        <h3>Nổ định mức nhiều cấp <span className="muted">· bán thành phẩm có định mức riêng thì nổ tiếp đến vật tư gốc; so nhu cầu với tồn khả dụng (tồn thực trừ hàng đang giữ cho đơn)</span></h3>
        <div className="form-row">
          <label>Thành phẩm<ItemSelect ariaLabel="Thành phẩm cần nổ định mức" items={choices(m.items.filter(i => m.boms.some(b => b.itemId === i.id)), explode.itemId)} value={explode.itemId} onChange={id => setExplode({ ...explode, itemId: id })} /></label>
          <label>Sản lượng kế hoạch<QtyInput inputMode="decimal" value={explode.quantity} onChange={e => setExplode({ ...explode, quantity: e.target.value })} /></label>
          <button disabled={busy || !explode.itemId || !explode.quantity} onClick={() => {
            const q = parseMoney(explode.quantity)
            if (!q) { setError(new Error('Sản lượng kế hoạch không hợp lệ.')); return }
            run(async () => setExploded(await get<Explosion>(`/production/boms/${explode.itemId}/explode?quantity=${encodeURIComponent(q)}`)))
          }}>Nổ định mức</button></div>
        {exploded && <>
          <h4>{exploded.code} – {exploded.name}: {formatMoney(exploded.quantity)} {exploded.unit}</h4>
          <table className="grid"><thead><tr><th className="num">Cấp</th><th>Của</th><th>Vật tư</th><th className="num">Nhu cầu</th><th>Loại</th></tr></thead>
            <tbody>{exploded.levels.map((l, i) => <tr key={i}><td className="num">{l.level}</td><td>{l.parentCode}</td><td style={{ paddingLeft: `${(l.level - 1) * 1.2}em` }}>{l.code} – {l.name}</td><td className="num">{formatMoney(l.required)} {l.unit}</td><td>{l.isSemiFinished ? 'Bán thành phẩm' : 'Vật tư gốc'}</td></tr>)}</tbody></table>
          <div className="scroll"><table className="grid"><thead><tr><th>Vật tư gốc</th><th className="num">Tổng nhu cầu</th><th className="num">Tồn thực</th><th className="num">Đang giữ</th><th className="num">Tồn khả dụng</th><th className="num">Thiếu</th></tr></thead>
            <tbody>{exploded.materials.map(x => <tr key={x.itemId}><td>{x.code} – {x.name}</td><td className="num">{formatMoney(x.required)} {x.unit}</td><td className="num">{formatMoney(x.onHand)}</td><td className="num">{formatMoney(x.reserved)}</td><td className="num">{formatMoney(x.available)}</td>
              <td className="num" style={{ color: x.shortage !== '0' ? 'var(--danger)' : undefined }}>{x.shortage !== '0' ? formatMoney(x.shortage) : ''}</td></tr>)}</tbody></table></div>
        </>}
      </section>
      <section className="panel">
        <h3>Tổ xưởng <span className="muted">· đơn giá nhân công và máy + sản xuất chung theo giờ, chốt vào từng báo công</span></h3>
        <div className="form-row">
          <label>Mã<input value={wc.code} onChange={e => setWc({ ...wc, code: e.target.value.toUpperCase() })} /></label>
          <label>Tên<input value={wc.name} onChange={e => setWc({ ...wc, name: e.target.value })} /></label>
          <label>Đơn giá nhân công / giờ<MoneyInput value={wc.labor} onChange={e => setWc({ ...wc, labor: e.target.value })} /></label>
          <label>Đơn giá máy, SXC / giờ<MoneyInput value={wc.overhead} onChange={e => setWc({ ...wc, overhead: e.target.value })} /></label>
          <button className="primary" disabled={busy || !wc.code || !wc.name} onClick={saveCenter}>Lưu tổ xưởng</button></div>
        <table className="grid"><thead><tr><th>Mã</th><th>Tên</th><th className="num">Nhân công / giờ</th><th className="num">Máy, SXC / giờ</th><th /></tr></thead>
          <tbody>{m.centers.map(c => <tr key={c.id}><td>{c.code}</td><td>{c.name}</td><td className="num">{formatMoney(c.laborRatePerHour)}</td><td className="num">{formatMoney(c.overheadRatePerHour)}</td>
            <td><button onClick={() => editCenter(c)}>Sửa</button></td></tr>)}
            {m.centers.length === 0 && <tr><td colSpan={5} className="muted">Chưa có tổ xưởng.</td></tr>}</tbody></table>
      </section>
      <p className="muted">Vai trò tài khoản cần ánh xạ ở Thiết lập để hoàn thành lệnh có báo công: PROD_LABOR_APPLIED (nhân công phân bổ) và PROD_OVERHEAD_APPLIED (máy, sản xuất chung phân bổ). Tài khoản do kế toán trưởng chọn, chưa seed số hiệu pháp lý.</p>
    </>
  )
}
