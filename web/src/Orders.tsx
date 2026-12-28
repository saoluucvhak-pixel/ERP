import { choices } from './active'
import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { get, post, put } from './api'
import { askText } from './ask'
import { DoneMsg, ErrorBox, PartnerSelect, FlowStrip } from './common'
import { useAction, useCatalog } from './hooks'
import { navStore } from './nav'
import type { Done } from './done'
import { confirmDiscard, useDraftGuard } from './unsaved'
import { usePermission } from './perms'
import { reserveText, type ReserveLine } from './reserve'
import { keptOf, orderEditLines, type Editing, type OrderEditLine, type SavedOrderLine } from './draftedit'
import { useOpenTarget, useSourceRef } from './opentarget'
import { useFresh, useResetOnChange } from './fresh'
import { addTerms, applyTerm, contractProblem, contractTermsProblem, orderCurrencyOf, termDiscounted, unlinkContract, type ContractTerm, type OrderLineDraft } from './orderLines'
import { useCurrencies } from './currencies'
import { formatDate, formatMoney, optionalRate, parseMoney, today } from './money'
import { SmartFilter } from './SmartFilter'
import { ListTail } from './ListTail'
import { useCounts, useServerList, type ListPage } from './serverlist'
import { groupSelects, useGroups } from './groupdata'
import { OrderFlowPanel, OrderWorklist } from './OrderFlow'
import { Who } from './approval'
import { QtyInput } from './QtyInput'
import { PriceInput } from './MoneyInput'
import { DraftTotalsLine } from './DraftTotalsLine'
import { ItemSelect } from './ItemSelect'
import { draftTotals } from './linetotals'
import { useFormShortcuts } from './shortcuts'
import { confirmOrderNotDuplicate } from './suspects'
import { enterMoves } from './enternav'
import { PasteLines } from './PasteLines'
import type { PasteColumn } from './pastetable'

export interface Order { id: string; rowVersion: number; number: string; kind: string; partnerId: string; contractId?: string | null; contractNo: string | null; currency?: string | null; expectedDate?: string | null; orderDate: string; description: string; overDeliveryTolerancePercent: string; status: string; statusReason: string | null; lines: SavedOrderLine[] }
interface Item { id: string; code: string; name: string; unit: string; tracksDryness: boolean }
interface FulfilLine { lineNo: number; itemCode: string; ordered: string; basis: string; unitPrice: string; stockPosted: string; stockDraft: string; bdmt: string; invoiced: string; invoicedAmount: string; returnedQty: string; returnedAmount: string; outstanding: string }
interface Fulfil { number: string; status: string; lines: FulfilLine[]; invoices: { invoiceId: string; number: string; invoiceSeries: string; invoiceNo: string; purpose: string; total: string; settled: string; open: string }[] }
interface SalesCheck { orderId: string; number: string; partnerName: string; creditLimit: string | null; creditCheckApplied: boolean; creditCheckNote: string | null; currentBalance: string; overdueAmount: string
  orderValue: string; balanceAfter: string; exceedsCredit: boolean; anyShortage: boolean; lines: { lineNo: number; itemCode: string; itemName: string; unit: string; ordered: string; onHand: string; shortfall: string }[] }
interface ContractRef { id: string; code: string; name: string; kind: string; category: 'Quantity' | 'Value' | 'Standard'; partnerId: string; currency: string; effectiveDate: string; expirationDate: string; status: string; expired: boolean }
const typed = (l: OrderLineDraft) => !!(l.itemId || l.qty.trim() || l.price.trim())
const emptyLine = (): OrderLineDraft => ({ itemId: '', qty: '', basis: 'Bdmt', price: '', vat: '', disc: '' })

/** Loại tiền để trống là VND (đồng tiền hạch toán); đơn kế thừa hợp đồng lấy loại tiền của hợp đồng. */
const blankHead = () => ({ partnerId: '', contractNo: '', orderDate: today(), description: '', tolerance: '0', currency: null as string | null, expectedDate: null as string | null })

const STATUS_VI: Record<string, string> = { Draft: 'Nháp', Confirmed: 'Đã xác nhận', Closed: 'Đã đóng', Cancelled: 'Đã hủy' }

