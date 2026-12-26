import { addMoney, formatMoney, mulMoney, subMoney } from './money.ts'

/** Một dòng đang nhập, các số đã đọc: null là gõ sai hoặc chưa nhập. `unpriced`: giá theo số đo chưa có (BDMT) nên chưa tính được tiền. */
export interface AmountLine { quantity: string | null; price: string | null; discount?: string | null; tax?: string | null; unit?: string; unpriced?: boolean }
export interface DraftTotals { quantities: { unit: string; quantity: string }[]; net: string; tax: string; total: string; /** Dòng chưa đủ số để tính tiền. */ missing: number; /** Dòng giá theo BDMT. */ unpriced: number }

/** Tiền một dòng: làm tròn tiền sau chiết khấu rồi tới thuế như lúc lập hóa đơn. null khi chưa tính được. */
export function lineAmount(l: AmountLine, scale: number): { net: string; tax: string } | null {
  if (l.quantity == null || l.price == null) return null
  const net = mulMoney([l.quantity, l.price, subMoney('100', l.discount ?? '0'), '0.01'], scale)
  const tax = net == null ? null : mulMoney([net, l.tax ?? '0', '0.01'], scale)
  return net == null || tax == null ? null : { net, tax }
}

/** Tổng tạm tính của các dòng trên form. Số lượng cộng riêng theo đơn vị tính, vì cộng tấn với cái không có nghĩa. */
export function draftTotals(lines: AmountLine[], scale = 0): DraftTotals {
  const byUnit = new Map<string, string[]>(), nets: string[] = [], taxes: string[] = []
  let missing = 0, unpriced = 0
  for (const l of lines) {
    if (l.quantity != null) byUnit.set(l.unit ?? '', [...byUnit.get(l.unit ?? '') ?? [], l.quantity])
    if (l.unpriced && l.quantity != null && l.price != null) { unpriced++; continue }
    const m = lineAmount(l, scale)
    if (m) { nets.push(m.net); taxes.push(m.tax) } else missing++
  }
  const net = addMoney(nets), tax = addMoney(taxes)
  return { quantities: [...byUnit].map(([unit, q]) => ({ unit, quantity: addMoney(q) })), net, tax, total: addMoney([net, tax]), missing, unpriced }
}

/** Các dòng chữ đi kèm tổng: phần nào chưa nằm trong số tiền. */
export const totalsNote = (t: DraftTotals): string => [
  t.missing > 0 && `${t.missing} dòng chưa đủ số lượng hoặc đơn giá`,
  t.unpriced > 0 && `${t.unpriced} dòng giá theo BDMT, tính khi có kết quả đo`,
].filter(Boolean).join('; ')
export const quantitiesText = (t: DraftTotals): string => t.quantities.map(q => `${formatMoney(q.quantity)}${q.unit ? ` ${q.unit}` : ''}`).join(' + ')
