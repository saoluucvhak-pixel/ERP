/** Quy tắc dòng hóa đơn lập từ nguồn (phiếu kho, dịch vụ đã nghiệm thu). Hàm thuần để kiểm thử; máy chủ vẫn kiểm tra lại khi lập và khi ghi sổ. */
import { addMoney, formatDate, formatMoney, optionalRate, parseMoney, parseRate } from './money.ts'
import type { PasteRow } from './pastetable.ts'

export interface InvoiceSource {
  stockDocumentId: string; stockDocumentNumber: string; postingDate: string; isDraft: boolean; lineNo: number; itemCode: string; itemName: string; unit: string
  quantity: string; invoicedQuantity: string; remainingQuantity: string; canSplit: boolean; tracksDryness: boolean; bdmt: string | null; canUseBdmt: boolean
  partnerId: string | null; partnerCode: string | null; partnerName: string | null; defaultVatRate: string | null
  orderId: string | null; orderNumber: string | null; orderLineNo: number | null; orderCurrency: string | null; orderUnitPrice: string | null; orderBasis: Basis | null
  orderVatRate: string | null; orderDiscountPercent: string | null; orderDescription: string | null
}
export interface ServiceSource {
  orderId: string; orderNumber: string; orderLineNo: number; itemCode: string; itemName: string; unit: string; ordered: string; accepted: string; invoiced: string; remaining: string
  unitPrice: string; vatRate: string | null; description: string | null; partnerId: string; currency: string | null
}
export type Basis = 'Quantity' | 'Bdmt'
export interface Candidate { key: string; label: string; partnerId: string | null; quantity: string; remaining: string; stock?: InvoiceSource; service?: ServiceSource }
/** `auto` giữ giá trị đã điền từ nguồn: trường nào khác giá trị này là do người dùng tự sửa. */
export interface LineDraft { candidate: string; basis: Basis; price: string; vat: string; qty: string; accountId: string; description: string; discPct: string; discAmt: string; auto?: Partial<Record<Inherited, string>>
  /** Khoản thu hộ (hóa đơn bán, không gắn phiếu kho): mặt hàng phí thu hộ; không chịu thuế GTGT, ghi Có tài khoản phải trả thu hộ. */ feeItemId?: string
  /** Bộ phận nhận doanh thu, chi phí của dòng (không bắt buộc). */ costCenterId?: string
  /** Hợp đồng bán nhận chi phí trực tiếp (chỉ dòng dịch vụ của hóa đơn mua, không qua kho). */ salesContractId?: string }
type Inherited = 'price' | 'vat' | 'qty' | 'description'
const FIELD_VI: Record<Inherited, string> = { price: 'đơn giá', vat: 'thuế suất', qty: 'số lượng', description: 'diễn giải' }
const INHERITED = Object.keys(FIELD_VI) as Inherited[]

export const emptyLine = (): LineDraft => ({ candidate: '', basis: 'Quantity', price: '', vat: '', qty: '', accountId: '', description: '', discPct: '', discAmt: '' })
const exceeds = (a: string, b: string) => addMoney([b, '-' + a]).startsWith('-')
const same = (a: string, b: string) => addMoney([a, '-' + b]) === '0'

export function sourceCandidates(stock: InvoiceSource[], services: ServiceSource[]): Candidate[] {
  return [
    ...stock.map(s => ({
      key: `${s.stockDocumentId}:${s.lineNo}`, partnerId: s.partnerId, quantity: s.quantity, remaining: s.remainingQuantity, stock: s,
      label: [`${s.stockDocumentNumber}/${s.lineNo}`, formatDate(s.postingDate), s.partnerCode ?? 'phiếu không ghi đối tượng', `${s.itemCode} ${formatMoney(s.quantity)} ${s.unit}`.trim(),
        `đã lập ${formatMoney(s.invoicedQuantity)}`, `còn ${formatMoney(s.remainingQuantity)}`,
        ...(s.tracksDryness ? [s.bdmt ? `${formatMoney(s.bdmt)} BDMT` : 'chưa có BDMT'] : []),
        ...(s.orderNumber ? [`đơn ${s.orderNumber}/${s.orderLineNo}`] : []), ...(s.isDraft ? ['phiếu nhập NHÁP (ghi sổ cùng hóa đơn)'] : [])].join(' · '),
    })),
    ...services.map(s => ({
      key: `svc:${s.orderId}:${s.orderLineNo}`, partnerId: s.partnerId, quantity: s.accepted, remaining: s.remaining, service: s,
      label: `Dịch vụ · ${s.orderNumber}/${s.orderLineNo} · ${s.itemCode} ${s.itemName} · nghiệm thu ${formatMoney(s.accepted)} · đã lập ${formatMoney(s.invoiced)} · còn ${formatMoney(s.remaining)} ${s.unit}`,
    })),
  ]
}

