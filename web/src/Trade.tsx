import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { get, post, put } from './api'
import { askForm, askReversal, askText, askConfirm } from './ask'
import { priceConfirmation, type PriceWarning } from './priceWarnings'
import { advanceQuestion, advancesParam, type InvoiceAdvance } from './invoiceAdvances'
import { AccountSelect, ErrorBox, Modal, PartnerSelect, FlowStrip } from './common'
import { CostCenterSelect } from './CostCenterSelect'
import { useCostCenters } from './costcenters'
import { useSalesContracts } from './salescontracts'
import { SalesContractSelect } from './SalesContractSelect'
import { usePassThroughItems } from './feeitems'
import { useAction, useCatalog } from './hooks'
import { navStore } from './nav'
import { confirmDiscard, useDraftGuard, useUnsavedWhenChanged } from './unsaved'
import { invoiceEditLines, type Editing, type SavedInvoiceLine } from './draftedit'
import { useListIntent, useOpenTarget, useSourceRef, focusRowProps } from './opentarget'
import { usePermission } from './perms'
import { useCurrencies } from './currencies'
import { changeSource, dropForeignSources, emptyLine, lineInput, pastedLines, sourceCandidates, sourceCode, type Candidate, type InvoiceSource, type LineDraft, type ServiceSource } from './invoiceLines'
import { addMoney, formatDate, formatMoney, optionalDays, parseMoney, parseRate, today } from './money'
import { Who } from './approval'
import { QtyInput } from './QtyInput'
import { ItemSelect } from './ItemSelect'
import { MoneyInput, PriceInput } from './MoneyInput'
import { useFormShortcuts } from './shortcuts'
import { enterMoves } from './enternav'
import { Uninvoiced } from './Uninvoiced'
import { SmartFilter } from './SmartFilter'
import { ListSums, ListTail } from './ListTail'
import { sumsText } from './listpages'
import { useCounts, useServerList, type ListPage } from './serverlist'
import { groupSelects, useGroups } from './groupdata'
import { AdjustDraft } from './AdjustDraft'
import { PasteLines } from './PasteLines'
import { confirmAdjustmentNotDuplicate, confirmInvoiceNotDuplicate } from './suspects'
import type { PasteColumn, PasteRow } from './pastetable'
import { lineLots, tracksLots, typedQuantity, type LotPick } from './lots'
import { LotField } from './LotField'

/** Dòng hóa đơn gốc và các dòng phiếu trả hàng chưa dùng, do máy chủ ghép (GET /invoices/{id}/return-options). */
interface ReturnLine { lineNo: number; itemId?: string | null; tracksLot?: boolean; tracksSerial?: boolean; lots?: LotPick[] | null; itemCode: string | null; itemName: string | null; unit: string | null; description: string | null; stockNumber: string | null; warehouseCode: string | null; unitPrice: string; amount: string
  quantity: string | null; returned: string; pending: string; remaining: string; stockLines: { documentId: string; number: string; lineNo: number; postingDate: string; warehouseCode: string; quantity: string; value: string | null; forThisLine: boolean }[] }
interface Invoice { id: string; rowVersion: number; number: string; kind: string; purpose: string; invoiceSeries: string; invoiceNo: string; invoiceDate: string; postingDate: string; partnerId: string; currency: string | null; status: string; total: string; vat: string; tradeDiscount?: string; dueDate?: string | null; exchangeRate?: string | null; description: string; paymentDiscountPercent?: string | null; paymentDiscountDays?: number | null; partnerOverrideReason?: string | null; discountKind?: string | null; replacesInvoiceId?: string | null; lines?: SavedInvoiceLine[] }
interface ReplacementAllocation { originalAllocationId: string; currency: string | null; amount: string; foreignAmount: string | null; unappliedAmount: string; unappliedForeign: string | null }

const blankHead = () => ({ partnerId: '', series: '', no: '', invoiceDate: today(), postingDate: today(), dueDate: '', currency: '', rate: '', description: '', discPct: '', discDays: '' })
const AWAIT = 'CHO-PHAT-HANH'   // ký hiệu tạm của hóa đơn chờ nhà cung cấp cấp số
/** Hóa đơn có thể ghi nhận "đã phát hành bên ngoài": hóa đơn bán thường đã ghi sổ, có ký hiệu và số thật. Máy chủ kiểm lại cùng điều kiện và quyền. */
const externalCandidate = (i: { kind: string; status: string; purpose: string; invoiceSeries: string; invoiceNo: string }) =>
  i.kind === 'Sales' && i.status === 'Posted' && i.purpose === 'Normal' && !!i.invoiceSeries.trim() && !!i.invoiceNo.trim() && !i.invoiceSeries.startsWith(AWAIT)

const STATUS_VI: Record<string, string> = { Draft: 'Nháp', Posted: 'Đã ghi sổ', Reversed: 'Đã đảo', Cancelled: 'Đã hủy' }
const PURPOSE_VI: Record<string, string> = { Return: 'trả hàng', Discount: 'giảm giá', Increase: 'điều chỉnh tăng' }

