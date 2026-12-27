import { post } from './api'
import { askForm, askText } from './ask'
import { formatDate, formatMoney, parseMoney, today } from './money'

export type ReliefKind = 'Refund' | 'Exemption'
export const reliefWord = (kind: ReliefKind) => (kind === 'Refund' ? 'hoàn' : 'miễn giảm')

/** Ghi một dòng sổ thuế được hoàn, miễn giảm. Trả lời câu báo kết quả, hoặc null khi người dùng thôi. */
export async function addRelief(kind: ReliefKind, settled: boolean): Promise<string | null> {
  const word = reliefWord(kind), what = `số thuế ${settled ? 'đã' : 'được'} ${word}`
  const v = await askForm({ title: `Ghi ${what}`, ok: 'Lưu', note: 'Chỉ để theo dõi, không tạo bút toán. Ghi sai thì hủy dòng rồi ghi lại.', fields: [
    { key: 'documentNo', label: 'Số văn bản, chứng từ' }, { key: 'documentDate', label: 'Ngày văn bản, chứng từ', type: 'date', initial: today() }, { key: 'entryDate', label: 'Ngày ghi sổ', type: 'date', initial: today() },
    { key: 'amount', label: 'Số tiền thuế', type: 'money', check: x => (parseMoney(x) === null ? 'Số tiền không hợp lệ.' : null) },
    { key: 'description', label: 'Diễn giải', initial: settled ? (kind === 'Refund' ? 'Nhận tiền hoàn thuế GTGT' : 'Thuế GTGT đã miễn giảm') : `Quyết định ${word} thuế GTGT` }] })
  if (!v) return null
  const amount = parseMoney(v.amount)
  await post('/books/vat-relief', { kind, settled, amount, entryDate: v.entryDate, documentNo: v.documentNo, documentDate: v.documentDate, description: v.description })
  return `Đã ghi ${what} ${formatMoney(amount)}.`
}

export async function voidRelief(row: { id: string; documentNo: string; entryDate: string }): Promise<string | null> {
  const reason = await askText('Lý do hủy', '', { note: `Hủy dòng ${row.documentNo} ngày ${formatDate(row.entryDate)}. Dòng đã hủy không dùng lại được.` })
  if (!reason) return null
  await post(`/books/vat-relief/${row.id}/void`, { reason })
  return `Đã hủy dòng ${row.documentNo}.`
}
