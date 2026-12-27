import type { AskField, AskOptions } from './ask.ts'
import { formatDate, formatMoney, parseMoney, subMoney } from './money.ts'

/** Khoản ứng trước ngoại tệ còn mở của đối tượng (GET /invoices/{id}/advances). */
export interface InvoiceAdvance { lineId: string; voucherNumber: string; postingDate: string; description: string | null; currency: string; openForeign: string; openAmount: string; suggested: string }

const field = (a: InvoiceAdvance): AskField => ({
  key: a.lineId, type: 'money', optional: true, initial: Number(a.suggested) ? formatMoney(a.suggested) : '',
  label: `${a.voucherNumber} ngày ${formatDate(a.postingDate)}${a.description ? `, ${a.description}` : ''}: còn ${formatMoney(a.openForeign)} ${a.currency} (${formatMoney(a.openAmount)})`,
  check: v => {
    const amount = parseMoney(v)
    if (amount === null) return 'Số không hợp lệ.'
    return subMoney(a.openForeign, amount).startsWith('-') ? `Không quá ${formatMoney(a.openForeign)} ${a.currency} còn mở.` : null
  },
})

/** Hộp chọn khoản ứng trước thuộc hóa đơn; null khi đối tượng không còn khoản nào. */
export function advanceQuestion(options: InvoiceAdvance[]): AskOptions | null {
  if (options.length === 0) return null
  return {
    title: `Khoản ứng trước bằng ${options[0].currency}`, ok: 'Tiếp tục ghi sổ', fields: options.map(field),
    note: `Phần tiền hàng đã ứng trước ghi theo tỷ giá ngày ứng, phần còn lại theo tỷ giá hóa đơn. Phần mềm điền sẵn từ khoản cũ nhất; khoản nào không thuộc hóa đơn này thì xóa số.`,
  }
}

/** Tham số `advances` của lệnh ghi sổ: chuỗi rỗng nghĩa là đã xem và không dùng khoản nào. */
export const advancesParam = (values: Record<string, string>): string =>
  Object.entries(values).map(([id, v]) => [id, parseMoney(v)] as const).filter(([, v]) => v !== null && /[1-9]/.test(v)).map(([id, v]) => `${id}:${v}`).join(',')