/** Hóa đơn mua / bán. Dăm gỗ: đơn giá theo BDMT (lấy từ kết quả đo / chứng thư của dòng phiếu kho); giá vốn vẫn tính theo MT. */
export function TradeView() {
  const currencies = useCurrencies()   // danh mục loại tiền của phần mềm, không viết cứng
  const { accounts, partners } = useCatalog()
  const centers = useCostCenters()
  const [kind] = useState<'Purchase' | 'Sales'>(() => navStore.kind ?? 'Sales')   // chiều do phân hệ đang mở quyết định
  const feeItems = usePassThroughItems(kind === 'Sales')
  const contracts = useSalesContracts(kind === 'Purchase')   // chi phí dịch vụ mua gắn hợp đồng bán; hàng qua kho không gắn
  const [candidates, setCandidates] = useState<Candidate[]>([])
  const [adjusted, setAdjusted] = useState<Record<string, { amount: string; vat: string }>>({})   // hóa đơn điều chỉnh đã ghi sổ điều chỉnh số liệu của hóa đơn gốc
  const [head, setHead] = useState(blankHead)
  const [lines, setLines] = useState<LineDraft[]>([emptyLine()])
  const [dirty, markSaved] = useDraftGuard([head, lines])
  const [editing, setEditing] = useState<Editing | null>(null)
  const form = useRef<HTMLDivElement>(null)
  const [notes, setNotes] = useState<Record<number, string>>({})   // vì sao một trường của dòng không điền được từ nguồn
  const canOverride = usePermission('invoice.partner_override')
  const mayIssue = usePermission('einvoice.issue'), mayPost = usePermission('voucher.post'), canRegister = mayIssue && mayPost
  const [override, setOverride] = useState(false)
  const [overrideReason, setOverrideReason] = useState('')
  const [info, setInfo] = useState('')
  const [allocationPlan, setAllocationPlan] = useState<{ invoice: Invoice; rows: ReplacementAllocation[] } | null>(null)
  const [adjusting, setAdjusting] = useState<Invoice | null>(null)
  const [fixing, setFixing] = useState<Invoice | null>(null)   // nháp điều chỉnh, trả hàng đang sửa
  const [einv, setEinv] = useState(false)        // đã cấu hình nhà cung cấp hóa đơn điện tử: hiện nút Phát hành / Thay thế
  const [awaitIssue, setAwaitIssue] = useState(false)
  const [replacing, setReplacing] = useState<{ inv: Invoice; reason: string; prices: Record<number, string> } | null>(null)
  const openId = useOpenTarget('invoice')
  const { busy, error, setError, run } = useAction()

  // Trạng thái điều chỉnh gộp theo ID cho mọi trang và cả hóa đơn được mở thẳng.
  const addAdjusted = useCallback(async (rows: Invoice[]) => {
    const ids = rows.filter(x => x.status === 'Posted' && x.purpose === 'Normal').map(x => x.id)
    const got = ids.length ? await get<Record<string, { amount: string; vat: string }>>(`/invoices/adjusted?ids=${ids.join(',')}`) : {}
    setAdjusted(m => ({ ...Object.fromEntries(Object.entries(m).filter(([id]) => !ids.includes(id))), ...got }))
  }, [])
  const sourceSeq = useRef(0)
  const loadSources = useCallback(async (editingId = editing?.id) => {
    const mine = editingId ? `&editing=${editingId}` : ''   // phần nháp đang sửa tự giữ vẫn chọn lại được
    const seq = ++sourceSeq.current
    try {
      const [stock, services] = await Promise.all([get<InvoiceSource[]>(`/invoices/sources?kind=${kind}&asOf=${today()}${mine}`), get<ServiceSource[]>(`/service-acceptances/invoice-candidates?kind=${kind}${mine}`)])
      const c = sourceCandidates(stock, services)
      if (seq === sourceSeq.current) setCandidates(c)   // lần tải cũ về sau không được đè lần mới
      return c
    } catch (e) { if (seq === sourceSeq.current) setCandidates([]); throw e }   // không giữ nguồn cũ: dòng đã chọn sẽ bị chặn cho tới khi tải lại được
  }, [kind, editing?.id])
  const intent = useListIntent()   // từ bảng kiểm đóng kỳ: đúng trạng thái và khoảng ngày đã đếm
  const partnerGroups = useGroups('Partner'), itemGroups = useGroups('Item')
  const fetchPage = useCallback(async (w: Record<string, string>, skip: number, take: number, after?: string) => {
    const { chip, status, ...rest } = w
    const pg = await get<ListPage<Invoice>>(`/invoices?${new URLSearchParams({ ...rest, ...(chip || status ? { status: chip || status } : {}), page: String(Math.floor(skip / take) + 1), pageSize: String(take), ...(after ? { after } : {}) })}`)
    await addAdjusted(pg.items)
    return pg
  }, [addAdjusted])
  const fetchOne = useCallback(async (id: string) => { const i = await get<Invoice>(`/invoices/${id}`); await addAdjusted([i]); return i }, [addAdjusted])
  const [typed] = useState(() => navStore.intent?.search)   // từ tìm nhanh Ctrl+K: mọi ngày, chữ đã gõ
  const invoices = useServerList<Invoice>({ guardTotals: true, id: `invoices-${kind}`, init: intent ? { sel: intent.status ? { status: intent.status } : {}, from: intent.from ?? '', to: intent.to ?? '' } : typed ? { q: typed, from: '', to: '' } : undefined, extra: { kind }, fetchPage, fetchOne, openId })
  const { reload } = invoices
  const [counts, countAll] = useCounts('Draft,Posted', useCallback(async (status: string) => (await get<ListPage<Invoice>>(`/invoices?${new URLSearchParams({ kind, status, page: '1', pageSize: '1' })}`)).total, [kind]))
  const load = useCallback(async () => { await Promise.all([reload(), countAll(), run(() => loadSources())]) }, [reload, countAll, run, loadSources])
  useEffect(() => { run(() => loadSources()) }, [run, loadSources])

  const describe = (c: Candidate) => `${kind === 'Sales' ? 'Bán hàng' : 'Mua hàng'} theo ${c.stock?.stockDocumentNumber ?? c.service?.orderNumber ?? ''}`
  /** Đổi nguồn của dòng i: tính lại mọi trường kế thừa, hỏi trước khi bỏ phần người dùng tự sửa, tự điền đối tượng khi chưa chọn. */
  const pickSource = async (i: number, key: string) => {
    const c = candidates.find(x => x.key === key)
    const firstSource = !lines.some((l, j) => j !== i && l.candidate)
    const srcCurrency = c?.stock?.orderNumber ? c.stock.orderCurrency ?? '' : c?.service ? c.service.currency ?? '' : head.currency
    const currency = firstSource && !head.currency ? srcCurrency : head.currency
    const r = changeSource(lines[i], c, currency)
    if (r.lost.length && !await askConfirm('Đổi nguồn của dòng?', `Dòng ${i + 1}: ${r.lost.join(', ')} đã tự nhập sẽ được thay bằng dữ liệu của nguồn mới.`, 'Đổi nguồn')) return
    setLines(ls => ls.map((l, j) => (j === i ? r.line : l)))
    setNotes(n => ({ ...n, [i]: r.note ?? '' }))
    if (c) setHead(h => ({ ...h, partnerId: h.partnerId || c.partnerId || '', currency, description: h.description || describe(c) }))
    else if (currency !== head.currency) setHead(h => ({ ...h, currency }))
  }
  const pickPartner = async (partnerId: string) => {
    const kept = override ? lines : dropForeignSources(lines, candidates, partnerId)
    if (kept.length < lines.length && !await askConfirm('Đổi đối tượng?', `Đổi đối tượng sẽ bỏ ${lines.length - kept.length} dòng lấy từ phiếu của đối tượng khác.`, 'Đổi đối tượng', true)) return
    if (kept.length < lines.length) { setLines(kept.length ? kept : [emptyLine()]); setNotes({}) }
    setHead(h => ({ ...h, partnerId }))
  }
  // Hóa đơn bán đã ghi sổ nào đã có bản ghi hóa đơn điện tử: chỉ hỏi máy chủ cho các dòng đang hiện, mỗi lần tối đa 200.
  const [linked, setLinked] = useState<Record<string, boolean>>({})
  const askLinked = useMemo(() => (canRegister ? invoices.rows.filter(externalCandidate).map(i => i.id).filter(id => !(id in linked)) : []), [canRegister, invoices.rows, linked])
  useEffect(() => {
    if (askLinked.length === 0) return
    let live = true
    const parts = Array.from({ length: Math.ceil(askLinked.length / 200) }, (_, k) => askLinked.slice(k * 200, k * 200 + 200))
    Promise.all(parts.map(p => get<string[]>(`/einvoice/linked?ids=${p.join(',')}`))).then(found => {
      if (!live) return
      const has = new Set(found.flat())
      setLinked(m => ({ ...m, ...Object.fromEntries(askLinked.map(id => [id, has.has(id)])) }))
    }).catch(() => { /* không biết thì không hiện nút */ })
    return () => { live = false }
  }, [askLinked])
  /** Ghi nhận hóa đơn đã phát hành trên hệ thống khác: xác nhận ký hiệu, số đang ghi trên hóa đơn và chứng cứ. Không gọi phát hành, không ghi sổ lại. */
  const registerExternal = async (i: Invoice) => {
    const evidence = await askText(`Ghi nhận hóa đơn ${i.invoiceSeries}/${i.invoiceNo} (${i.number}) đã phát hành bên ngoài phần mềm`, '', {
      note: 'Kiểm tra ký hiệu và số trên đây đúng với hóa đơn đã phát hành. Ghi nguồn và mã tra cứu làm chứng cứ (ít nhất 10 ký tự). Phần mềm không phát hành lại và không ghi sổ lại hóa đơn này.' })
    if (!evidence) return
    if (evidence.trim().length < 10) { setError(new Error('Chứng cứ cần ít nhất 10 ký tự: nguồn, mã tra cứu…')); return }
    run(async () => {
      await post(`/einvoice/invoices/${i.id}/register-external`, { reason: evidence.trim() })
      setLinked(m => ({ ...m, [i.id]: true }))
      setInfo(`Đã ghi nhận ${i.invoiceSeries}/${i.invoiceNo} đã phát hành bên ngoài. Theo dõi ở màn Hóa đơn điện tử.`)
    })
  }
  // Tỷ giá gợi ý từ bảng tỷ giá: bán dùng tỷ giá mua, mua dùng tỷ giá bán, ngày công bố gần nhất không sau ngày hóa đơn. Chỉ gợi ý, người lập bấm Dùng hoặc tự nhập.
  const suggestKey = head.currency && head.invoiceDate ? `${head.currency}|${head.invoiceDate}|${kind}` : ''
  const [suggestion, setSuggestion] = useState<{ key: string; kind: string; source: string; date: string; exchangeRate: string; others: number } | null>(null)
  const suggested = suggestion && suggestion.key === suggestKey ? suggestion : null   // gợi ý của loại tiền, ngày khác thì không hiện
  useEffect(() => {
    if (!suggestKey) return
    let live = true
    const [currency, date, side] = suggestKey.split('|')
    get<{ kind: string; quotes: { source: string; date: string; exchangeRate: string }[] }>(`/fx-quotes/suggest?currency=${currency}&date=${date}&side=${side}`)
      .then(r => { if (live) setSuggestion(r.quotes.length ? { key: suggestKey, kind: r.kind, ...r.quotes[0], others: r.quotes.length - 1 } : null) }).catch(() => { /* không có gợi ý thì người lập tự nhập */ })
    return () => { live = false }
  }, [suggestKey])
  const pickCurrency = (currency: string) => {
    // Đơn giá đã điền từ đơn hàng theo loại tiền cũ không dùng được cho loại tiền mới.
    setLines(ls => ls.map(l => (l.candidate && l.price && l.price === l.auto?.price ? { ...l, price: '', auto: { ...l.auto, price: '' } } : l)))
    setHead(h => ({ ...h, currency, rate: '' }))
  }
  // Mở từ phiếu kho / đơn dịch vụ: điền sẵn mọi dòng còn lập được của đúng nguồn đó, một lần, sau khi tải xong nguồn.
  const fromDoc = useSourceRef('stockDocument'), fromOrder = useSourceRef('order')
  const sourceId = fromDoc?.id ?? fromOrder?.id
  const applied = useRef(false)
  useEffect(() => {
    if (!sourceId || applied.current) return
    applied.current = true
    run(async () => {
      const mine = (await loadSources()).filter(c => c.stock?.stockDocumentId === sourceId || c.stock?.orderId === sourceId || c.service?.orderId === sourceId)
      if (mine.length === 0) throw new Error('Nguồn vừa chọn không còn dòng nào lập được hóa đơn (đã lập đủ, chưa ghi sổ, đã đảo hoặc chưa nghiệm thu).')
      const currency = mine[0].stock?.orderCurrency ?? mine[0].service?.currency ?? ''
      const made = mine.map(c => changeSource(emptyLine(), c, currency))
      setHead(h => ({ ...h, partnerId: mine[0].partnerId ?? '', currency, description: h.description || `${kind === 'Sales' ? 'Bán hàng' : 'Mua hàng'} theo ${mine[0].stock?.stockDocumentNumber ?? mine[0].service?.orderNumber ?? ''}` }))
      setLines(made.map(m => m.line)); setNotes(Object.fromEntries(made.map((m, i) => [i, m.note ?? ''])))
    })
  }, [sourceId, kind, run, loadSources])

  useEffect(() => { if (kind === 'Sales') get<{ configured: boolean }>('/einvoice/status').then(s => setEinv(s.configured)).catch(() => setEinv(false)) }, [kind])
  const upd = (i: number, p: Partial<LineDraft>) => setLines(ls => ls.map((l, j) => (j === i ? { ...l, ...p } : l)))

  const reset = () => { const h = blankHead(), ls = [emptyLine()]; setEditing(null); setAwaitIssue(false); setHead(h); setLines(ls); markSaved([h, ls]); setNotes({}); setOverride(false); setOverrideReason('') }
  /** Sửa đúng hóa đơn nháp (giữ số nội bộ, liên kết nguồn), hoặc chép hóa đơn không gắn nguồn thành nháp mới: không chép số hóa đơn và tỷ giá. */
  const openDraft = async (id: string, copy: boolean) => {
    if (!await confirmDiscard(dirty)) return
    run(async () => {
      const i = await get<Invoice>(`/invoices/${id}`)
      if (!copy && i.status !== 'Draft') throw new Error(`Hóa đơn ${i.number} không còn là nháp. Tải lại danh sách rồi thử lại.`)
      const found = await loadSources(copy ? undefined : i.id), waiting = i.invoiceSeries.startsWith(AWAIT)
      const h = { partnerId: i.partnerId, series: waiting ? '' : i.invoiceSeries, no: copy || waiting ? '' : i.invoiceNo, invoiceDate: copy ? today() : i.invoiceDate, postingDate: copy ? today() : i.postingDate, dueDate: copy ? '' : i.dueDate ?? '',
        currency: i.currency ?? '', rate: copy || !i.exchangeRate ? '' : i.exchangeRate.replace('.', ','), description: i.description, discPct: (i.paymentDiscountPercent ?? '').replace('.', ','), discDays: i.paymentDiscountDays == null ? '' : String(i.paymentDiscountDays) }
      const ls = invoiceEditLines(i.lines ?? [], found)
      setEditing(copy ? null : { id: i.id, rowVersion: i.rowVersion, number: i.number, replaces: !!i.replacesInvoiceId }); setAwaitIssue(waiting); setHead(h); setLines(ls); markSaved(copy ? null : [h, ls]); setNotes({})
      setOverride(!copy && !!i.partnerOverrideReason); setOverrideReason(copy ? '' : i.partnerOverrideReason ?? '')
      setInfo(copy ? `Đang lập hóa đơn mới theo ${i.number}. Nhập số hóa đơn, kiểm tra lại rồi lưu.` : `Đang sửa hóa đơn ${i.number}.`)
      form.current?.scrollIntoView({ block: 'start' })
    })
  }

  const pasteColumns = useMemo<PasteColumn[]>(() => [
    { key: 'source', label: 'Số phiếu/dòng', aliases: ['so phieu', 'phieu kho', 'nguon', 'phieu dong'], kind: 'code', optional: true, codes: candidates.map(c => ({ id: c.key, code: sourceCode(c), name: c.label })) },
    { key: 'qty', label: 'Số lượng', aliases: ['sl', 'khoi luong'], kind: 'quantity', optional: true },
    { key: 'price', label: 'Đơn giá', aliases: ['gia'], kind: head.currency ? 'quantity' : 'money', optional: true },
    { key: 'vat', label: 'Thuế suất %', aliases: ['thue suat', 'thue', 'vat'], kind: 'rate' },
    { key: 'disc', label: 'CK %', aliases: ['chiet khau', 'ck', 'chiet khau %'], kind: 'rate' },
    { key: 'account', label: 'TK (dịch vụ)', aliases: ['tk', 'tai khoan'], kind: 'code', optional: true, codes: accounts.map(a => ({ id: a.id, code: a.code, name: a.name, isActive: a.isActive && a.isPostable })) },
    { key: 'note', label: 'Diễn giải', aliases: ['dien giai dong', 'ten hang'], kind: 'text', optional: true }], [candidates, accounts, head.currency])
  const undo = useRef<{ lines: LineDraft[]; notes: Record<number, string>; partnerId: string }>({ lines: [], notes: {}, partnerId: '' })
  const addPasted = (rows: PasteRow[]) => run(async () => {
    const kept = lines.filter(l => l.candidate || l.price.trim() || l.qty.trim() || l.accountId)
    undo.current = { lines, notes, partnerId: head.partnerId }
    const made = pastedLines(rows, kept, candidates, head.currency, override ? '' : head.partnerId)
    setLines([...kept, ...made.lines])
    setNotes(Object.fromEntries(made.notes.map((n, i) => [kept.length + i, n ?? ''])))
    setHead(h => ({ ...h, partnerId: h.partnerId || made.partnerId }))
  })

  const save = () => run(async () => {
    const rate = head.currency ? parseRate(head.rate) : null
    if (head.currency && rate == null) throw new Error('Tỷ giá không hợp lệ (tối đa 6 số lẻ).')
    const discPct = head.discPct.trim() ? parseRate(head.discPct) : null
    if (head.discPct.trim() && discPct == null) throw new Error('Tỷ lệ chiết khấu thanh toán không hợp lệ.')
    const body = {
      kind, partnerId: head.partnerId, awaitIssue: kind === 'Sales' && einv && awaitIssue, invoiceSeries: awaitIssue ? '' : head.series, invoiceNo: awaitIssue ? '' : head.no, invoiceDate: head.invoiceDate, postingDate: head.postingDate,
      dueDate: head.dueDate || null, currency: head.currency || null, exchangeRate: rate, description: head.description,
      paymentDiscountPercent: discPct, paymentDiscountDays: optionalDays(head.discDays, 'Số ngày chiết khấu thanh toán'),
      partnerOverrideReason: override ? overrideReason.trim() || null : null,
      lines: lines.map((l, i) => lineInput(l, i, lines, candidates)),
    }
    try {
      const was = editing
      if (!await confirmInvoiceNotDuplicate(body, was?.id)) return
      const inv = was ? await put<Invoice>(`/invoices/${was.id}?rowVersion=${was.rowVersion}`, body) : await post<Invoice>('/invoices', body)
      setInfo(`${was ? 'Đã lưu sửa đổi' : 'Đã lập'} ${inv.number} (Nháp): tiền hàng ${formatMoney(inv.total)}${inv.tradeDiscount && inv.tradeDiscount !== '0' ? ` (sau chiết khấu thương mại ${formatMoney(inv.tradeDiscount)})` : ''}, thuế ${formatMoney(inv.vat)}. ${Who()} có quyền ghi sổ sẽ ghi sổ.`)
      invoices.pin(inv)
      if (was) reset()
      else { const ls = [emptyLine()]; setLines(ls); markSaved([head, ls]); setNotes({}); setOverride(false); setOverrideReason('') }
      await load()
    } catch (e) { setError(e) }
  })
  const stop = async () => { if ((editing || dirty) && await confirmDiscard(dirty)) { reset(); setInfo('') } }
  const addLine = () => setLines(ls => [...ls, emptyLine()])
  useFormShortcuts({ save, addLine, close: stop, busy, off: !!adjusting })   // đang mở khung điều chỉnh thì phím tắt thuộc về khung đó
  const act = (fn: () => Promise<unknown>, msg: string, needs?: string) => run(async () => { await fn(); setInfo(msg); await load() }, { exclusive: true, needs })

  return (
    <>
      <div className="toolbar">
        <h2>{kind === 'Sales' ? 'Hóa đơn bán' : 'Hóa đơn mua'}</h2>
      </div>
      <FlowStrip steps={[
        { label: 'Hóa đơn nháp (từ phiếu kho / phiếu giao hàng)', journal: false, count: `${counts.Draft ?? 0} hóa đơn nháp` },
        { label: 'Ghi sổ hóa đơn (Nhật ký: doanh thu / hàng tồn, thuế, công nợ)', journal: true, count: `${counts.Posted ?? 0} đã ghi sổ` },
        { label: 'Theo dõi công nợ, thanh toán', journal: true, screen: 'arap', count: 'bù trừ với phiếu thu / chi' },
        { label: 'Chiết khấu thương mại theo doanh số (cuối kỳ)', journal: true, screen: 'discounts', count: 'hóa đơn điều chỉnh giảm theo thỏa thuận' },
        { label: 'Chiết khấu thanh toán (trả / thu trong hạn)', journal: true, screen: 'paydiscount', count: 'theo điều khoản trên hóa đơn' },
        { label: 'Điều chỉnh: trả hàng, giảm giá (duyệt)', journal: true, screen: 'salesapproval', count: 'hóa đơn điều chỉnh liên kết hóa đơn gốc' },
      ]} />
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok">{info}</div>}
      <div className="panel" ref={form} onKeyDown={enterMoves}>
        {editing && <div className="toolbar"><strong>Đang sửa hóa đơn nháp {editing.number}{editing.replaces ? ' (thay thế hóa đơn đã phát hành)' : ''}</strong><button disabled={busy} onClick={stop}>Thôi sửa</button></div>}
        <div className="form-row">
          <label>{kind === 'Sales' ? 'Khách hàng' : 'Nhà cung cấp'}<PartnerSelect partners={partners} value={head.partnerId} onChange={pickPartner} /></label>
          {kind === 'Sales' && einv && <label title="Ký hiệu và số hóa đơn do nhà cung cấp hóa đơn điện tử cấp khi bấm Phát hành; hóa đơn tự ghi sổ sau khi cơ quan thuế chấp nhận."><input type="checkbox" checked={awaitIssue} onChange={e => setAwaitIssue(e.target.checked)} /> Lấy số từ nhà cung cấp HĐĐT</label>}
          <label>Ký hiệu HĐ<input value={head.series} disabled={awaitIssue} onChange={e => setHead(h => ({ ...h, series: e.target.value }))} /></label>
          <label>Số HĐ<input value={head.no} disabled={awaitIssue} onChange={e => setHead(h => ({ ...h, no: e.target.value }))} /></label>
          <label>Ngày hóa đơn<input type="date" value={head.invoiceDate} onChange={e => setHead(h => ({ ...h, invoiceDate: e.target.value }))} /></label>
          <label>Ngày hạch toán<input type="date" value={head.postingDate} onChange={e => setHead(h => ({ ...h, postingDate: e.target.value }))} /></label>
          <label>Hạn thanh toán<input type="date" value={head.dueDate} onChange={e => setHead(h => ({ ...h, dueDate: e.target.value }))} /></label>
          <label title="Chiết khấu thanh toán: giảm P% tiền hàng nếu trả đủ trong N ngày kể từ ngày hóa đơn. Để trống thì lấy theo điều khoản của đối tượng.">CK thanh toán %<QtyInput className="num" size={5} value={head.discPct} onChange={e => setHead(h => ({ ...h, discPct: e.target.value }))} placeholder="vd 2" /></label>
          <label>trong (ngày)<input className="num" size={4} inputMode="numeric" value={head.discDays} onChange={e => setHead(h => ({ ...h, discDays: e.target.value }))} placeholder="vd 10" /></label>
          <label>Nguyên tệ<select aria-label="Nguyên tệ" value={head.currency} onChange={e => pickCurrency(e.target.value)}><option value="">VND</option>{head.currency && !currencies.some(c => c.code === head.currency) && <option>{head.currency}</option>}{currencies.filter(c => c.code !== 'VND').map(c => <option key={c.code}>{c.code}</option>)}</select></label>
          {head.currency && <label>Tỷ giá<QtyInput className="num" value={head.rate} onChange={e => setHead(h => ({ ...h, rate: e.target.value }))} />
            {suggested && <span className="muted" style={{ fontSize: '0.85em' }}>Gợi ý tỷ giá {suggested.kind === 'Buy' ? 'mua' : 'bán'} {suggested.source} ngày {formatDate(suggested.date)}: {formatMoney(suggested.exchangeRate)}{suggested.others ? ` (còn ${suggested.others} nguồn khác)` : ''}
              {head.rate !== formatMoney(suggested.exchangeRate) && <button type="button" style={{ marginLeft: 4 }} onClick={() => setHead(h => ({ ...h, rate: formatMoney(suggested.exchangeRate) }))}>Dùng</button>}</span>}</label>}
          <label style={{ flex: 1, minWidth: 200 }}>Diễn giải<input value={head.description} onChange={e => setHead(h => ({ ...h, description: e.target.value }))} /></label>
        </div>
        <div className="scroll"><table className="grid">
          <thead><tr><th>#</th><th>Dòng phiếu kho ({kind === 'Sales' ? 'xuất chưa lập HĐ' : 'nhập chưa có HĐ'}) / dịch vụ</th><th>Tính giá theo</th><th className="num">Số lượng</th><th>TK (dịch vụ)</th>{centers.length > 0 && <th>Bộ phận</th>}{contracts.length > 0 && <th title="Chi phí dịch vụ trực tiếp của hợp đồng bán, tính vào Lãi lỗ theo hợp đồng. Dòng hàng qua kho không gắn.">Hợp đồng bán</th>}<th className="num">Đơn giá</th><th className="num" title="Chiết khấu thương mại ghi trên hóa đơn: nhập % HOẶC số tiền. Doanh thu / thuế / công nợ tính trên tiền hàng sau chiết khấu.">CK %</th><th className="num">CK (số tiền)</th><th className="num">Thuế suất %</th><th>Diễn giải</th><th /></tr></thead>
          <tbody>{lines.map((l, i) => {
            const c = candidates.find(x => x.key === l.candidate), stock = c?.stock
            const options = candidates.filter(x => x.key === l.candidate || (!lines.some(o => o.candidate === x.key) && (override || !head.partnerId || !x.partnerId || x.partnerId === head.partnerId)))
            return (
            <tr key={i}><td>{i + 1}</td>
              <td><ItemSelect ariaLabel="Dòng phiếu kho" disabled={busy} title={busy ? 'Đang tải lại số còn lại của các nguồn' : undefined} width={300} empty="— dịch vụ / không gắn phiếu kho —" value={l.candidate} onChange={key => pickSource(i, key)}
                items={[...(l.candidate && !c ? [{ id: l.candidate, code: '', name: '', label: 'Nguồn không còn lập được, chọn lại' }] : []), ...options.map(x => ({ id: x.key, code: sourceCode(x), name: x.label, label: x.label }))]} />
                {l.candidate && !c && <div className="msg error">Nguồn đã chọn không còn lập được hóa đơn.</div>}
                {notes[i] && c && <div className="muted">{notes[i]}</div>}</td>
              <td><select aria-label="Tính giá theo" value={l.basis} disabled={!stock?.canUseBdmt} title={stock?.tracksDryness && !stock.canUseBdmt ? 'BDMT chỉ dùng khi dòng có kết quả đo đang hiệu lực và chưa lập hóa đơn phần nào' : undefined} onChange={e => upd(i, { basis: e.target.value as LineDraft['basis'], ...(e.target.value === 'Bdmt' && stock ? { qty: formatMoney(stock.quantity) } : {}) })}>
                {stock?.canUseBdmt && <option value="Bdmt">BDMT ({formatMoney(stock.bdmt)})</option>}<option value="Quantity">Số lượng (MT/ĐVT)</option></select></td>
              <td><QtyInput className="num" aria-label="Số lượng" size={6} disabled={!!stock && (!stock.canSplit || l.basis === 'Bdmt')} title={stock && !stock.canSplit ? 'Phiếu nhập còn nháp: hóa đơn phải bao trọn dòng. Ghi sổ phiếu trước thì lập từng phần được' : undefined} value={l.qty} onChange={e => upd(i, { qty: e.target.value })} /></td>
              <td>{(!l.candidate) && !l.feeItemId && <AccountSelect accounts={accounts} value={l.accountId} onChange={v => upd(i, { accountId: v })} ariaLabel="TK" />}
                {!l.candidate && kind === 'Sales' && feeItems.length > 0 && <select aria-label="Khoản thu hộ" value={l.feeItemId ?? ''} title="Phí thu hộ không vào doanh thu, không chịu thuế GTGT" onChange={e => upd(i, { feeItemId: e.target.value || undefined, ...(e.target.value ? { accountId: '', vat: '', description: l.description || feeItems.find(f => f.id === e.target.value)?.name || '' } : {}) })}>
                  <option value="">{l.feeItemId ? '— bỏ thu hộ —' : '— không phải khoản thu hộ —'}</option>{feeItems.map(f => <option key={f.id} value={f.id}>Thu hộ: {f.code} {f.name}</option>)}</select>}</td>
              {centers.length > 0 && <td><CostCenterSelect centers={centers} value={l.costCenterId ?? ''} onChange={v => upd(i, { costCenterId: v || undefined })} ariaLabel="Bộ phận dòng" /></td>}
              {contracts.length > 0 && <td>{!stock && <SalesContractSelect contracts={contracts} value={l.salesContractId ?? ''} onChange={v => upd(i, { salesContractId: v || undefined })} />}</td>}
              <td><PriceInput aria-label="Đơn giá" size={10} currency={head.currency} value={l.price} onChange={e => upd(i, { price: e.target.value })} /></td>
              <td><QtyInput className="num" aria-label="Chiết khấu %" size={4} value={l.discPct} placeholder="theo đơn" disabled={!!l.discAmt.trim()} onChange={e => upd(i, { discPct: e.target.value })} /></td>
              <td><MoneyInput aria-label="Chiết khấu số tiền" size={8} value={l.discAmt} disabled={!!l.discPct.trim()} onChange={e => upd(i, { discAmt: e.target.value })} /></td>
              <td><QtyInput className="num" aria-label="Thuế suất" size={4} value={l.vat} placeholder="KCT" onChange={e => upd(i, { vat: e.target.value })} /></td>
              <td><input aria-label="Diễn giải dòng" value={l.description} onChange={e => upd(i, { description: e.target.value })} /></td>
              <td><button aria-label="Xóa dòng" onClick={() => { setLines(ls => ls.filter((_, j) => j !== i)); setNotes({}) }}>✕</button></td></tr>) })}
          </tbody>
        </table></div>
        {canOverride && <div className="form-row"><label title="Ngoại lệ có quyền: lập hóa đơn cho đối tượng khác với đối tượng ghi trên phiếu kho; lý do được ghi nhật ký."><input type="checkbox" checked={override} onChange={e => setOverride(e.target.checked)} /> Lấy phiếu của đối tượng khác</label>
          {override && <label style={{ flex: 1, minWidth: 240 }}>Lý do<input value={overrideReason} onChange={e => setOverrideReason(e.target.value)} placeholder="vd khách đổi pháp nhân, công văn số…" /></label>}</div>}
        <div className="toolbar" style={{ marginTop: 8 }}>
          <button title="Phím tắt Insert" onClick={addLine}>+ Thêm dòng</button>
          <PasteLines columns={pasteColumns} disabled={busy} onAdd={addPasted} onUndo={() => { const u = undo.current; setLines(u.lines); setNotes(u.notes); setHead(h => ({ ...h, partnerId: u.partnerId })) }} />
          <button onClick={() => run(async () => { await loadSources() })} disabled={busy}>Tải lại nguồn</button>
          <button className="primary" title="Phím tắt Ctrl+S" onClick={save} disabled={busy}>{editing ? 'Lưu sửa đổi' : 'Lưu hóa đơn nháp'}</button>
          <span className="muted">Thành tiền = BDMT (hoặc số lượng) × đơn giá; BDMT lấy từ kết quả đo/chứng thư hiệu lực của dòng phiếu kho.</span>
        </div>
      </div>
      {replacing && <Modal title={`Hóa đơn thay thế cho ${replacing.inv.invoiceSeries}/${replacing.inv.invoiceNo}`} onClose={() => setReplacing(null)} busy={busy}
        footer={<><button onClick={() => setReplacing(null)}>Đóng</button><button className="primary" disabled={busy || !replacing.reason.trim()} onClick={() => run(async () => {
          const changes = Object.entries(replacing.prices).filter(([, v]) => v.trim()).map(([lineNo, v]) => { const p = parseMoney(v); if (p == null) throw new Error(`Dòng ${lineNo}: đơn giá không hợp lệ.`); return { lineNo: Number(lineNo), unitPrice: p } })
          const r = await post<{ number: string }>(`/einvoice/invoices/${replacing.inv.id}/replacement`, { reason: replacing.reason, changes })
          setReplacing(null); setInfo(`Đã lập hóa đơn thay thế ${r.number} (nháp). Bấm “Phát hành HĐĐT”: khi cơ quan thuế chấp nhận, hóa đơn cũ được đảo và hóa đơn mới ghi sổ cùng lúc.`); await load()
        })}>Lập hóa đơn thay thế</button></>}>
        <div className="form-row"><label style={{ flex: 1, minWidth: 260 }}>Lý do thay thế<input value={replacing.reason} onChange={e => setReplacing({ ...replacing, reason: e.target.value })} placeholder="Sai đơn giá…" /></label></div>
        <p className="muted">Để trống = giữ nguyên dòng của hóa đơn gốc. Nhập đơn giá mới ở dòng cần sửa. Hóa đơn gốc vẫn có hiệu lực cho tới khi hóa đơn thay thế được cơ quan thuế chấp nhận.</p>
        <table className="grid"><thead><tr><th>Dòng</th><th className="num">Đơn giá cũ</th><th className="num">Đơn giá mới</th></tr></thead>
          <tbody>{(replacing.inv.lines ?? []).map(l => <tr key={l.lineNo}><td>{l.lineNo}</td><td className="num">{formatMoney(l.unitPrice)}</td>
            <td><PriceInput aria-label={`Đơn giá mới dòng ${l.lineNo}`} currency={replacing.inv.currency} value={replacing.prices[l.lineNo] ?? ''} onChange={e => setReplacing({ ...replacing, prices: { ...replacing.prices, [l.lineNo]: e.target.value } })} /></td></tr>)}</tbody></table>
      </Modal>}
      {fixing && <AdjustDraft key={fixing.id} id={fixing.id} onDone={msg => { setFixing(null); if (msg) { setInfo(msg); run(load) } }} />}
      {adjusting && <Adjust invoice={adjusting} onDone={msg => { setAdjusting(null); if (msg) setInfo(msg); load() }} />}
      {allocationPlan && <Modal title={`Phân bổ hóa đơn thay thế — ${allocationPlan.invoice.number}`} onClose={() => setAllocationPlan(null)} busy={busy} footer={<button onClick={() => setAllocationPlan(null)}>Đóng</button>}>
        <p>Chuyển phân bổ giữ nguyên khoản thu/chi và lãi/lỗ tỷ giá đã ghi nhận. Phần thừa để chưa phân bổ. VAT VND tách khỏi công nợ nguyên tệ. Kế hoạch được kiểm tra lại trước phát hành và trong giao dịch ghi sổ.</p>
        <table className="grid"><thead><tr><th>Tiền</th><th className="num">Nguyên tệ chuyển</th><th className="num">Giá trị ghi sổ chuyển</th><th className="num">Nguyên tệ thừa</th><th className="num">Giá trị ghi sổ thừa</th></tr></thead><tbody>
          {allocationPlan.rows.map(r => <tr key={r.originalAllocationId}><td>{r.currency ?? 'Tiền hạch toán / VAT'}</td><td className="num">{r.foreignAmount == null ? '—' : formatMoney(r.foreignAmount)}</td><td className="num">{formatMoney(r.amount)}</td><td className="num">{r.unappliedForeign == null ? '—' : formatMoney(r.unappliedForeign)}</td><td className="num">{formatMoney(r.unappliedAmount)}</td></tr>)}
          {allocationPlan.rows.length === 0 && <tr><td colSpan={5}>Không có phân bổ cần chuyển.</td></tr>}
        </tbody></table>
      </Modal>}
      <SmartFilter label={kind === 'Sales' ? 'Hóa đơn bán' : 'Hóa đơn mua'} dateLabel="ngày hạch toán" fields={['kh', 'vt', 'so']} {...invoices.bar} placeholder="Tìm số hóa đơn, đối tượng, vật tư; ví dụ >500tr"
        hint={'Tìm trong toàn bộ hóa đơn của khoảng ngày đã chọn: số, ký hiệu, đối tượng, mã số thuế, vật tư, diễn giải; >500tr, <=2ty để lọc theo số tiền.'}
        selects={[{ key: 'status', label: 'Trạng thái', options: Object.entries(STATUS_VI).map(([value, label]) => ({ value, label })) },
          { key: 'purpose', label: 'Loại hóa đơn', options: [{ value: 'Normal', label: 'Hóa đơn gốc' }, ...Object.entries(PURPOSE_VI).filter(([k]) => k !== 'Normal').map(([value, label]) => ({ value, label }))] }, ...groupSelects(partnerGroups, itemGroups, kind)]}
        chips={[{ key: 'Draft', label: 'Chưa ghi sổ' }]} />
      <ErrorBox error={invoices.error} retry={invoices.reload} />
      <div className="scroll" data-section="invoices">
        <table className="grid">
          <thead><tr><th>Số</th><th>Ký hiệu / Số HĐ</th><th>Ngày HĐ</th><th>Ngày HT</th><th>Đối tượng</th><th className="num">Tiền hàng (VND)</th><th className="num">Thuế</th><th>Trạng thái</th><th /></tr></thead>
          <tbody>{invoices.rows.map(i => (
            <tr key={i.id} {...focusRowProps(i.id, openId)}><td>{i.number}</td><td>{i.invoiceSeries}/{i.invoiceNo}{i.currency ? ` (${i.currency})` : ''}{i.purpose !== 'Normal' ? ` · ${i.purpose === 'Discount' && i.discountKind === 'Trade' ? 'chiết khấu thương mại' : PURPOSE_VI[i.purpose]}` : ''}</td><td>{formatDate(i.invoiceDate)}</td><td>{formatDate(i.postingDate)}</td>
              <td>{partners.find(p => p.id === i.partnerId)?.code}</td><td className="num">{formatMoney(i.total)}{adjusted[i.id] && <div className="muted" title="Sau các hóa đơn điều chỉnh đã ghi sổ; hóa đơn gốc không đổi">sau điều chỉnh {formatMoney(addMoney([i.total, adjusted[i.id].amount]))}</div>}</td><td className="num">{formatMoney(i.vat)}{adjusted[i.id] && <div className="muted">{formatMoney(addMoney([i.vat, adjusted[i.id].vat]))}</div>}</td>
              <td><span className="badge">{STATUS_VI[i.status] ?? i.status}</span></td>
              <td style={{ display: 'flex', gap: 4 }}>
                {i.status === 'Draft' && i.replacesInvoiceId && <button disabled={busy} onClick={() => run(async () => setAllocationPlan({ invoice: i, rows: await get<ReplacementAllocation[]>(`/invoices/${i.id}/replacement-allocations`) }))}>Phân bổ thay thế</button>}
                {i.status === 'Draft' && <button disabled={busy} onClick={() => (i.purpose === 'Normal' ? openDraft(i.id, false) : setFixing(i))}>Sửa</button>}
                {i.purpose === 'Normal' && !i.replacesInvoiceId && i.lines?.every(l => !l.stockDocumentId && !l.orderId) && <button disabled={busy} title="Lập hóa đơn mới giống hóa đơn này (chỉ hóa đơn không gắn phiếu kho, đơn dịch vụ)" onClick={() => openDraft(i.id, true)}>Nhân bản</button>}
                {i.status === 'Draft' && kind === 'Sales' && einv && <button className="primary" disabled={busy} onClick={() => run(async () => {
                  const d = await post<{ status: string; series: string | null; number: string | null; postError: string | null; lastError: string | null }>(`/einvoice/invoices/${i.id}/issue?rowVersion=${i.rowVersion}`)
                  setInfo(d.status === 'Issued' ? `Đã phát hành ${d.series}/${d.number}${d.postError ? ` nhưng chưa ghi sổ: ${d.postError}` : ' và ghi sổ.'}` : d.status === 'Rejected' ? `Bị từ chối: ${d.lastError}` : 'Đang chờ nhà cung cấp — theo dõi ở màn Hóa đơn điện tử.')
                  await load()
                })}>Phát hành HĐĐT</button>}
                {i.status === 'Draft' && !i.invoiceSeries.startsWith(AWAIT) && <button className="primary" disabled={busy} onClick={() => act(async () => {
                  // Hóa đơn mua lệch giá phiếu nhập, hoặc kéo theo dòng phiếu nháp chưa có hóa đơn: hiện rõ và bắt xác nhận.
                  // Hóa đơn ngoại tệ mà đối tượng còn khoản ứng trước: hỏi khoản nào thuộc hóa đơn này trước, vì nó đổi giá trị hàng.
                  const question = i.currency && i.purpose === 'Normal' ? advanceQuestion(await get<InvoiceAdvance[]>(`/invoices/${i.id}/advances`)) : null
                  const picked = question && await askForm(question)
                  if (question && !picked) throw new Error('Đã hủy ghi sổ: chưa chọn khoản ứng trước.')
                  const advances = picked ? `&advances=${encodeURIComponent(advancesParam(picked))}` : ''
                  const warnings = await get<PriceWarning[]>(`/invoices/${i.id}/price-differences${advances.replace('&', '?')}`), confirm = priceConfirmation(warnings, i.postingDate)
                  if (confirm && !await askForm(confirm)) throw new Error('Đã hủy ghi sổ: chưa xác nhận các điểm phần mềm nêu.')
                  await post(`/invoices/${i.id}/post?rowVersion=${i.rowVersion}&acknowledgePriceDifferences=${warnings.length > 0}${advances}`)
                }, `Đã ghi sổ ${i.number}.`, 'voucher.post')}>Ghi sổ</button>}
                {i.status === 'Draft' && <button className="danger" onClick={async () => { const reason = await askText('Lý do hủy:'); if (reason) act(() => post(`/invoices/${i.id}/cancel?rowVersion=${i.rowVersion}`, { reason }), `Đã hủy ${i.number}.`) }}>Hủy</button>}
                {canRegister && externalCandidate(i) && linked[i.id] === false && <button disabled={busy} title="Hóa đơn này đã phát hành trên hệ thống hóa đơn điện tử khác: ghi nhận để làm gốc cho điều chỉnh, thay thế. Không phát hành lại, không ghi sổ lại." onClick={() => registerExternal(i)}>Ghi nhận đã phát hành bên ngoài</button>}
                {i.status === 'Posted' && i.purpose === 'Normal' && <button onClick={() => setAdjusting(i)}>Điều chỉnh</button>}
                {i.status === 'Posted' && i.purpose === 'Normal' && kind === 'Sales' && einv && <button onClick={() => setReplacing({ inv: i, reason: '', prices: {} })}>Thay thế</button>}
                {i.status === 'Posted' && <button className="danger" onClick={async () => {
                  const a = await askReversal(`hóa đơn ${i.number}`, i.postingDate)
                  if (a) act(() => post(`/invoices/${i.id}/reverse?rowVersion=${i.rowVersion}`, { reversalDate: a.date, reason: a.reason }), `Đã đảo ${i.number}.`, 'voucher.reverse')
                }}>Đảo</button>}
              </td></tr>))}
            <ListTail list={invoices} cols={9} none="Không có hóa đơn khớp bộ lọc." />
          </tbody>
          <ListSums cols={9} shown={invoices.rows.length} text={sumsText(invoices.total, invoices.sums, { goods: 'tiền hàng (VND)', vat: 'thuế', foreign: 'tiền hàng nguyên tệ' })} />
        </table>
      </div>
      <Uninvoiced kind={kind} partners={partners} />
    </>
  )
}

