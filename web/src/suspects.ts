import { post } from './api'
import { askForm } from './ask'
import { STATUS_VI } from './labels'
import { formatDate, formatMoney } from './money'

export interface VoucherSuspect { id: string; number: string; postingDate: string; description: string; status: string; amount: string | null }

const SAME = 'Cùng tài khoản, đối tượng, số tiền và ngày gần nhau:'
export const suspectNote = (hits: VoucherSuspect[], same = SAME, unit = 'đồng') => [
  same,
  ...hits.map(h => `${h.number}, ${formatDate(h.postingDate)}, ${h.amount == null ? '' : `${formatMoney(h.amount)} ${unit}, `}${(STATUS_VI[h.status] ?? h.status).toLowerCase()}: ${h.description}`),
  'Nếu là cùng một nghiệp vụ thì bấm Xem lại và dùng chứng từ đã có. Hai khoản khác nhau thì vẫn lưu được.'].join('\n')

/** Hỏi lại khi đã có chứng từ giống nội dung sắp lưu. true = không có gì đáng ngờ hoặc người dùng vẫn muốn lưu. */
export async function confirmNotDuplicate(body: unknown, excludeId?: string): Promise<boolean> {
  const q = new URLSearchParams(excludeId ? { excludeId } : {})
  return askSuspects(await post<VoucherSuspect[]>(`/vouchers/suspects?${q}`, body))
}
/** Như trên cho phiếu thu, chi, báo nợ, báo có: máy chủ dựng bút toán theo quy tắc định khoản rồi mới so. */
export async function confirmDocNotDuplicate(body: unknown, excludeId?: string): Promise<boolean> {
  const q = new URLSearchParams(excludeId ? { excludeId } : {})
  return askSuspects(await post<VoucherSuspect[]>(`/documents/suspects?${q}`, body))
}
/** Hóa đơn: so bên mua hoặc bán, loại tiền, tổng thanh toán. */
export async function confirmInvoiceNotDuplicate(body: { currency: string | null }, excludeId?: string): Promise<boolean> {
  const q = new URLSearchParams(excludeId ? { excludeId } : {})
  return askSuspects(await post<VoucherSuspect[]>(`/invoices/suspects?${q}`, body), 'Cùng đối tượng, tổng thanh toán và ngày gần nhau:', body.currency ?? undefined)
}
/** Hóa đơn điều chỉnh tiền: so hóa đơn gốc, loại điều chỉnh, dòng gốc và số tiền. */
export const confirmAdjustmentNotDuplicate = async (body: unknown, currency?: string | null) =>
  askSuspects(await post<VoucherSuspect[]>('/invoices/adjustments/suspects', body), 'Cùng hóa đơn gốc, dòng, số tiền điều chỉnh và ngày gần nhau:', currency ?? undefined)
/** Đơn hàng: so đối tượng, loại tiền, mặt hàng và giá trị trước thuế (đơn chưa có giá thì so số lượng). */
export async function confirmOrderNotDuplicate(body: { currency: string | null }, excludeId?: string): Promise<boolean> {
  const q = new URLSearchParams(excludeId ? { excludeId } : {})
  return askSuspects(await post<VoucherSuspect[]>(`/orders/suspects?${q}`, body), 'Cùng đối tượng, mặt hàng, giá trị đơn và ngày đơn gần nhau:', body.currency ?? undefined)
}
/** Phiếu kho: so loại phiếu, kho, đối tượng, mặt hàng và giá trị (phiếu chưa có tiền thì so số lượng). */
export async function confirmStockNotDuplicate(body: unknown, excludeId?: string): Promise<boolean> {
  const q = new URLSearchParams(excludeId ? { excludeId } : {})
  return askSuspects(await post<VoucherSuspect[]>(`/stock-documents/suspects?${q}`, body), 'Cùng loại phiếu, kho, đối tượng, mặt hàng, cùng số lượng hoặc giá trị và ngày gần nhau:')
}
async function askSuspects(hits: VoucherSuspect[], same?: string, unit?: string): Promise<boolean> {
  return hits.length === 0 || await askForm({ title: 'Có thể đã nhập chứng từ này', note: suspectNote(hits, same, unit), ok: 'Vẫn lưu', cancel: 'Xem lại' }) !== null
}