/** Đơn mua / đơn bán: kiểm soát số lượng nhận/giao (có dung sai) và theo dõi đơn → phiếu kho → hóa đơn → thanh toán. */
export function OrdersView() {
  const { partners } = useCatalog()
  const currencies = useCurrencies()
  const [items, setItems] = useState<Item[]>([])
  // Chiều bán / mua do phân hệ đang mở quyết định (Bán hàng → đơn bán, Mua hàng → đơn mua); hai chu trình không còn lẫn trong một màn.
  const [kind] = useState<'Sales' | 'Purchase'>(() => navStore.kind ?? 'Sales')
  const [head, setHead] = useState(blankHead)
  const [lines, setLines] = useState<OrderEditLine[]>([emptyLine()])
  const [dirty, markSaved] = useDraftGuard([head, lines])
  const [editing, setEditing] = useState<Editing | null>(null)
  const form = useRef<HTMLDivElement>(null)
  const [detail, setDetail] = useState<Fulfil | null>(null)
  const openId = useOpenTarget('order')
  const [flowId, setFlowId] = useState<string | null>(openId ?? null)
  const [done, setDone] = useState<Done | null>(null)
  const setInfo = (text: string) => setDone({ text })
  const [contracts, setContracts] = useState<ContractRef[]>([])
  const partnerGroups = useGroups('Partner'), itemGroups = useGroups('Item')
  const fetchPage = useCallback((w: Record<string, string>, skip: number, take: number, after?: string) => {
    const { chip, status, ...rest } = w
    return get<ListPage<Order>>(`/orders?${new URLSearchParams({ ...rest, ...(status ? { status } : {}), ...(chip === 'byContract' ? { byContract: 'true' } : chip ? { status: chip } : {}), page: String(Math.floor(skip / take) + 1), pageSize: String(take), ...(after ? { after } : {}) })}`)
  }, [])
  const fetchOne = useCallback((id: string) => get<Order>(`/orders/${id}`), [])
  const orders = useServerList<Order>({ id: 'orders', extra: { kind }, fetchPage, fetchOne })
  const { where, reload } = orders
  // Dải quy trình đếm mọi ngày; nút lọc nhanh đếm theo ngày, nhóm và ô tìm đang chọn.
  const [counts, countAll] = useCounts('Draft,Confirmed,Closed', useCallback(async (chip: string) => (await fetchPage({ kind, chip }, 0, 1)).total, [fetchPage, kind]))
  const [chipCounts, countChips] = useCounts('Draft,Confirmed,byContract', useCallback(async (chip: string) => (await fetchPage({ ...where, status: '', chip }, 0, 1)).total, [fetchPage, where]))
  const load = useCallback(async () => { await Promise.all([reload(), countAll(), countChips()]) }, [reload, countAll, countChips])
  const [contractId, setContractId] = useState('')
  // Điều khoản của đúng hợp đồng đang chọn: đổi sang hợp đồng khác khi mạng chậm thì phản hồi của hợp đồng trước bị bỏ.
  const { value: termsView, ready: termsReady, load: loadTerms } = useFresh<{ lines: ContractTerm[] }>(`${contractId}|${editing?.id ?? ''}`)
  const contractLines = contractId ? termsView?.lines ?? [] : []
  const contract = contracts.find(c => c.id === contractId)
  const fromContract = useSourceRef('contract')
  const { busy, error, setError, run } = useAction()
  /** Gắn / đổi / bỏ hợp đồng: mã và đối tác lấy theo hợp đồng; giá, thuế và lượng của hợp đồng trước bị xóa, phần tự nhập được giữ. */
  const attachContract = useCallback((c: ContractRef | undefined, had: boolean) => {
    setLines(unlinkContract); setContractId(c?.id ?? '')
    setHead(h => ({ ...h, partnerId: c ? c.partnerId : had ? '' : h.partnerId, contractNo: c ? c.code : had ? '' : h.contractNo, currency: c ? orderCurrencyOf(c.currency) : h.currency }))
  }, [])
  const pickContract = (id: string) => attachContract(contracts.find(x => x.id === id), !!contractId)
  // Đổi chiều mua/bán: bỏ hợp đồng đang chọn ngay trong lần dựng đó; danh sách của chiều cũ về muộn thì bỏ qua.
  useResetOnChange(kind, () => { setContracts([]); setContractId('') })
  const applied = useRef(false)
  useEffect(() => {
    let live = true
    get<ContractRef[]>(`/contracts?kind=${kind}&usable=true`).then(all => {
      if (!live) return
      setContracts(all)
      // Mở từ màn Hợp đồng: áp hợp đồng nguồn đúng một lần, ngay khi danh sách về.
      if (!fromContract || applied.current) return
      applied.current = true
      const source = all.find(c => c.id === fromContract.id)
      if (source) attachContract(source, false)
      else setError(new Error('Hợp đồng vừa chọn không còn hiệu lực nên không lập đơn kế thừa được.'))
    }).catch(() => { if (live) setContracts([]) })
    return () => { live = false }
  }, [kind, fromContract, attachContract, setError])
  useEffect(() => { get<Item[]>('/items').then(setItems).catch(() => setItems([])) }, [])
  const refreshTerms = useCallback(() => { if (contractId) loadTerms(() => get<{ lines: ContractTerm[] }>(`/contracts/${contractId}${editing ? `?editingOrder=${editing.id}` : ''}`)).catch(setError) }, [contractId, editing, loadTerms, setError])
  useEffect(() => { refreshTerms() }, [refreshTerms])
  const undo = useRef<OrderEditLine[]>([])
  const pasteColumns = useMemo<PasteColumn[]>(() => [
    { key: 'item', label: 'Mã vật tư', aliases: ['ma hang', 'vat tu', 'ma'], kind: 'code', codes: items }, { key: 'qty', label: 'Số lượng', aliases: ['sl'], kind: 'quantity' },
    { key: 'price', label: 'Đơn giá', aliases: ['gia'], kind: head.currency ? 'quantity' : 'money' }, { key: 'vat', label: 'Thuế %', aliases: ['thue suat', 'thue', 'vat'], kind: 'rate' }], [items, head.currency])
  const problem = !contractId ? null : !termsReady ? 'Đang tải điều khoản hợp đồng, vui lòng đợi rồi lưu.'
    : (contract && contractTermsProblem(contract, head.currency, head.orderDate, lines, contractLines))
      ?? (contract?.category === 'Value' && contractLines.length === 0 ? null : contract?.category === 'Quantity' ? contractProblem(lines, contractLines) : null)
  const upd = (i: number, p: Partial<OrderEditLine>) => setLines(ls => ls.map((l, j) => (j === i ? { ...l, ...p } : l)))
  const act = (fn: () => Promise<unknown>, msg: string) => run(async () => { await fn(); setInfo(msg); await load() })
  const [check, setCheck] = useState<(SalesCheck & { rowVersion: number }) | null>(null)
  const mayReserve = usePermission('stock.document')
  /** Hàng về sau khi đơn đã xác nhận: giữ thêm phần còn thiếu. Không ghi sổ, không trừ tồn. */
  const reserve = (o: Order) => run(async () => { const r = await post<{ lines: ReserveLine[] }>(`/orders/${o.id}/reserve`, {}); setInfo(reserveText(o.number, r.lines)) })
  /** Đơn bán: kiểm tra tín dụng và tồn kho trước khi xác nhận (tệp phân tích ERP, mục V.1.2.1); đơn mua xác nhận ngay. */
  const confirm = (o: Order) => o.kind === 'Sales'
    ? run(async () => setCheck({ ...await get<SalesCheck>(`/cycles/revenue/orders/${o.id}/check`), rowVersion: o.rowVersion }))
    : act(() => post(`/orders/${o.id}/confirm?rowVersion=${o.rowVersion}`), `Đã xác nhận ${o.number}.`)

  /** Biểu mẫu về trạng thái lập mới. */
  const reset = () => { const h = blankHead(), ls = [emptyLine()]; setEditing(null); setContractId(''); setHead(h); setLines(ls); markSaved([h, ls]) }
  /** Nạp đơn vào biểu mẫu: sửa đúng đơn nháp (giữ ID, số đơn), hoặc chép thành đơn mới ghi ngày hôm nay. Luôn đọc lại từ máy chủ để lấy phiên bản mới nhất. */
  const openDraft = async (id: string, copy: boolean) => {
    if (!await confirmDiscard(dirty)) return
    run(async () => {
      const o = await get<Order>(`/orders/${id}`)
      if (!copy && o.status !== 'Draft') throw new Error(`Đơn ${o.number} không còn là nháp. Tải lại danh sách rồi thử lại.`)
      const h = { partnerId: o.partnerId, contractNo: o.contractNo ?? '', orderDate: copy ? today() : o.orderDate, description: o.description, tolerance: o.overDeliveryTolerancePercent.replace('.', ','), currency: o.currency ?? null, expectedDate: copy ? null : o.expectedDate ?? null }
      const ls = orderEditLines(o.lines)
      setEditing(copy ? null : { id: o.id, rowVersion: o.rowVersion, number: o.number }); setContractId(o.contractId ?? ''); setHead(h); setLines(ls); markSaved(copy ? null : [h, ls])
      setInfo(copy ? `Đang lập đơn mới theo ${o.number}. Kiểm tra lại số lượng, giá rồi lưu.` : `Đang sửa đơn ${o.number}.`)
      form.current?.scrollIntoView({ block: 'start' })
    })
  }
  const recall = async (o: Order) => {
    const reason = await askText(o.status === 'Closed' ? 'Lý do mở lại đơn để sửa:' : 'Lý do thu hồi xác nhận để sửa đơn:', '', { note: 'Đơn về lại nháp và phải được xác nhận lại. Phiếu kho, hóa đơn đã lập giữ nguyên; không sửa đơn xuống dưới phần đã thực hiện.' })
    if (reason) act(() => post(`/orders/${o.id}/recall?rowVersion=${o.rowVersion}`, { reason }), `Đã thu hồi ${o.number} về nháp. Bấm Sửa để sửa đơn.`)
  }

  const save = () => run(async () => {
    if (problem) { setError(new Error(problem)); return }
    const parsed = lines.map(l => ({ ...l, q: parseMoney(l.qty), p: parseMoney(l.price), v: optionalRate(l.vat), d: optionalRate(l.disc ?? '', 'Chiết khấu') }))
    if (parsed.some(l => !l.itemId || !l.q || l.p == null)) { setError(new Error('Dòng đơn hàng thiếu vật tư, số lượng hoặc đơn giá.')); return }
    if (parsed.some(l => l.d != null && Number(l.d) > 100)) { setError(new Error('Chiết khấu dòng đơn từ 0 đến 100%.')); return }
    const item = (id: string) => items.find(i => i.id === id)
    const body = {
      kind, partnerId: head.partnerId, orderDate: head.orderDate, description: head.description, contractNo: head.contractNo || null, contractId: contractId || null,
      overDeliveryTolerancePercent: optionalRate(head.tolerance, 'Dung sai giao vượt') ?? '0', currency: head.currency, expectedDate: head.expectedDate,
      lines: parsed.map(l => ({ itemId: l.itemId, quantity: l.q, unitPrice: l.p, basis: item(l.itemId)?.tracksDryness ? l.basis : 'Quantity', vatRate: l.v, ...keptOf(l), discountPercent: l.d })),
    }
    const was = editing
    if (!await confirmOrderNotDuplicate(body, was?.id)) return
    const made = was ? await put<Order>(`/orders/${was.id}?rowVersion=${was.rowVersion}`, body) : await post<Order>('/orders', body)
    setDone({ text: `${was ? 'Đã lưu sửa đổi' : 'Đã lập'} đơn ${made.number} (nháp). ${Who()} có quyền duyệt sẽ xác nhận đơn.` }); setFlowId(made.id); orders.pin(made)
    if (was) reset()
    else { const ls = [emptyLine()]; setLines(ls); markSaved([head, ls]); refreshTerms() }
    await load()
  })

  const stop = async () => { if ((editing || dirty) && await confirmDiscard(dirty)) { reset(); setDone(null) } }
  const addLine = () => setLines(ls => [...ls, emptyLine()])
  useFormShortcuts({ save, addLine, close: stop, busy })
  const totals = draftTotals(lines.filter(typed).map(l => { const it = items.find(i => i.id === l.itemId)
    return { quantity: parseMoney(l.qty), price: parseMoney(l.price), discount: l.disc?.trim() ? parseMoney(l.disc) : '0', tax: l.vat.trim() ? parseMoney(l.vat) : '0', unit: it?.unit, unpriced: !!it?.tracksDryness && l.basis === 'Bdmt' } }), head.currency && head.currency !== 'JPY' ? 2 : 0)
  const n = (v: string) => (v === '0' ? '' : formatMoney(v))
  return (
    <>
      <div className="toolbar">
        <h2>{kind === 'Sales' ? 'Đơn bán hàng' : 'Đơn mua hàng'}</h2>
      </div>
      <FlowStrip steps={[
        { label: 'Đơn dự thảo (kiểm tra hợp đồng, tín dụng)', journal: false, count: `${counts.Draft ?? 0} đơn nháp` },
        { label: 'Xác nhận đơn (kiểm tra hạn mức, tồn kho, hợp đồng)', journal: false, count: `${counts.Confirmed ?? 0} đơn đang thực hiện` },
        { label: 'Thực hiện: phiếu kho → hóa đơn', journal: true, screen: 'stock', count: 'nhập / xuất kho theo đơn, rồi hóa đơn' },
        { label: 'Đóng đơn', journal: false, count: `${counts.Closed ?? 0} đơn đã đóng` },
      ]} />
      <ErrorBox error={error} />
      {!error && <DoneMsg done={done} />}
      <div className="panel" ref={form} onKeyDown={enterMoves}>
        {editing && <div className="toolbar"><strong>Đang sửa đơn nháp {editing.number}</strong><button disabled={busy} onClick={stop}>Thôi sửa</button></div>}
        <div className="form-row">
          <label>{kind === 'Sales' ? 'Khách hàng' : 'Nhà cung cấp'}{contractId ? <input readOnly aria-label="Đối tác theo hợp đồng" value={(p => (p ? `${p.code} – ${p.name}` : ''))(partners.find(p => p.id === head.partnerId))} /> : <PartnerSelect partners={partners} value={head.partnerId} onChange={v => setHead(h => ({ ...h, partnerId: v }))} />}</label>
          <label>Số hợp đồng<input value={head.contractNo} readOnly={!!contractId} title={contractId ? 'Lấy theo hợp đồng đã chọn' : undefined} onChange={e => setHead(h => ({ ...h, contractNo: e.target.value }))} /></label>
          <label title="Đơn kế thừa hợp đồng: lấy giá cam kết, trừ lùi số lượng còn lại; bị chặn khi hết hạn hoặc vượt cam kết">Theo hợp đồng<select aria-label="Theo hợp đồng" value={contractId} onChange={e => pickContract(e.target.value)}><option value="">— không —</option>{contractId && !contract && <option value={contractId}>{head.contractNo || 'Hợp đồng của đơn'} (không còn hiệu lực)</option>}{contracts.map(c => <option key={c.id} value={c.id}>{c.code} – {c.name}</option>)}</select></label>
          <label>Ngày đơn<input type="date" value={head.orderDate} onChange={e => setHead(h => ({ ...h, orderDate: e.target.value }))} /></label>
          <label>Ngày giao dự kiến<input type="date" aria-label="Ngày giao dự kiến" value={head.expectedDate ?? ''} onChange={e => setHead(h => ({ ...h, expectedDate: e.target.value || null }))} /></label>
          <label title={contractId ? 'Theo loại tiền của hợp đồng' : 'Để VND nếu đơn bằng đồng Việt Nam'}>Loại tiền<select aria-label="Loại tiền của đơn" value={head.currency ?? ''} disabled={!!contractId} onChange={e => setHead(h => ({ ...h, currency: e.target.value || null }))}>
            <option value="">VND</option>{head.currency && !currencies.some(c => c.code === head.currency) && <option value={head.currency}>{head.currency}</option>}
            {currencies.filter(c => c.code !== 'VND').map(c => <option key={c.code} value={c.code}>{c.code}</option>)}</select></label>
          <label>Dung sai giao vượt %<QtyInput className="num" size={4} value={head.tolerance} onChange={e => setHead(h => ({ ...h, tolerance: e.target.value }))} /></label>
          <label style={{ flex: 1, minWidth: 200 }}>Diễn giải<input value={head.description} onChange={e => setHead(h => ({ ...h, description: e.target.value }))} /></label>
          <button className="primary" style={{ alignSelf: 'flex-end' }} title="Phím tắt Ctrl+S" disabled={busy} onClick={save}>{editing ? 'Lưu sửa đổi' : 'Lưu đơn nháp'}</button>
        </div>
        <div className="scroll"><table className="grid">
          <thead><tr><th>#</th><th>Vật tư</th><th className="num">Số lượng (ĐVT chính)</th><th>Giá theo</th><th className="num">Đơn giá</th><th className="num">Chiết khấu %</th><th className="num">Thuế %</th><th /></tr></thead>
          <tbody>{lines.map((l, i) => (
            <tr key={i}><td>{i + 1}</td>
              <td><ItemSelect ariaLabel="Vật tư" items={contractId ? items.filter(it => contractLines.length === 0 || contractLines.some(c => c.itemId === it.id)) : choices(items, l.itemId)} value={l.itemId}
                onChange={id => setLines(ls => ls.map((x, j) => (j === i ? (contractId ? applyTerm(x, id, contractLines) : { ...x, itemId: id }) : x)))} /></td>
              <td><QtyInput className="num" aria-label="Số lượng" value={l.qty} onChange={e => upd(i, { qty: e.target.value })} />
                {(t => t && <div className="muted">hợp đồng còn {formatMoney(t.remainingQty)} {t.unit}</div>)(contractLines.find(c => c.itemId === l.itemId))}</td>
              <td><select aria-label="Giá theo" value={items.find(it => it.id === l.itemId)?.tracksDryness ? l.basis : 'Quantity'} disabled={!items.find(it => it.id === l.itemId)?.tracksDryness} onChange={e => upd(i, { basis: e.target.value as OrderLineDraft['basis'] })}><option value="Bdmt">BDMT</option><option value="Quantity">Số lượng</option></select></td>
              <td><PriceInput aria-label="Đơn giá" currency={head.currency} value={l.price} onChange={e => upd(i, { price: e.target.value })} /></td>
              <td>{(t => <QtyInput className="num" aria-label="Chiết khấu" size={4} value={l.disc ?? ''} disabled={termDiscounted(t) && !l.disc?.trim()} title={termDiscounted(t) ? 'Giá hợp đồng đã trừ chiết khấu' : undefined} onChange={e => upd(i, { disc: e.target.value })} />)(contractLines.find(c => c.itemId === l.itemId))}</td>
              <td><QtyInput className="num" aria-label="Thuế suất" size={4} value={l.vat} placeholder="KCT" onChange={e => upd(i, { vat: e.target.value })} /></td>
              <td><button aria-label="Xóa dòng" onClick={() => setLines(ls => ls.filter((_, j) => j !== i))}>✕</button></td></tr>))}
          </tbody>
        </table></div>
        <button style={{ marginTop: 8 }} title="Phím tắt Insert" onClick={addLine}>+ Thêm dòng</button>
        {!contractId && <PasteLines columns={pasteColumns} disabled={busy} onUndo={() => setLines(undo.current)} onAdd={rows => { undo.current = lines; setLines(ls => [...ls.filter(typed), ...rows.map(r => ({ ...emptyLine(), itemId: r.cells.item.value, qty: r.cells.qty.value, price: r.cells.price.value, vat: r.cells.vat.value }))]) }} />}
        {contractId && termsReady && contractLines.length > 0 && <button style={{ marginTop: 8, marginLeft: 8 }} onClick={() => setLines(ls => addTerms(ls, contractLines, emptyLine))}>+ Lấy các dòng cam kết còn lại</button>}
        <DraftTotalsLine totals={totals} currency={head.currency} />
        {problem && <div className="msg error">{problem}</div>}
      </div>
      {flowId && <OrderFlowPanel orderId={flowId} onClose={() => setFlowId(null)} />}
      {!flowId && <OrderWorklist kind={kind} onOpen={setFlowId} />}
      {detail && (
        <div className="panel">
          <div className="toolbar"><strong>Tiến độ đơn {detail.number}</strong><button onClick={() => setDetail(null)}>Đóng</button></div>
          <div className="scroll"><table className="grid">
            <thead><tr><th>Dòng</th><th>Vật tư</th><th className="num">Đặt</th><th className="num">Đã {kind === 'Sales' ? 'giao' : 'nhận'}</th><th className="num">Phiếu nháp</th><th className="num">BDMT</th><th className="num">Đã lập HĐ</th><th className="num">Tiền HĐ</th><th className="num">Trả lại</th><th className="num">Còn lại</th></tr></thead>
            <tbody>{detail.lines.map(l => <tr key={l.lineNo}><td>{l.lineNo}</td><td>{l.itemCode}</td>
              {[l.ordered, l.stockPosted, l.stockDraft, l.bdmt, l.invoiced, l.invoicedAmount, l.returnedQty, l.outstanding].map((v, i) => <td key={i} className="num">{n(v)}</td>)}</tr>)}</tbody>
          </table></div>
          <table className="grid" style={{ marginTop: 8 }}>
            <thead><tr><th>Hóa đơn</th><th>Loại</th><th className="num">Tổng thanh toán</th><th className="num">Đã thu/trả</th><th className="num">Còn lại</th></tr></thead>
            <tbody>{detail.invoices.map(i => <tr key={i.invoiceId}><td>{i.number} · {i.invoiceSeries}/{i.invoiceNo}</td><td>{i.purpose}</td><td className="num">{formatMoney(i.total)}</td><td className="num">{formatMoney(i.settled)}</td><td className="num">{formatMoney(i.open)}</td></tr>)}
              {detail.invoices.length === 0 && <tr><td colSpan={5} className="muted">Chưa có hóa đơn.</td></tr>}</tbody>
          </table>
        </div>
      )}
      {check && (
        <div className="panel">
          <div className="toolbar"><strong>Kiểm tra tín dụng và tồn kho — {check.number} · {check.partnerName}</strong><button onClick={() => setCheck(null)}>Đóng</button></div>
          <p style={{ color: check.exceedsCredit ? 'var(--danger)' : undefined }}>
            {check.creditCheckApplied
              ? <>Hạn mức <b>{formatMoney(check.creditLimit)}</b> · số dư công nợ hiện tại <b>{formatMoney(check.currentBalance)}</b> (quá hạn {formatMoney(check.overdueAmount)}) + giá trị đơn ước tính <b>{formatMoney(check.orderValue)}</b> = <b>{formatMoney(check.balanceAfter)}</b>{check.exceedsCredit ? ' — VƯỢT HẠN MỨC.' : ' — trong hạn mức.'}</>
              : <span className="muted">{check.creditCheckNote}</span>}
          </p>
          <table className="grid">
            <thead><tr><th>Vật tư</th><th>ĐVT</th><th className="num">Đặt</th><th className="num">Tồn hiện tại</th><th className="num">Thiếu</th></tr></thead>
            <tbody>{check.lines.map(l => <tr key={l.lineNo}><td>{l.itemCode} – {l.itemName}</td><td>{l.unit}</td><td className="num">{formatMoney(l.ordered)}</td><td className="num">{formatMoney(l.onHand)}</td>
              <td className="num" style={{ color: l.shortfall !== '0' ? 'var(--danger)' : undefined }}>{l.shortfall === '0' ? '' : formatMoney(l.shortfall)}</td></tr>)}</tbody>
          </table>
          {check.anyShortage && <p className="muted">Thiếu hàng không chặn xác nhận: thỏa thuận ngày giao với khách và giao trễ phần thiếu.</p>}
          <div className="toolbar">
            {!check.exceedsCredit && <button className="primary" disabled={busy} onClick={() => act(() => post(`/orders/${check.orderId}/confirm?rowVersion=${check.rowVersion}`), `Đã xác nhận ${check.number}.`).then(() => setCheck(null))}>Xác nhận đơn</button>}
            {check.exceedsCredit && <button className="danger" disabled={busy} title="Chỉ người có quyền chấp thuận vượt hạn mức; lý do được ghi nhật ký" onClick={async () => {
              const reason = await askText('Lý do chấp thuận bán vượt hạn mức tín dụng (người có thẩm quyền):')
              if (reason && reason.trim()) act(() => post(`/orders/${check.orderId}/confirm?rowVersion=${check.rowVersion}`, { creditOverrideReason: reason.trim() }), `Đã xác nhận ${check.number} vượt hạn mức (ghi nhật ký).`).then(() => setCheck(null))
            }}>Xác nhận vượt hạn mức…</button>}
          </div>
        </div>
      )}
      <div className="scroll">
        <SmartFilter label="Đơn hàng" dateLabel="ngày đơn" fields={['kh', 'vt', 'so']} {...orders.bar} placeholder="Tìm số đơn, đối tượng, hợp đồng, vật tư; ví dụ >500tr" hint={'Tìm trong toàn bộ đơn của khoảng ngày đã chọn; gõ nhiều từ, không cần dấu; "cụm từ" để khớp nguyên cụm; >500tr, <=2ty, 10tr..50tr để lọc theo giá trị đơn (sau chiết khấu, trước hoặc sau thuế).'}
          selects={[{ key: 'status', label: 'Trạng thái', options: Object.entries(STATUS_VI).map(([value, label]) => ({ value, label })) }, ...groupSelects(partnerGroups, itemGroups, kind)]}
          chips={[{ key: 'Draft', label: 'Chờ xác nhận', count: chipCounts.Draft }, { key: 'Confirmed', label: 'Đang thực hiện', count: chipCounts.Confirmed }, { key: 'byContract', label: 'Theo hợp đồng', count: chipCounts.byContract }]} />
        <ErrorBox error={orders.error} retry={orders.reload} />
        <table className="grid">
          <thead><tr><th>Số đơn</th><th>Ngày</th><th>Đối tượng</th><th>Hợp đồng</th><th>Diễn giải</th><th>Trạng thái</th><th /></tr></thead>
          <tbody>{orders.rows.map(o => (
            <tr key={o.id}><td>{o.number}</td><td>{formatDate(o.orderDate)}</td><td>{partners.find(p => p.id === o.partnerId)?.code}</td><td>{o.contractNo}</td><td>{o.description}</td>
              <td><span className="badge">{STATUS_VI[o.status] ?? o.status}</span></td>
              <td style={{ display: 'flex', gap: 4 }}>
                <button onClick={() => setFlowId(o.id)}>Hồ sơ</button>
                <button onClick={() => run(async () => setDetail(await get<Fulfil>(`/orders/${o.id}/fulfilment`)))}>Tiến độ</button>
                {o.status === 'Draft' && <button disabled={busy} onClick={() => openDraft(o.id, false)}>Sửa</button>}
                {o.status === 'Draft' && <button className="primary" onClick={() => confirm(o)}>{o.kind === 'Sales' ? 'Kiểm tra & xác nhận' : 'Xác nhận'}</button>}
                {o.status === 'Confirmed' && <button onClick={() => navStore.go?.('stock', undefined, { stockTab: 'docs', stockType: o.kind === 'Sales' ? 'Issue' : 'Receipt', from: { type: 'order', id: o.id } })}>{o.kind === 'Sales' ? 'Lập phiếu xuất' : 'Lập phiếu nhập'}</button>}
                {o.status === 'Confirmed' && o.kind === 'Sales' && mayReserve && <button disabled={busy} title="Giữ thêm hàng vừa về cho phần đơn còn thiếu" onClick={() => reserve(o)}>Giữ thêm hàng</button>}
                {o.status === 'Confirmed' && <button onClick={async () => { const r = await askText('Lý do đóng đơn:'); if (r) act(() => post(`/orders/${o.id}/close?rowVersion=${o.rowVersion}`, { reason: r }), `Đã đóng ${o.number}.`) }}>Đóng đơn</button>}
                {(o.status === 'Confirmed' || o.status === 'Closed') && <button disabled={busy} title="Đưa đơn về nháp để sửa phần chưa thực hiện" onClick={() => recall(o)}>{o.status === 'Closed' ? 'Mở lại để sửa' : 'Thu hồi để sửa'}</button>}
                <button disabled={busy} onClick={() => openDraft(o.id, true)}>Nhân bản</button>
                {(o.status === 'Draft' || o.status === 'Confirmed') && <button className="danger" onClick={async () => { const r = await askText('Lý do hủy đơn:'); if (r) act(() => post(`/orders/${o.id}/cancel?rowVersion=${o.rowVersion}`, { reason: r }), `Đã hủy ${o.number}.`) }}>Hủy</button>}
              </td></tr>))}
            <ListTail list={orders} cols={7} none="Không có đơn hàng khớp bộ lọc." />
          </tbody>
        </table>
      </div>
    </>
  )
}
