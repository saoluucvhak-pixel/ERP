// Phương án sửa chữa TSCĐ: đọc các dòng vật tư trên biểu mẫu thành nội dung gửi. Chỉ bỏ dòng trống hoàn toàn;
// dòng đã gõ số lượng hoặc đơn giá mà chưa chọn vật tư thì chặn lưu và nói rõ, để dự toán không thiếu phần người dùng đã nhập.
import { formatMoney, parseMoney } from './money.ts'

export interface RepairMatLine { itemId: string; qty: string; price: string }
export interface RepairMatBody { itemId: string; quantity: string; unitPrice: string }

/** Dòng chưa gõ gì (kể cả chỉ có khoảng trắng): bỏ khi lưu, không báo lỗi. */
export const isBlankMat = (m: RepairMatLine) => !m.itemId && !m.qty.trim() && !m.price.trim()

/** Các dòng gửi lưu và lỗi theo dòng. Có lỗi thì không gửi dòng nào; đơn giá để trống là 0 như trước. */
export function repairMaterials(mats: RepairMatLine[]): { materials: RepairMatBody[]; problems: string[] } {
  const out: RepairMatBody[] = [], problems: string[] = []
  mats.forEach((m, i) => {
    if (isBlankMat(m)) return
    const row = i + 1, qty = m.qty.trim(), price = m.price.trim()
    const quantity = qty ? parseMoney(qty) : null, unitPrice = price ? parseMoney(price) : '0'
    if (!m.itemId) {
      const has = [qty && `số lượng ${quantity ? formatMoney(quantity) : qty}`, price && `đơn giá ${unitPrice ? formatMoney(unitPrice) : price}`].filter(Boolean).join(', ')
      problems.push(`Vật tư dòng ${row}: chưa chọn mã vật tư (dòng đã có ${has}). Chọn vật tư hoặc bấm "Bỏ" ở dòng đó.`)
    }
    if (!qty) problems.push(`Vật tư dòng ${row}: nhập số lượng.`)
    else if (quantity == null) problems.push(`Vật tư dòng ${row}: số lượng "${qty}" không hợp lệ.`)
    if (unitPrice == null) problems.push(`Vật tư dòng ${row}: đơn giá "${price}" không hợp lệ.`)
    if (m.itemId && quantity != null && unitPrice != null) out.push({ itemId: m.itemId, quantity, unitPrice })
  })
  return problems.length ? { materials: [], problems } : { materials: out, problems }
}
