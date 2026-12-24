import { post } from './api'
import { askForm } from './ask'
import { STATUS_VI } from './common'
import { formatDate, formatMoney } from './money'

export interface VoucherSuspect { id: string; number: string; postingDate: string; description: string; status: string; amount: string }

export const suspectNote = (hits: VoucherSuspect[]) => [
  'Cùng tài khoản, đối tượng, số tiền và ngày gần nhau:',
  ...hits.map(h => `${h.number}, ${formatDate(h.postingDate)}, ${formatMoney(h.amount)} đồng, ${(STATUS_VI[h.status] ?? h.status).toLowerCase()}: ${h.description}`),
  'Nếu là cùng một nghiệp vụ thì bấm Xem lại và dùng chứng từ đã có. Hai khoản khác nhau thì vẫn lưu được.'].join('\n')

/** Hỏi lại khi đã có chứng từ giống nội dung sắp lưu. true = không có gì đáng ngờ hoặc người dùng vẫn muốn lưu. */
export async function confirmNotDuplicate(body: unknown, excludeId?: string): Promise<boolean> {
  const q = new URLSearchParams(excludeId ? { excludeId } : {})
  const hits = await post<VoucherSuspect[]>(`/vouchers/suspects?${q}`, body)
  return hits.length === 0 || await askForm({ title: 'Có thể đã nhập chứng từ này', note: suspectNote(hits), ok: 'Vẫn lưu', cancel: 'Xem lại' }) !== null
}
