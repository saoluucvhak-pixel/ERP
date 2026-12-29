import type { PasteRow } from './pastetable.ts'
import { parseMoney, subMoney } from './money.ts'
import { parseLots } from './lots.ts'

/** Một dòng bảng kiểm kê: tồn sổ sách tại ngày kiểm kê và số đếm thực tế người dùng nhập. */
export interface CountRow { itemId: string; code: string; name: string; unit: string; bookQty: string; actual: string; surplusValue: string; /** Phần kém phẩm chất nằm trong số đếm. */ damaged: string; cause: string
  /** Vật tư theo dõi lô, số sê-ri: số đếm từng lô dạng chữ (xem lots.ts); `serial` là vật tư theo số sê-ri. */ lots?: string; serial?: boolean }

/** Điền số đếm dán từ Excel vào đúng vật tư. Vật tư kho chưa có tồn sổ sách thì thêm dòng tồn 0 (hàng thừa). Vật tư không có trong bảng dán giữ nguyên.
 *  Giá trị hàng thừa là tổng tiền của đúng lượng thừa đã gõ: dán số đếm khác mà không kèm giá trị thì bỏ giá trị cũ (quay về đơn giá sổ), không giữ tổng tiền của lượng cũ. */
export function applyCount(rows: CountRow[], pasted: PasteRow[], items: { id: string; code: string; name: string; unit: string }[]): CountRow[] {
  const typed = new Map(pasted.map(r => [r.cells.item.value, { actual: r.cells.actual.value, value: r.cells.value?.value ?? '', damaged: r.cells.damaged?.value ?? '', cause: r.cells.cause?.value ?? '' }]))
  const known = new Set(rows.map(r => r.itemId))
  return [...rows.map(r => { const t = typed.get(r.itemId); return t ? { ...r, actual: t.actual, surplusValue: t.value || (t.actual === r.actual ? r.surplusValue : ''), damaged: t.damaged || r.damaged, cause: t.cause || r.cause } : r }),
    ...items.filter(i => typed.has(i.id) && !known.has(i.id)).map(i => ({ itemId: i.id, code: i.code, name: i.name, unit: i.unit, bookQty: '0', actual: typed.get(i.id)!.actual, surplusValue: typed.get(i.id)!.value, damaged: typed.get(i.id)!.damaged, cause: typed.get(i.id)!.cause }))]
}

/** Các dòng gửi lưu: chỉ mặt hàng đã nhập số đếm. Ô gõ sai thì báo lỗi, không lặng lẽ coi là chưa đếm. */
export function countLines(rows: CountRow[]) {
  const read = (text: string, code: string, what: string) => { if (!text.trim()) return null; const v = parseMoney(text); if (v === null) throw new Error(`${what} của ${code} không hợp lệ hoặc có hai cách hiểu. Sửa ô đó rồi lưu.`); return v }
  return rows.filter(r => { if (!r.actual.trim() && (r.damaged.trim() || r.cause.trim())) throw new Error(`Nhập số thực tế của ${r.code}.`); return r.actual.trim() }).map(r => {
    const countedQuantity = read(r.actual, r.code, 'Số thực tế')!, over = !subMoney(countedQuantity, r.bookQty).startsWith('-')
    const lots = r.lots?.trim() ? parseLots(r.lots, !!r.serial) : { lots: [] }
    if ('error' in lots) throw new Error(`${r.code}: ${lots.error}`)
    return { itemId: r.itemId, countedQuantity, damagedQuantity: read(r.damaged, r.code, 'Số kém phẩm chất') ?? '0', cause: r.cause.trim() || null, surplusValue: over ? read(r.surplusValue, r.code, 'Giá trị hàng thừa') : null,
      ...(lots.lots.length ? { lots: lots.lots } : {}) }
  })
}
