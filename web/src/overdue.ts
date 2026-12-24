import { addMoney } from './money.ts'

export interface OverdueAmount { open: string; currency: string | null; openForeign: string | null; openFunctionalPart: string }

/** Tổng nợ quá hạn theo từng loại tiền phải trả. Hóa đơn ngoại tệ nợ nguyên tệ, riêng phần thuế nợ bằng tiền hạch toán; không quy đổi để cộng chung. */
export function overdueTotals(invoices: OverdueAmount[]): { functional: string; foreign: { currency: string; amount: string }[] } {
  const by = new Map<string, string[]>()
  for (const i of invoices) if (i.currency && i.openForeign && i.openForeign !== '0') by.set(i.currency, [...(by.get(i.currency) ?? []), i.openForeign])
  return { functional: addMoney(invoices.map(i => (i.currency ? i.openFunctionalPart : i.open))), foreign: [...by].map(([currency, v]) => ({ currency, amount: addMoney(v) })) }
}
