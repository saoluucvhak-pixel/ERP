/** Dòng đơn hàng kế thừa hợp đồng. Mỗi vật tư chỉ có một dòng cam kết trong một hợp đồng (máy chủ kiểm khi lập hợp đồng) nên chọn theo vật tư là đủ. */
import { fill, unfill } from './autofill.ts'
import { addMoney, formatMoney, parseMoney } from './money.ts'

export interface OrderLineDraft { itemId: string; qty: string; basis: 'Quantity' | 'Bdmt'; price: string; vat: string; auto?: Partial<Record<'qty' | 'price' | 'vat', string>> }
export interface ContractTerm { itemId: string; itemCode: string; itemName: string; unit: string; netPrice: string; taxRate: string; remainingQty: string }
const nonPositive = (v: string) => v === '0' || v.startsWith('-')

/** Chọn vật tư theo điều khoản hợp đồng: giá sau chiết khấu, thuế suất. Hợp đồng ghi thuế 0 không phân biệt được 0% với chưa khai, nên để trống cho người lập quyết định. */
export function applyTerm(line: OrderLineDraft, itemId: string, terms: ContractTerm[]): OrderLineDraft {
  const t = terms.find(x => x.itemId === itemId), base = { ...unfill(line), itemId }
  return t ? fill(base, { price: formatMoney(t.netPrice), vat: t.taxRate === '0' ? '' : t.taxRate.replace('.', ',') }) : base
}
export const unlinkContract = (lines: OrderLineDraft[]): OrderLineDraft[] => lines.map(unfill)
/** Thêm mọi dòng cam kết còn được đặt, lượng gợi ý = lượng còn lại. */
export function addTerms(lines: OrderLineDraft[], terms: ContractTerm[], blank: () => OrderLineDraft): OrderLineDraft[] {
  const kept = lines.filter(l => l.itemId || l.qty.trim() || l.price.trim())
  return [...kept, ...terms.filter(t => !nonPositive(t.remainingQty) && !kept.some(l => l.itemId === t.itemId)).map(t => fill(applyTerm(blank(), t.itemId, terms), { qty: formatMoney(t.remainingQty) }))]
}
/** Lý do chưa lưu được với hợp đồng khung số lượng (null = được); máy chủ kiểm lại trong giao dịch. */
export function contractProblem(lines: OrderLineDraft[], terms: ContractTerm[]): string | null {
  for (const id of new Set(lines.map(l => l.itemId).filter(Boolean))) {
    const t = terms.find(x => x.itemId === id)
    if (!t) return 'Có vật tư không có trong hợp đồng đã chọn. Chọn lại vật tư hoặc bỏ liên kết hợp đồng.'
    const sum = addMoney(lines.filter(l => l.itemId === id).map(l => parseMoney(l.qty) ?? '0'))
    if (addMoney([t.remainingQty, '-' + sum]).startsWith('-')) return `${t.itemCode}: đặt ${formatMoney(sum)} ${t.unit}, hợp đồng chỉ còn ${formatMoney(t.remainingQty)}.`
  }
  return null
}