/** Giá trị kế thừa của một nguồn. `note` nói rõ vì sao một trường không điền được. */
function inherit(c: Candidate | undefined, currency: string): { basis: Basis; values: Record<Inherited, string>; note?: string } {
  if (!c) return { basis: 'Quantity', values: { price: '', vat: '', qty: '', description: '' } }
  const rate = (v: string | null) => (v == null ? '' : formatMoney(v))
  if (c.service) {
    const s = c.service, ok = (s.currency ?? '') === currency
    return { basis: 'Quantity', values: { price: ok ? formatMoney(s.unitPrice) : '', vat: rate(s.vatRate), qty: formatMoney(s.remaining), description: s.description ?? '' }, note: ok ? undefined : `Đơn ${s.orderNumber} theo ${s.currency ?? 'VND'}, khác loại tiền của hóa đơn: nhập đơn giá theo loại tiền hóa đơn.` }
  }
  const s = c.stock!
  const basis: Basis = s.canUseBdmt && (s.orderBasis ?? 'Bdmt') === 'Bdmt' ? 'Bdmt' : 'Quantity'
  let price = '', note: string | undefined
  if (s.orderUnitPrice != null) {
    if ((s.orderCurrency ?? '') !== currency) note = `Đơn ${s.orderNumber} theo ${s.orderCurrency ?? 'VND'}, khác loại tiền của hóa đơn: nhập đơn giá theo loại tiền hóa đơn.`
    else if (s.orderBasis !== basis) note = `Đơn ${s.orderNumber} định giá theo BDMT nhưng dòng này ${s.bdmt ? 'đã lập hóa đơn một phần' : 'chưa có kết quả đo độ khô / chứng thư'}: đo trước, hoặc nhập đơn giá theo số lượng.`
    else price = formatMoney(s.orderUnitPrice)
  } else note = 'Phiếu không gắn đơn hàng: cần nhập đơn giá.'
  // Có đơn: để trống trên đơn nghĩa là không chịu thuế, giữ nguyên; không có đơn mới lấy thuế suất mặc định của vật tư.
  return { basis, values: { price, vat: rate(s.orderId ? s.orderVatRate : s.defaultVatRate), qty: formatMoney(s.remainingQuantity), description: s.orderDescription ?? '' }, note }
}

export const editedFields = (l: LineDraft): Inherited[] => INHERITED.filter(f => l[f].trim() !== '' && l[f] !== (l.auto?.[f] ?? ''))

/** Đổi nguồn của một dòng (undefined = bỏ nguồn). `lost`: các trường người dùng tự sửa sẽ bị thay; màn hình hỏi trước khi áp dụng. */
export function changeSource(line: LineDraft, c: Candidate | undefined, currency: string): { line: LineDraft; lost: string[]; note?: string } {
  const { basis, values, note } = inherit(c, currency)
  const lost = editedFields(line).filter(f => line.candidate || values[f] !== '')
  const keep = Object.fromEntries((line.candidate ? [] : editedFields(line).filter(f => values[f] === '')).map(f => [f, line[f]]))
  return { line: { ...line, candidate: c?.key ?? '', basis, ...values, ...keep, accountId: c ? '' : line.accountId, auto: values }, lost: lost.map(f => FIELD_VI[f]), note }
}

/** Đổi đối tượng của hóa đơn: bỏ các dòng lấy từ nguồn của đối tượng khác. */
export const dropForeignSources = (lines: LineDraft[], candidates: Candidate[], partnerId: string): LineDraft[] =>
  lines.filter(l => { const p = candidates.find(c => c.key === l.candidate)?.partnerId; return !l.candidate || !p || p === partnerId })

/** Mã để dán từ Excel: số phiếu/dòng, hoặc số đơn/dòng với dịch vụ đã nghiệm thu. */
export const sourceCode = (c: Candidate) => (c.stock ? `${c.stock.stockDocumentNumber}/${c.stock.lineNo}` : `${c.service!.orderNumber}/${c.service!.orderLineNo}`)

/** Dòng dán từ Excel: có nguồn thì điền theo nguồn trước, ô nào người dùng đã ghi thì lấy ô đó. Ném lỗi khi nguồn trùng hoặc thuộc nhiều đối tượng. */
export function pastedLines(rows: PasteRow[], existing: LineDraft[], candidates: Candidate[], currency: string, partnerId: string): { lines: LineDraft[]; partnerId: string; notes: (string | undefined)[] } {
  const used = new Set(existing.map(l => l.candidate).filter(Boolean)), notes: (string | undefined)[] = []
  let partner = partnerId
  const lines = rows.map(({ no, cells }) => {
    const c = cells.source.value ? candidates.find(x => x.key === cells.source.value) : undefined
    if (cells.source.value && !c) throw new Error(`Dòng dán ${no}: nguồn không còn lập được hóa đơn. Tải lại nguồn rồi dán lại.`)
    if (c && used.has(c.key)) throw new Error(`Dòng dán ${no}: nguồn ${sourceCode(c)} đã có ở dòng khác. Gộp số lượng vào một dòng.`)
    if (c?.partnerId && partner && c.partnerId !== partner) throw new Error(`Dòng dán ${no}: nguồn ${sourceCode(c)} thuộc đối tượng khác. Mỗi hóa đơn chỉ có một đối tượng.`)
    if (c) { used.add(c.key); partner = partner || c.partnerId || '' }
    const made = changeSource(emptyLine(), c, currency)
    notes.push(made.note)
    const typed: Partial<LineDraft> = {}
    if (cells.qty.value) typed.qty = cells.qty.value
    if (cells.price.value) typed.price = cells.price.value
    if (cells.vat.text.trim()) typed.vat = cells.vat.value   // "KCT" là đã ghi rõ không chịu thuế; ô trống thì giữ theo nguồn
    if (cells.disc.value) typed.discPct = cells.disc.value
    if (cells.note.value) typed.description = cells.note.value
    if (!c && cells.account.value) typed.accountId = cells.account.value
    return { ...made.line, ...typed }
  })
  return { lines, partnerId: partner, notes }
}

