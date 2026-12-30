import { formatDate, formatMoney } from './money.ts'

/** Điều người ghi sổ hóa đơn mua phải thấy và xác nhận trước (GET /invoices/{id}/price-differences). */
export interface PriceWarning {
  kind: 'Price' | 'UninvoicedLine'
  lineNo: number; receiptNumber: string; itemCode: string | null; receiptValue: string; difference: string; inventoryPart: string; cogsPart: string
  quantityInStock: string; receiptQuantity: string; issuedAfterDate: string
  warehouses?: { warehouseCode: string; quantity: string; amount: string; moved: boolean }[] | null
  destinations: { accountCode: string | null; name: string; quantity: string; orders?: string | null }[] | null
  /** Phần chênh của hàng đã xuất theo nơi nhận hàng: dở dang của lệnh còn chạy, chi phí sửa chữa, giá vốn (kèm lý do khi lệnh đã chốt, hàng đã trả, đã thành tài sản). */
  issuedTo?: { accountCode: string; amount: string; note?: string | null }[] | null
}

const issuedText = (d: PriceWarning) => d.issuedTo?.length
  ? `hàng đã xuất ${formatMoney(d.cogsPart)} (${d.issuedTo.map(x => `${x.accountCode} ${formatMoney(x.amount)}${x.note ? `, ${x.note}` : ''}`).join('; ')})`
  : `giá vốn ${formatMoney(d.cogsPart)}`

const priceText = (d: PriceWarning, postingDate: string) =>
  `Dòng ${d.lineNo} – phiếu ${d.receiptNumber}: chênh ${formatMoney(d.difference)} → tồn kho ${formatMoney(d.inventoryPart)} (còn ${formatMoney(d.quantityInStock)}/${formatMoney(d.receiptQuantity)}), ${issuedText(d)}`
  + (d.warehouses?.some(x => x.moved) ? `. Phần tồn kho theo hàng đã chuyển: ${d.warehouses.map(x => `kho ${x.warehouseCode} ${formatMoney(x.amount)} (còn ${formatMoney(x.quantity)})`).join(', ')}` : '')
  + (d.issuedAfterDate !== '0' ? `. Có ${formatMoney(d.issuedAfterDate)} xuất sau ngày ghi sổ ${formatDate(postingDate)}: phần giá vốn này ghi vào ngày hóa đơn, không vào kỳ xuất` : '')
  + (d.destinations?.length ? `. Hàng của phiếu nhập này đã xuất: ${d.destinations.map(x => `${x.accountCode ? `${x.accountCode} ` : ''}${x.name} ${formatMoney(x.quantity)}${x.orders ? ` (lệnh sản xuất ${x.orders})` : ''}`).join(', ')}` : '')
  + (!d.issuedTo?.length && d.destinations?.some(x => x.orders) ? '. Phần giá vốn của hàng đã vào lệnh sản xuất ghi vào giá vốn, giá thành các lệnh không đổi' : '')

const outsideText = (d: PriceWarning) =>
  `Phiếu ${d.receiptNumber} dòng ${d.lineNo} (${d.itemCode}): ${formatMoney(d.receiptQuantity)} chưa có hóa đơn, `
  + (Number(d.receiptValue) === 0 ? 'vào kho với giá trị 0' : `vào kho theo giá tạm ${formatMoney(d.receiptValue)}`)

/** Hộp xác nhận trước khi ghi sổ; null khi không có gì phải xác nhận. */
export function priceConfirmation(warnings: PriceWarning[], postingDate: string): { title: string; note: string; ok: string } | null {
  if (warnings.length === 0) return null
  const prices = warnings.filter(w => w.kind === 'Price'), outside = warnings.filter(w => w.kind === 'UninvoicedLine')
  const parts = [
    ...prices.map(d => priceText(d, postingDate)),
    ...(outside.length ? [`Phiếu nhập còn nháp được ghi sổ cả phiếu, gồm cả dòng không có trong hóa đơn này:`, ...outside.map(outsideText),
      'Khi có hóa đơn của các dòng đó, phần chênh so với giá tạm sẽ điều chỉnh tồn kho hoặc giá vốn. Muốn khác thì bấm Hủy và nhập giá trên phiếu trước.'] : []),
    prices.length ? 'Ghi sổ và điều chỉnh như trên?' : 'Ghi sổ như trên?',
  ]
  return { title: outside.length === 0 ? 'Giá hóa đơn khác giá trị đã nhập kho' : prices.length === 0 ? 'Phiếu nhập còn dòng chưa có hóa đơn' : 'Giá khác phiếu nhập và còn dòng chưa có hóa đơn',
    note: parts.join('\n'), ok: prices.length ? 'Ghi sổ và điều chỉnh' : 'Ghi sổ cả phiếu' }
}
