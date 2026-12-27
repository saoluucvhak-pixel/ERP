/** Dòng đơn hàng kế thừa hợp đồng. Mỗi vật tư chỉ có một dòng cam kết trong một hợp đồng (máy chủ kiểm khi lập hợp đồng) nên chọn theo vật tư là đủ. */
import { fill, unfill } from './autofill.ts'
import { addMoney, formatMoney, parseMoney } from './money.ts'

/** `disc`: chiết khấu thương mại % trên dòng đơn (trống là không giảm). */
export interface OrderLineDraft { itemId: string; qty: string; basis: 'Quantity' | 'Bdmt'; price: string; vat: string; disc?: string; auto?: Partial<Record<'qty' | 'price' | 'vat', string>> }
export interface ContractTerm { itemId: string; itemCode: string; itemName: string; unit: string; netPrice: string; taxRate: string; remainingQty: string; discountRate?: string }
/** Hợp đồng đã chọn trên đơn, phần dùng để kiểm trước khi lưu. */
export interface ContractHead { code: string; currency: string; effectiveDate: string; expirationDate: string }
/** Giá hợp đồng của vật tư này đã trừ chiết khấu: dòng đơn không được giảm thêm. */
export const termDiscounted = (t: ContractTerm | undefined) => !!t?.discountRate && t.discountRate !== '0'
/** Loại tiền của đơn theo hợp đồng: đơn ghi VND là để trống. */
export const orderCurrencyOf = (contractCurrency: string | null | undefined): string | null => (!contractCurrency || contractCurrency === 'VND' ? null : contractCurrency)
const nonPositive = (v: string) => v === '0' || v.startsWith('-')

/** Chọn vật tư theo điều khoản hợp đồng: giá sau chiết khấu, thuế suất. Hợp đồng ghi thuế 0 không phân biệt được 0% với chưa khai, nên để trống cho người lập quyết định. */
export function applyTerm(line: OrderLineDraft, itemId: string, terms: ContractTerm[]): OrderLineDraft {
  const t = terms.find(x => x.itemId === itemId), base = { ...unfill(line), itemId, ...(termDiscounted(t) ? { disc: '' } : {}) }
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

/**
 * Lý do chưa lưu được đơn kế thừa hợp đồng (null = được): loại tiền khác hợp đồng, ngày đơn ngoài hiệu lực, giảm giá lần hai trên giá đã trừ chiết khấu.
 * Máy chủ kiểm lại cùng các điều kiện này khi lưu.
 */
export function contractTermsProblem(c: ContractHead, orderCurrency: string | null, orderDate: string, lines: OrderLineDraft[], terms: ContractTerm[]): string | null {
  const cur = (x: string | null | undefined) => x || 'VND'
  if (cur(c.currency) !== cur(orderCurrency)) return `Hợp đồng ${c.code} bằng ${cur(c.currency)}, đơn đang ghi ${cur(orderCurrency)}. Chọn đúng loại tiền của hợp đồng.`
  if (orderDate < c.effectiveDate || orderDate > c.expirationDate) return `Ngày đơn nằm ngoài hiệu lực hợp đồng ${c.code}. Sửa ngày đơn hoặc lập phụ lục gia hạn hợp đồng.`
  const i = lines.findIndex(l => l.disc?.trim() && termDiscounted(terms.find(t => t.itemId === l.itemId)))
  return i >= 0 ? `Dòng ${i + 1}: giá hợp đồng đã trừ chiết khấu, không giảm thêm trên đơn. Bỏ chiết khấu của dòng này.` : null
}
