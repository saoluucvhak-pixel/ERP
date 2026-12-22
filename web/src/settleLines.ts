/** Dòng thu/chi gắn khoản công nợ mở. Hàm thuần để kiểm thử; máy chủ kiểm tra lại đối tượng, tài khoản và số dư khi gửi duyệt và khi ghi sổ. */
import { addMoney, formatMoney, parseMoney } from './money.ts'

export interface SettleLine { amount: string; settle: string; /** Số tiền đã điền tự động từ khoản mở: khác số này là người dùng tự nhập. */ auto?: string }
export interface OpenRef { journalLineId: string; open: string; voucherNumber: string }
const exceeds = (a: string, b: string) => addMoney([b, '-' + a]).startsWith('-')
const typed = (l: SettleLine) => l.amount.trim() !== '' && l.amount !== l.auto

/** Gắn (hoặc bỏ gắn) khoản mở: số tự điền đổi theo khoản mới; số người dùng tự nhập được giữ nếu không vượt khoản mới. */
export function pickItem<L extends SettleLine>(l: L, item: OpenRef | undefined): L {
  const mine = typed(l) ? parseMoney(l.amount) : null
  if (!item) return { ...l, settle: '', amount: typed(l) ? l.amount : '', auto: undefined }
  const open = formatMoney(item.open)
  return { ...l, settle: item.journalLineId, amount: mine && !exceeds(mine, item.open) ? l.amount : open, auto: open }
}
/** Đổi đối tượng, nghiệp vụ hoặc loại phiếu: mọi khoản đã gắn đều không còn đúng. */
export const unlinkAll = <L extends SettleLine>(lines: L[]): L[] => lines.map(l => (l.settle ? pickItem(l, undefined) : l))

/** Lý do chưa lưu được (null = được). Không bao giờ gửi một khoản không có trong danh sách đang hiện. */
export function settleProblem(lines: SettleLine[], items: OpenRef[], ready: boolean): string | null {
  const linked = lines.filter(l => l.settle)
  if (linked.length === 0) return null
  if (!ready) return 'Danh sách khoản công nợ đang tải lại, vui lòng đợi rồi lưu.'
  for (const id of new Set(linked.map(l => l.settle))) {
    const item = items.find(i => i.journalLineId === id)
    if (!item) return 'Có dòng gắn khoản công nợ không còn mở ở ngày, đối tượng hoặc nghiệp vụ đang chọn. Chọn lại khoản hoặc để là ứng trước.'
    const sum = addMoney(linked.filter(l => l.settle === id).map(l => parseMoney(l.amount) ?? '0'))
    if (exceeds(sum, item.open)) return `Khoản ${item.voucherNumber}: tổng ${formatMoney(sum)} vượt số còn ${formatMoney(item.open)}. Tách phần vượt thành dòng ứng trước.`
  }
  return null
}
/** Thêm mỗi khoản một dòng, bỏ các dòng còn trống và khoản đã có. */
export function addOpenItems<L extends SettleLine>(lines: L[], items: OpenRef[], blank: (x: SettleLine) => L): L[] {
  const kept = lines.filter(l => l.settle || l.amount.trim())
  return [...kept, ...items.filter(i => !kept.some(l => l.settle === i.journalLineId)).map(i => pickItem(blank({ amount: '', settle: '' }), i))]
}
