import { formatMoney } from './money.ts'

export interface ReserveLine { itemCode: string; newlyReserved: string; waiting: string }

/** Câu báo sau khi giữ thêm hàng cho đơn bán. Số do máy chủ tính; ở đây chỉ diễn đạt. */
export function reserveText(number: string, lines: ReserveLine[]): string {
  const list = (key: 'newlyReserved' | 'waiting') => lines.filter(l => Number(l[key]) > 0).map(l => `${l.itemCode} ${formatMoney(l[key])}`).join(', ')
  const held = list('newlyReserved'), waiting = list('waiting')
  if (!waiting) return held ? `${number}: giữ thêm ${held}. Đơn đã giữ đủ hàng.` : `${number}: đơn đã giữ đủ hàng, không cần giữ thêm.`
  return `${number}: ${held ? `giữ thêm ${held}` : 'chưa giữ thêm được, kho chưa có hàng khả dụng'}; còn chờ hàng ${waiting}.`
}
