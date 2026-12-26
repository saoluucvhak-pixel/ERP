import type { PasteRow } from './pastetable.ts'

/** Một dòng bảng kiểm kê: tồn sổ sách tại ngày kiểm kê và số đếm thực tế người dùng nhập. */
export interface CountRow { itemId: string; code: string; name: string; unit: string; bookQty: string; actual: string; surplusValue: string }

/** Điền số đếm dán từ Excel vào đúng vật tư. Vật tư kho chưa có tồn sổ sách thì thêm dòng tồn 0 (hàng thừa). Vật tư không có trong bảng dán giữ nguyên. */
export function applyCount(rows: CountRow[], pasted: PasteRow[], items: { id: string; code: string; name: string; unit: string }[]): CountRow[] {
  const typed = new Map(pasted.map(r => [r.cells.item.value, { actual: r.cells.actual.value, value: r.cells.value?.value ?? '' }]))
  const known = new Set(rows.map(r => r.itemId))
  return [...rows.map(r => { const t = typed.get(r.itemId); return t ? { ...r, actual: t.actual, surplusValue: t.value || r.surplusValue } : r }),
    ...items.filter(i => typed.has(i.id) && !known.has(i.id)).map(i => ({ itemId: i.id, code: i.code, name: i.name, unit: i.unit, bookQty: '0', actual: typed.get(i.id)!.actual, surplusValue: typed.get(i.id)!.value }))]
}