/** Dòng gửi lên máy chủ; ném lỗi tiếng Việt khi dòng chưa hợp lệ. */
export function lineInput(l: LineDraft, index: number, all: LineDraft[], candidates: Candidate[]) {
  const at = `Dòng ${index + 1}`
  const price = parseMoney(l.price)
  if (!price) throw new Error(`${at}: đơn giá không hợp lệ.`)
  const c = l.candidate ? candidates.find(x => x.key === l.candidate) : undefined
  if (l.candidate && !c) throw new Error(`${at}: nguồn đã chọn không còn lập được hóa đơn (người khác đã lập, phiếu bị đảo hoặc hủy). Tải lại nguồn và chọn lại.`)
  const twin = l.candidate ? all.findIndex(x => x.candidate === l.candidate) : -1
  if (twin >= 0 && twin < index) throw new Error(`${at}: trùng nguồn với dòng ${twin + 1}. Gộp số lượng vào một dòng.`)
  // Chiết khấu thương mại ghi trên hóa đơn: % hoặc số tiền (không cả hai). Để trống thì máy chủ lấy tỷ lệ của dòng đơn hàng gắn với dòng này.
  if (l.discPct.trim() && l.discAmt.trim()) throw new Error(`${at}: chiết khấu nhập theo % hoặc theo số tiền, không nhập cả hai.`)
  const discountPercent = l.discPct.trim() ? parseRate(l.discPct) : null, discountAmount = l.discAmt.trim() ? parseMoney(l.discAmt) : null
  if ((l.discPct.trim() && discountPercent == null) || (l.discAmt.trim() && discountAmount == null)) throw new Error(`${at}: chiết khấu không hợp lệ.`)
  const qty = parseMoney(l.qty)
  if (!qty || qty === '0' || qty.startsWith('-')) throw new Error(`${at}: số lượng không hợp lệ.`)
  const common = { unitPrice: price, vatRate: optionalRate(l.vat), description: l.description || null, discountPercent, discountAmount, ...(l.costCenterId ? { costCenterId: l.costCenterId } : {}), ...(l.salesContractId && !c?.stock ? { salesContractId: l.salesContractId } : {}) }
  if (!c && l.feeItemId) {
    if (common.vatRate != null) throw new Error(`${at}: khoản thu hộ không chịu thuế GTGT, để trống thuế suất.`)
    return { ...common, basis: 'Quantity' as Basis, quantity: qty, accountId: null, itemId: l.feeItemId, isPassThroughFee: true }
  }
  if (!c) return { ...common, basis: 'Quantity' as Basis, quantity: qty, accountId: l.accountId || null }
  if (exceeds(qty, c.remaining)) throw new Error(`${at}: ${formatMoney(qty)} vượt số còn lại ${formatMoney(c.remaining)} của nguồn.`)
  if (c.service) return { ...common, basis: 'Quantity' as Basis, quantity: qty, accountId: null, orderId: c.service.orderId, orderLineNo: c.service.orderLineNo }
  const s = c.stock!
  if (l.basis === 'Bdmt' && !s.canUseBdmt) throw new Error(`${at}: chưa tính được theo BDMT (cần kết quả đo đang hiệu lực và dòng chưa lập hóa đơn phần nào).`)
  if ((l.basis === 'Bdmt' || !s.canSplit) && !same(qty, s.quantity))
    throw new Error(`${at}: phải lập trọn dòng phiếu ${formatMoney(s.quantity)} ${s.unit}${l.basis === 'Bdmt' ? ' vì BDMT đo cho cả dòng' : ' vì phiếu nhập còn nháp; ghi sổ phiếu trước thì lập từng phần được'}.`)
  // Gửi đúng số người dùng đang thấy và xác nhận: nếu phần còn lại đã đổi ở máy khác, máy chủ từ chối thay vì âm thầm lấy số khác.
  return { ...common, stockDocumentId: s.stockDocumentId, stockLineNo: s.lineNo, stockQuantity: qty, basis: l.basis }
}
