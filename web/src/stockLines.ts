/** Dòng phiếu kho lập theo đơn hàng. Máy chủ kiểm lại đơn, đối tượng, vật tư và dung sai khi lập phiếu. */
import { fill, unfill } from './autofill.ts'
import { lineAmount } from './linetotals.ts'
import { addMoney, formatMoney, parseMoney } from './money.ts'

export type StockType = 'Receipt' | 'Issue' | 'Transfer'
export interface StockLineDraft { itemId: string; quantity: string; amount: string; counterAccountId: string; orderLine: string; auto?: Partial<Record<'quantity' | 'amount' | 'counterAccountId', string>> }
export interface Deliverable {
  orderId: string; orderNumber: string; orderLineNo: number; partnerId: string; itemId: string; itemCode: string; itemName: string; unit: string
  ordered: string; posted: string; draft: string; outstanding: string; limit: string; basis: 'Quantity' | 'Bdmt'; unitPrice: string; discountPercent: string; currency: string | null
}
export const orderLineKey = (d: Deliverable) => `${d.orderId}:${d.orderLineNo}`
export const orderKindOf = (t: StockType) => (t === 'Receipt' ? 'Purchase' : t === 'Issue' ? 'Sales' : null)

/** Giá trị tạm tính của phiếu nhập = lượng × giá đơn mua sau chiết khấu, chưa thuế. Chỉ khi đơn bằng VND và tính giá theo số lượng; trường hợp khác để người lập nhập. */
const estimate = (d: Deliverable, quantity: string, type: StockType) => {
  const q = parseMoney(quantity)
  if (type !== 'Receipt' || d.currency || d.basis !== 'Quantity' || !q) return ''
  const v = lineAmount({ quantity: q, price: d.unitPrice, discount: d.discountPercent }, 0)   // làm tròn như hóa đơn, không sinh chênh lệch 1 đồng
  return v ? formatMoney(v.net) : ''
}
export function pickOrderLine(line: StockLineDraft, d: Deliverable | undefined, type: StockType, counterAccountId: string): StockLineDraft {
  const base = { ...unfill(line), orderLine: '' }
  if (!d) return base
  const filled = fill({ ...base, orderLine: orderLineKey(d), itemId: d.itemId }, { quantity: d.outstanding === '0' ? '' : formatMoney(d.outstanding), counterAccountId })
  return fill(filled, { amount: estimate(d, filled.quantity, type) })
}
/** Lượng điền sẵn khi xuất phần đang giữ: phần còn giữ, nhưng không quá phần đơn còn phải giao (đã trừ phiếu nháp). */
export const holdQuantity = (d: Deliverable, held: string) => (addMoney([d.outstanding, '-' + held]).startsWith('-') ? d.outstanding : held)
export const setQuantity = (line: StockLineDraft, quantity: string, d: Deliverable | undefined, type: StockType): StockLineDraft =>
  d && line.orderLine ? fill({ ...line, quantity }, { amount: estimate(d, quantity, type) }) : { ...line, quantity }
/** Đổi vật tư: liên kết đơn của vật tư khác không còn đúng. */
export function changeItem(line: StockLineDraft, itemId: string, all: Deliverable[]): StockLineDraft {
  if (!line.orderLine || all.some(d => orderLineKey(d) === line.orderLine && d.itemId === itemId)) return { ...line, itemId }
  return { ...unfill(line), orderLine: '', itemId }
}
/** Đổi loại phiếu hoặc đối tượng: bỏ mọi liên kết đơn, kể cả khi cột "Theo đơn hàng" bị ẩn. */
export const dropOrderLinks = (lines: StockLineDraft[]): StockLineDraft[] => lines.map(l => (l.orderLine ? { ...unfill(l), orderLine: '' } : l))
export function addDeliverables(lines: StockLineDraft[], ds: Deliverable[], type: StockType, counterAccountId: string, blank: () => StockLineDraft): StockLineDraft[] {
  const kept = lines.filter(l => l.itemId || l.quantity.trim())
  return [...kept, ...ds.filter(d => d.outstanding !== '0' && !kept.some(l => l.orderLine === orderLineKey(d))).map(d => pickOrderLine(blank(), d, type, counterAccountId))]
}
export function orderProblem(lines: StockLineDraft[], ds: Deliverable[], ready: boolean): string | null {
  const linked = lines.filter(l => l.orderLine)
  if (linked.length === 0) return null
  if (!ready) return 'Danh sách đơn hàng đang tải lại, vui lòng đợi rồi lưu.'
  for (const key of new Set(linked.map(l => l.orderLine))) {
    const d = ds.find(x => orderLineKey(x) === key)
    if (!d) return 'Có dòng gắn đơn hàng không còn nhận hoặc giao được (đã đủ, đã đóng hoặc đã đổi). Chọn lại dòng đơn hoặc bỏ liên kết.'
    const sum = addMoney(linked.filter(l => l.orderLine === key).map(l => parseMoney(l.quantity) ?? '0'))
    if (addMoney([d.limit, '-' + sum]).startsWith('-')) return `Đơn ${d.orderNumber} dòng ${d.orderLineNo}: ${formatMoney(sum)} ${d.unit} vượt mức còn cho phép ${formatMoney(d.limit)}.`
  }
  return null
}
