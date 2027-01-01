// Biên bản kiểm nghiệm hàng mua (ERP 22): chỉ lưu được khi đã xem đủ dòng phiếu của đúng phiếu, đúng phiên bản, và mỗi dòng có số lượng đạt do người kiểm nghiệm nhập.
// Lỗi tải, đang tải, phản hồi của phiếu khác, ô để trống không bao giờ thành danh sách rỗng gửi lên (máy chủ cũ hiểu danh sách rỗng là đạt toàn bộ).
import { ApiError, isStaleContext } from './api.ts'
import { addMoney, formatMoney, parseMoney } from './money.ts'

export interface InspSourceLine { lineNo: number; itemId: string; quantity: string }
export interface InspItem { id: string; code: string; name: string; unit: string }

/** Dòng phiếu đang hiện trong biên bản, gắn với phiếu đã tải. */
export type InspLoad =
  | { state: 'loading'; receiptId: string }
  | { state: 'error'; receiptId: string; message: string; forbidden: boolean }
  | { state: 'ready'; receiptId: string; rowVersion: number; lines: InspSourceLine[]; items: InspItem[] }

export interface InspLinePayload { stockLineNo: number; acceptedQty: string; itemId: string; receivedQty: string }
export type InspCheck = { ok: true; lines: InspLinePayload[]; stockDocumentRowVersion: number } | { ok: false; reason: string }

/** Lỗi tải dòng phiếu thành trạng thái hiện trên màn (không thành danh sách rỗng). Lời gọi của ngữ cảnh cũ (đổi công ty) thì ném tiếp để bỏ lần tải. */
export function loadError(receiptId: string, e: unknown): InspLoad {
  if (isStaleContext(e)) throw e
  const forbidden = e instanceof ApiError && e.status === 403
  const message = forbidden ? 'Bạn không có quyền xem dòng phiếu nhập này.' : `Không tải được dòng phiếu nhập${e instanceof Error && e.message ? `: ${e.message}` : '.'}`
  return { state: 'error', receiptId, message, forbidden }
}

const isNegative = (v: string) => v.startsWith('-')

/** Điều kiện để nút Lưu biên bản bấm được, kèm nội dung gửi lên. `reason` là lý do hiện cho người dùng khi chưa lưu được. */
export function inspectionPayload(load: InspLoad | null, receiptId: string, accepted: Record<number, string>): InspCheck {
  if (!load || load.receiptId !== receiptId || load.state === 'loading') return { ok: false, reason: 'Đang tải dòng phiếu nhập…' }
  if (load.state === 'error') return { ok: false, reason: `${load.message} Chưa lưu được biên bản khi chưa xem đủ các dòng.` }
  if (load.lines.length === 0) return { ok: false, reason: 'Phiếu nhập không có dòng nào để kiểm nghiệm.' }
  const lines: InspLinePayload[] = []
  for (const l of load.lines) {
    if (!load.items.some(i => i.id === l.itemId)) return { ok: false, reason: `Không đọc được vật tư, đơn vị của dòng ${l.lineNo}; bấm Tải lại.` }
    const typed = (accepted[l.lineNo] ?? '').trim()
    if (typed === '') return { ok: false, reason: `Dòng ${l.lineNo} chưa nhập số lượng đạt (0 là không đạt).` }
    const q = parseMoney(typed)
    if (q == null) return { ok: false, reason: `Dòng ${l.lineNo}: số lượng đạt "${typed}" không hợp lệ.` }
    if (isNegative(q) || isNegative(addMoney([l.quantity, '-' + q]))) return { ok: false, reason: `Dòng ${l.lineNo}: số lượng đạt phải từ 0 đến số lượng nhận ${formatMoney(l.quantity)}.` }
    lines.push({ stockLineNo: l.lineNo, acceptedQty: q, itemId: l.itemId, receivedQty: l.quantity })
  }
  return { ok: true, lines, stockDocumentRowVersion: load.rowVersion }
}

/** Người kiểm nghiệm bấm "Điền đạt toàn bộ" sau khi xem các dòng: điền số nhận vào mọi ô, rồi vẫn phải bấm Lưu. Chỉ điền khi đã tải xong dòng của đúng phiếu. */
export function fillAllAccepted(load: InspLoad | null, receiptId: string): Record<number, string> | null {
  if (!load || load.receiptId !== receiptId || load.state !== 'ready' || load.lines.length === 0) return null
  return Object.fromEntries(load.lines.map(l => [l.lineNo, formatMoney(l.quantity)]))
}

/** Sau khi tải lại: giữ số đã nhập của dòng còn nguyên (cùng số dòng, vật tư, số nhận); dòng đã đổi thì bỏ số cũ để người kiểm nghiệm nhập lại. */
export function keepTyped(before: InspLoad | null, after: InspLoad, accepted: Record<number, string>): Record<number, string> {
  if (after.state !== 'ready') return accepted
  const old = before?.state === 'ready' && before.receiptId === after.receiptId ? before.lines : null
  const out: Record<number, string> = {}
  for (const l of after.lines) {
    if (accepted[l.lineNo] == null) continue
    const was = old?.find(o => o.lineNo === l.lineNo)
    if (old && (!was || was.itemId !== l.itemId || was.quantity !== l.quantity)) continue
    out[l.lineNo] = accepted[l.lineNo]
  }
  return out
}
