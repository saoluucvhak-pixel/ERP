// Tổng quan: mỗi khối số liệu có trạng thái riêng. Số 0 chỉ hiện khi máy chủ đã trả số; chưa tải, thiếu quyền hay lỗi thì hiện đúng lý do, không hiện 0.
import { ApiError, isStaleContext } from './api.ts'
import { addMoney } from './money.ts'

export type Part<T> = { state: 'ready'; value: T } | { state: 'forbidden' } | { state: 'error'; message: string }

/** Kết quả một lời gọi trong `Promise.allSettled` thành trạng thái của khối. Lời gọi của ngữ cảnh cũ (đổi công ty, đăng xuất) thì ném tiếp để bỏ cả lần tải. */
export function part<T>(r: PromiseSettledResult<T>): Part<T> {
  if (r.status === 'fulfilled') return { state: 'ready', value: r.value }
  const e = r.reason
  if (isStaleContext(e)) throw e
  if (e instanceof ApiError && e.status === 403) return { state: 'forbidden' }
  return { state: 'error', message: e instanceof Error && e.message ? e.message : 'Không tải được.' }
}

export const valueOf = <T>(p: Part<T> | null | undefined): T | null => (p?.state === 'ready' ? p.value : null)

/** Lý do một khối chưa có số: null khi đã có số. `p` null là đang tải lần đầu (hoặc vừa đổi ngày). */
export function partNote(p: Part<unknown> | null | undefined, what: string): string | null {
  if (!p) return `Đang tải ${what}…`
  if (p.state === 'forbidden') return `Không có quyền xem ${what}.`
  if (p.state === 'error') return `Không tải được ${what}: ${p.message} Bấm "Tải lại" để thử lại.`
  return null
}

export interface TbRowLite { accountId: string; closingDebit: string; closingCredit: string }

/**
 * Số dư cuối ngày của một tài khoản từ bảng cân đối đã tải. Bảng cân đối đã có mà không có dòng của tài khoản thì số dư đúng là 0;
 * bảng cân đối chưa tải, lỗi hay thiếu quyền thì trả null để màn hiện "—", không hiện 0.
 */
export function balanceOf(tb: Part<{ rows: TbRowLite[] }> | null | undefined, accountId: string): string | null {
  const t = valueOf(tb)
  if (!t) return null
  const r = t.rows.find(x => x.accountId === accountId)
  return r ? addMoney([r.closingDebit, '-' + r.closingCredit]) : '0'
}

export interface PeriodLite { id: string; periodNo: number; startDate: string; endDate: string; status: string }

/**
 * ERP 22: tình trạng kỳ kế toán ở khối Kiểm soát của Tổng quan. Danh sách kỳ chưa tải, lỗi hay thiếu quyền thì chỉ có lời báo (không hiện "0 kỳ đang mở / 0 kỳ", không nói "chưa có kỳ",
 * không cho mở Đối chiếu dữ liệu với kỳ đoán); đã tải thì kỳ chứa ngày xem, các kỳ đang mở.
 */
export function periodSummary<P extends PeriodLite>(p: Part<P[]> | null | undefined, asOf: string):
  { ready: false; note: string; retry: boolean } | { ready: true; current: P | undefined; open: P[]; total: number } {
  if (!p || p.state !== 'ready') return { ready: false, note: partNote(p, 'kỳ kế toán') ?? '', retry: p?.state === 'error' }
  return { ready: true, current: p.value.find(x => x.startDate <= asOf && asOf <= x.endDate), open: p.value.filter(x => x.status === 'Open'), total: p.value.length }
}
