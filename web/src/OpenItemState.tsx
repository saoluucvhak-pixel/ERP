import type { OpenLoad } from './openitems'

/**
 * Dòng trạng thái dưới ô chọn khoản công nợ (ERP 25): đang tải, lỗi kèm Thử lại, hoặc không còn khoản nào tại ngày đang xem.
 * Lỗi không bao giờ hiện như "không còn khoản", để người dùng không kết luận nhầm là đã hết nợ.
 */
export function OpenItemState<T>({ load, what, day, onRetry, empty }: { load: OpenLoad<T> | null; what: string; day: string; onRetry: () => void; empty?: string }) {
  if (!load) return null
  if (load.status === 'loading') return <span className="muted" role="status">Đang tải {what} còn mở tại ngày {day}…</span>
  if (load.status === 'error')
    return <span className="msg error" role="alert">Chưa tải được {what} tại ngày {day}: {load.error.message}{' '}<button type="button" onClick={onRetry}>Thử lại</button></span>
  if (load.items.length === 0) return <span className="msg" role="status">{empty ?? `Không còn ${what} nào còn mở tại ngày ${day}.`}</span>
  return null
}