/**
 * Điều chỉnh hóa đơn đã ghi sổ. Bán: trả hàng (phiếu nhập trả lại → đo độ khô → HĐ trả hàng), giảm giá, điều chỉnh tăng.
 * Mua: trả hàng (phiếu xuất trả nhà cung cấp theo giá vốn → HĐ trả hàng của NCC), giảm giá / tăng giá hàng mua.
 */
function Adjust({ invoice, onDone }: { invoice: Invoice; onDone: (msg?: string) => void }) {
  const purchase = invoice.kind === 'Purchase'
  const [purpose, setPurpose] = useState<'Return' | 'Discount' | 'Increase'>('Return')
  const [reason, setReason] = useState('PriceChange')
  const [dkind, setDkind] = useState<'Trade' | 'Allowance'>('Trade')   // chiết khấu thương mại (sau bán, đạt doanh số…) hay giảm giá hàng (sai quy cách, kém chất lượng)
  const [lineNo, setLineNo] = useState<number | null>(null)
  const [qty, setQty] = useState('')
  const [lotText, setLotText] = useState('')   // lô, số sê-ri của hàng trả (chỉ hàng theo dõi lô, số sê-ri), chọn trong các lô còn trả được của chứng từ gốc
  const [amount, setAmount] = useState('')
  const [date, setDate] = useState(today())
  const [series, setSeries] = useState(invoice.invoiceSeries)
  const [no, setNo] = useState('')
  const [options, setOptions] = useState<ReturnLine[] | null>(null)
  const [stockKey, setStockKey] = useState('')   // "phiếu:dòng" — luôn là một cặp, không suy ra dòng 1
  const [msg, setMsg] = useState('')
  const { busy, error, setError, run } = useAction()
  const dirty = useUnsavedWhenChanged([purpose, qty, lotText, amount, no, stockKey])
  const loadOptions = useCallback(async () => { const o = await get<ReturnLine[]>(`/invoices/${invoice.id}/return-options`); setOptions(o); return o }, [invoice.id])
  useEffect(() => { run(async () => { const o = await loadOptions(); if (o.length === 1) setLineNo(o[0].lineNo) }) }, [run, loadOptions])
  const line = options?.find(o => o.lineNo === lineNo)
  const stock = line?.stockLines.find(s => `${s.documentId}:${s.lineNo}` === stockKey)
  /** Đổi dòng gốc hoặc loại điều chỉnh: bỏ phiếu, số lượng và số tiền của dòng cũ. */
  const pick = (n: number) => { if (n === lineNo) return; setLineNo(n); setStockKey(''); setQty(''); setLotText(''); setAmount(''); setMsg('') }

  const makeReceipt = () => run(async () => {
    if (!line) return
    const q = parseMoney(qty); if (!q || q === '0') { setError(new Error('Số lượng trả lại không hợp lệ.')); return }
    const lots = lineLots(lotText, line, q, 'return', 'Lô, số sê-ri trả')
    try {
      const r = await post<{ id: string; number: string; value?: string }>(`/invoices/${invoice.id}/${purchase ? 'return-issue' : 'return-receipt'}`, { originalLineNo: line.lineNo, quantity: q, date, warehouseId: null, description: null, lots })
      setLotText('')
      setMsg(purchase
        ? `Đã lập phiếu xuất trả ${r.number} (nháp). Giá vốn tính theo phương pháp của kho khi ghi sổ; kho bình quân cuối tháng: ghi sổ phiếu và tính giá tháng trước khi ghi sổ hóa đơn trả hàng.`
        : `Đã lập ${r.number} (nháp), giá trị theo giá vốn gốc ${formatMoney(r.value)}. Nếu là dăm gỗ: ghi nhận độ khô ở Kho › MT/BDMT trước khi lập hóa đơn trả hàng.`)
      const made = (await loadOptions()).find(o => o.lineNo === line.lineNo)?.stockLines.filter(s => s.documentId === r.id) ?? []
      setStockKey(made.length === 1 ? `${made[0].documentId}:${made[0].lineNo}` : '')
    } catch (e) { await loadOptions().catch(() => setOptions(null)); throw e }   // mất phản hồi: phiếu có thể đã được lập, xem lại danh sách trước khi lập tiếp
  })
  const makeInvoice = () => run(async () => {
    if (!line || (purpose === 'Return' && !stock)) return
    const amt = parseMoney(amount)
    if (purpose !== 'Return' && (!amt || amt === '0')) { setError(new Error('Số tiền điều chỉnh không hợp lệ.')); return }
    const payload = purpose === 'Return'
      ? { originalLineNo: line.lineNo, returnReceiptId: stock!.documentId, returnReceiptLineNo: stock!.lineNo, amount: null, description: null }
      : { originalLineNo: line.lineNo, returnReceiptId: null, returnReceiptLineNo: null, amount: amt, description: null }
    const body = {
      originalInvoiceId: invoice.id, purpose, discountKind: purpose === 'Discount' ? dkind : null, adjustmentReason: purpose === 'Return' ? 'GoodsReturn' : purpose === 'Discount' && dkind === 'Trade' ? 'CommercialRebate' : reason, invoiceSeries: series, invoiceNo: no, invoiceDate: date, postingDate: date,
      description: `${purpose === 'Discount' && dkind === 'Trade' ? 'chiết khấu thương mại' : PURPOSE_VI[purpose]} theo HĐ ${invoice.invoiceSeries}/${invoice.invoiceNo}`, lines: [payload],
    }
    if (purpose !== 'Return' && !await confirmAdjustmentNotDuplicate(body, invoice.currency)) return
    const inv = await post<{ number: string; total: string; vat: string }>('/invoices/adjustments', body)
    onDone(`Đã lập ${inv.number} (nháp): ${formatMoney(inv.total)} + thuế ${formatMoney(inv.vat)}. Kiểm tra rồi ghi sổ ở danh sách bên dưới.`)
  })

  const blocked = !line ? 'Chọn dòng của hóa đơn gốc cần điều chỉnh.' : !no ? 'Nhập số hóa đơn điều chỉnh.' : purpose === 'Return' && !stock ? 'Lập và chọn phiếu trả hàng trước khi lập hóa đơn.' : null
  const close = async () => { if (await confirmDiscard(dirty)) onDone() }
  useFormShortcuts({ save: () => { if (blocked) setError(new Error(blocked)); else void makeInvoice() }, close, busy })
  return (
    <div className="panel">
      <div className="toolbar"><strong>Điều chỉnh HĐ {invoice.invoiceSeries}/{invoice.invoiceNo}</strong><button disabled={busy} onClick={close}>Đóng</button></div>
      <ErrorBox error={error} />
      {msg && !error && <div className="msg ok">{msg}</div>}
      {options && <div className="scroll"><table className="grid" aria-label="Dòng hóa đơn gốc">
        <thead><tr><th>Chọn</th><th>Dòng</th><th>Hàng hóa, dịch vụ</th><th>Phiếu kho</th><th className="num">Đơn giá</th><th className="num">Thành tiền</th><th className="num">Số lượng</th><th className="num">Đã trả</th><th className="num">Đang chờ</th><th className="num">Còn được trả</th></tr></thead>
        <tbody>{options.map(o => <tr key={o.lineNo} className={o.lineNo === lineNo ? 'selected' : ''} style={{ cursor: 'pointer' }} onClick={() => pick(o.lineNo)}>
          <td><input type="radio" name="adjust-line" aria-label={`Chọn dòng ${o.lineNo}`} checked={o.lineNo === lineNo} onChange={() => pick(o.lineNo)} /></td>
          <td>{o.lineNo}</td><td>{o.itemCode ? `${o.itemCode} – ${o.itemName}` : o.description}</td><td>{o.stockNumber ? `${o.stockNumber} · kho ${o.warehouseCode}` : <span className="muted">không có phiếu kho</span>}</td>
          <td className="num">{formatMoney(o.unitPrice)}</td><td className="num">{formatMoney(o.amount)}</td>
          {o.quantity == null ? <td colSpan={4} className="muted">chỉ điều chỉnh tiền, không trả hàng</td> : <><td className="num">{formatMoney(o.quantity)} {o.unit}</td><td className="num">{formatMoney(o.returned)}</td><td className="num">{formatMoney(o.pending)}</td><td className="num"><b>{formatMoney(o.remaining)}</b></td></>}</tr>)}</tbody></table></div>}
      {options && !line && <p className="muted">Chọn dòng của hóa đơn gốc cần điều chỉnh.</p>}
      <div className="form-row">
        <label>Loại<select value={purpose} onChange={e => { setPurpose(e.target.value as typeof purpose); setStockKey(''); setQty(''); setAmount('') }}><option value="Return">{purchase ? 'Hàng mua trả lại' : 'Hàng bán bị trả lại'}</option><option value="Discount">{purchase ? 'Giảm giá / chiết khấu hàng mua' : 'Giảm giá / chiết khấu hàng bán'}</option><option value="Increase">Điều chỉnh tăng</option></select></label>
        {purpose === 'Discount' && <label>Bản chất<select value={dkind} onChange={e => setDkind(e.target.value as typeof dkind)}><option value="Trade">Chiết khấu thương mại (đạt doanh số, mua nhiều)</option><option value="Allowance">Giảm giá hàng (sai quy cách, kém chất lượng)</option></select></label>}
        {purpose !== 'Return' && !(purpose === 'Discount' && dkind === 'Trade') && <label>Lý do điều chỉnh<select value={reason} onChange={e => setReason(e.target.value)}><option value="PriceChange">Thay đổi giá theo thỏa thuận / chất lượng</option><option value="InvoiceError">Sửa sai hóa đơn đã lập</option></select></label>}
        <label>Ngày<input type="date" value={date} onChange={e => setDate(e.target.value)} /></label>
        {purpose === 'Return' ? <>
          <label>SL trả lại{line?.unit ? ` (${line.unit})` : ''}<QtyInput className="num" value={qty} onChange={e => setQty(e.target.value)} disabled={!line} /></label>
          {line && tracksLots(line) && <label>{line.tracksSerial ? 'Số sê-ri trả' : 'Lô trả'}<LotField item={{ id: line.itemId ?? '', tracksLot: line.tracksLot, tracksSerial: line.tracksSerial, unit: line.unit ?? undefined }} use="return" label="Lô, số sê-ri trả"
            quantity={typedQuantity(qty)} options={line.lots} value={lotText} onChange={setLotText} disabled={busy} /></label>}
          <button style={{ alignSelf: 'flex-end' }} disabled={busy || !line || !qty.trim() || line.remaining === '0'} onClick={makeReceipt}>{purchase ? '1. Lập phiếu xuất trả NCC' : '1. Lập phiếu nhập trả lại'}</button>
          <label>{purchase ? 'Dòng phiếu xuất trả' : 'Dòng phiếu nhập trả lại'}<select value={stock ? stockKey : ''} disabled={!line} onChange={e => setStockKey(e.target.value)}><option value="">— chọn —</option>
            {line?.stockLines.map(x => <option key={`${x.documentId}:${x.lineNo}`} value={`${x.documentId}:${x.lineNo}`}>{x.number} dòng {x.lineNo} · {formatDate(x.postingDate)} · {formatMoney(x.quantity)} {line.unit} · kho {x.warehouseCode}{x.forThisLine ? '' : ' · phiếu lập tay'}</option>)}</select></label>
        </> : <label>Số tiền ({invoice.currency ?? 'VND'})<MoneyInput value={amount} onChange={e => setAmount(e.target.value)} /></label>}
        <label>Ký hiệu HĐ<input value={series} onChange={e => setSeries(e.target.value)} /></label>
        <label>Số HĐ điều chỉnh<input value={no} onChange={e => setNo(e.target.value)} /></label>
        <button className="primary" style={{ alignSelf: 'flex-end' }} disabled={busy || !!blocked} onClick={makeInvoice}>{purpose === 'Return' ? '2. ' : ''}Lập HĐ điều chỉnh</button>
      </div>
    </div>
  )
}
