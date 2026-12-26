import { parseMoney, parseWholeNumber } from './money.ts'

export type CitField = [key: string, label: string, kind: 'text' | 'money' | 'rate' | 'year', required?: boolean]
/** value: giá trị gửi đi. error: lý do ô bị từ chối. Ô bắt buộc còn trống không có value lẫn error: chưa nhập chứ chưa sai. */
export interface CitCell { value?: string | number | null; error?: string }

/** Đọc một ô của phụ lục 03-3A, 03-8. Tiền trên tờ khai là số đồng nguyên nên số có phần lẻ bị từ chối, không tự làm tròn. */
export function readCitField([, , kind, required]: CitField, text: string): CitCell {
  const v = text.trim()
  if (!v) return required ? {} : { value: kind === 'money' || kind === 'rate' ? '0' : null }
  if (kind === 'text') return { value: v }
  if (kind === 'year') { const n = parseWholeNumber(v); return n !== null && n <= 9999 ? { value: n } : { error: 'chỉ nhập số nguyên, tối đa 4 chữ số' } }
  const m = parseMoney(v)
  if (m === null) return { error: /^\s*[-\u2212]/.test(v) ? 'không nhận số âm' : kind === 'rate' ? 'không phải tỷ lệ hợp lệ, ví dụ đúng: 10 hoặc 8,5' : 'không phải số hợp lệ, ví dụ đúng: 1.234.567' }
  if (kind === 'rate') return Number(m) <= 100 ? { value: m } : { error: 'tỷ lệ không được quá 100' }
  return /\.\d*[1-9]/.test(m) ? { error: 'số tiền phải là đồng nguyên, không nhập phần lẻ sau dấu phẩy' } : { value: m.split('.')[0] }
}
