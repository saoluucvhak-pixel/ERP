import { addMoney, formatMoney, mulMoney, subMoney } from './money.ts'

/** Một dòng đang nhập, các số đã đọc: null là gõ sai hoặc chưa nhập (chiết khấu, thuế để trống thì truyền '0' hoặc bỏ trống trường). `unpriced`: giá theo số đo chưa có (BDMT) nên chưa tính được tiền. */
export interface AmountLine { quantity: string | null; price: string | null; discount?: string | null; tax?: string | null; unit?: string; unpriced?: boolean }
export interface DraftTotals { quantities: { unit: string; quantity: string }[]; net: string; tax: string; total: string; /** Dòng chưa đủ số để tính tiền. */ missing: number; /** Dòng giá theo BDMT. */ unpriced: number }

/**
 * Tiền một dòng theo đúng thứ tự của hóa đơn (InvoiceService.Price ở máy chủ): làm tròn tiền hàng, làm tròn tiền chiết khấu, lấy hiệu,
 * rồi mới tính thuế trên số sau chiết khấu. null khi chưa tính được: thiếu số lượng, đơn giá, hoặc chiết khấu, thuế suất gõ sai (null).
 * Chiết khấu, thuế suất không truyền (undefined) là 0.
 */
export function lineAmount(l: AmountLine, scale: number): { net: string; tax: string } | null {
  if (l.quantity == null || l.price == null || l.discount === null || l.tax === null) return null
  const gross = mulMoney([l.quantity, l.price], scale)
  if (gross == null) return null
  const pct = l.discount ?? '0'
  if (!/^\d+(\.\d+)?$/.test(pct) || Number(pct) > 100) return null
  const discount = mulMoney([gross, pct, '0.01'], scale)
  if (discount == null) return null
  const net = subMoney(gross, discount)
  const tax = mulMoney([net, l.tax ?? '0', '0.01'], scale)
  return tax == null ? null : { net, tax }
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
