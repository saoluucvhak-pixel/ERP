// Đề nghị mua hàng: đọc các dòng trên biểu mẫu thành nội dung gửi. Chỉ bỏ dòng trống hoàn toàn; dòng có dữ liệu mà thiếu vật tư hay số sai thì chặn và chỉ đúng ô.
import { formatMoney, parseMoney } from './money.ts'

export interface RequestFormLine { itemId: string; qty: string; price: string; partnerId: string; note: string }
export type RequestField = 'item' | 'qty' | 'price'
export interface LineProblem { row: number; field: RequestField; message: string }
export interface RequestLineBody { itemId: string; quantity: string; estimatedPrice: string | null; suggestedPartnerId: string | null; note: string | null }

/** Dòng chưa gõ gì (kể cả khoảng trắng): bỏ khi lưu, không báo lỗi. */
export const isBlankLine = (l: RequestFormLine) => !l.itemId && !l.qty.trim() && !l.price.trim() && !l.partnerId && !l.note.trim()

/** Các dòng gửi lưu và lỗi theo từng ô. Có lỗi thì không gửi dòng nào, để không lưu thiếu dòng người dùng đã nhập. */
export function requestLines(lines: RequestFormLine[]): { lines: RequestLineBody[]; problems: LineProblem[] } {
  const out: RequestLineBody[] = [], problems: LineProblem[] = []
  lines.forEach((l, i) => {
    if (isBlankLine(l)) return
    const row = i + 1
    const quantity = l.qty.trim() ? parseMoney(l.qty) : null, price = l.price.trim() ? parseMoney(l.price) : null
    if (!l.itemId) {
      const has = [l.qty.trim() && `số lượng ${quantity ? formatMoney(quantity) : l.qty.trim()}`, l.price.trim() && `đơn giá ${price ? formatMoney(price) : l.price.trim()}`, l.partnerId && 'nhà cung cấp gợi ý', l.note.trim() && 'ghi chú'].filter(Boolean).join(', ')
      problems.push({ row, field: 'item', message: `Dòng ${row}: chưa chọn vật tư (dòng đã có ${has}). Chọn vật tư hoặc bấm "Bỏ dòng".` })
    }
    if (!l.qty.trim()) problems.push({ row, field: 'qty', message: `Dòng ${row}: nhập số lượng.` })
    else if (quantity == null) problems.push({ row, field: 'qty', message: `Dòng ${row}: số lượng "${l.qty.trim()}" không hợp lệ hoặc có hai cách hiểu.` })
    if (l.price.trim() && price == null) problems.push({ row, field: 'price', message: `Dòng ${row}: đơn giá dự kiến "${l.price.trim()}" không hợp lệ hoặc có hai cách hiểu.` })
    if (l.itemId && quantity != null && (!l.price.trim() || price != null))
      out.push({ itemId: l.itemId, quantity, estimatedPrice: price, suggestedPartnerId: l.partnerId || null, note: l.note.trim() || null })
  })
  return problems.length ? { lines: [], problems } : { lines: out, problems }
}
