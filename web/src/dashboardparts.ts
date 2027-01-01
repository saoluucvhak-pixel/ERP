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
