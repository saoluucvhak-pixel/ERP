import type { PasteRow } from './pastetable.ts'
import { formatMoney, parseMoney, subMoney } from './money.ts'
import { parseLots } from './lots.ts'

/** Một dòng bảng kiểm kê: tồn sổ sách tại ngày kiểm kê và số đếm thực tế người dùng nhập. */
export interface CountRow { itemId: string; code: string; name: string; unit: string; bookQty: string; actual: string; surplusValue: string; /** Phần kém phẩm chất nằm trong số đếm. */ damaged: string; cause: string
  /** Vật tư theo dõi lô, số sê-ri: số đếm từng lô dạng chữ (xem lots.ts); `serial` là vật tư theo số sê-ri. */ lots?: string; serial?: boolean
  /** Lượng thừa (đã chuẩn hóa) mà `surplusValue` được nhập hay xác nhận cho. Lượng thừa đổi thì giá trị phải xác nhận lại. */ surplusFor?: string }

/** Lượng thừa đã chuẩn hóa (số đếm − tồn sổ, lớn hơn 0); null khi không thừa hoặc số đếm chưa đọc được. "12" và "12,000" là cùng một lượng. */
export function surplusQty(r: Pick<CountRow, 'actual' | 'bookQty'>): string | null {
  const a = r.actual.trim() ? parseMoney(r.actual) : null
  if (a == null) return null
  const d = subMoney(a, r.bookQty)
  return d === '0' || d.startsWith('-') ? null : d
}

/**
 * Giá trị hàng thừa của một dòng, cùng một quy tắc cho gõ tay và dán Excel:
 * `none` không thừa (giá trị đã gõ nếu có thì bỏ, không gửi), `book` thừa mà chưa nhập giá trị (máy chủ tính theo đơn giá sổ),
 * `ok` giá trị nhập cho đúng lượng thừa hiện tại, `changed` lượng thừa đã đổi sau khi nhập giá trị: phải xác nhận lại trước khi lưu.
 */
export function surplusState(r: CountRow): 'none' | 'book' | 'ok' | 'changed' {
  const q = surplusQty(r)
  if (q == null) return 'none'
  if (!r.surplusValue.trim()) return 'book'
  return r.surplusFor != null && subMoney(r.surplusFor, q) === '0' ? 'ok' : 'changed'
}

/** Người dùng gõ giá trị hàng thừa: giá trị đó là của lượng thừa đang hiện. */
export const typeSurplus = (r: CountRow, value: string): CountRow => ({ ...r, surplusValue: value, surplusFor: surplusQty(r) ?? undefined })
/** Giữ tổng tiền đã nhập cho lượng thừa mới (người dùng đã xem lại). */
export const keepSurplus = (r: CountRow): CountRow => ({ ...r, surplusFor: surplusQty(r) ?? undefined })

/** Điền số đếm dán từ Excel vào đúng vật tư. Vật tư kho chưa có tồn sổ sách thì thêm dòng tồn 0 (hàng thừa). Vật tư không có trong bảng dán giữ nguyên.
 *  Bảng dán có giá trị thì đó là giá trị của lượng thừa mới. Không kèm giá trị thì giữ giá trị đã nhập: cùng lượng thừa (kể cả khác cách viết) thì vẫn dùng,
 *  lượng thừa đổi thì phải xác nhận lại như khi gõ tay (`surplusState`), không thừa nữa thì bỏ khi lưu. */
export function applyCount(rows: CountRow[], pasted: PasteRow[], items: { id: string; code: string; name: string; unit: string }[]): CountRow[] {
  const typed = new Map(pasted.map(r => [r.cells.item.value, { actual: r.cells.actual.value, value: r.cells.value?.value ?? '', damaged: r.cells.damaged?.value ?? '', cause: r.cells.cause?.value ?? '' }]))
  const known = new Set(rows.map(r => r.itemId))
  const fill = (r: CountRow, t: { actual: string; value: string; damaged: string; cause: string }): CountRow => {
    const next = { ...r, actual: t.actual, damaged: t.damaged || r.damaged, cause: t.cause || r.cause }
    return t.value ? typeSurplus(next, t.value) : next
  }
  return [...rows.map(r => { const t = typed.get(r.itemId); return t ? fill(r, t) : r }),
    ...items.filter(i => typed.has(i.id) && !known.has(i.id)).map(i => fill({ itemId: i.id, code: i.code, name: i.name, unit: i.unit, bookQty: '0', actual: '', surplusValue: '', damaged: '', cause: '' }, typed.get(i.id)!))]
}

/** Các dòng gửi lưu: chỉ mặt hàng đã nhập số đếm. Ô gõ sai thì báo lỗi, không lặng lẽ coi là chưa đếm. Giá trị hàng thừa chỉ gửi khi đúng lượng thừa hiện tại. */
export function countLines(rows: CountRow[]) {
  const read = (text: string, code: string, what: string) => { if (!text.trim()) return null; const v = parseMoney(text); if (v === null) throw new Error(`${what} của ${code} không hợp lệ hoặc có hai cách hiểu. Sửa ô đó rồi lưu.`); return v }
  return rows.filter(r => { if (!r.actual.trim() && (r.damaged.trim() || r.cause.trim())) throw new Error(`Nhập số thực tế của ${r.code}.`); return r.actual.trim() }).map(r => {
    const countedQuantity = read(r.actual, r.code, 'Số thực tế')!, state = surplusState(r)
    if (state === 'changed') throw new Error(`${r.code}: giá trị hàng thừa ${formatMoney(parseMoney(r.surplusValue) ?? r.surplusValue)} nhập cho lượng thừa ${r.surplusFor ? formatMoney(r.surplusFor) : 'trước'}, nay lượng thừa là ${formatMoney(surplusQty(r)!)}. Bấm "Giữ giá trị" hoặc sửa ô giá trị rồi lưu.`)
    const lots = r.lots?.trim() ? parseLots(r.lots, !!r.serial) : { lots: [] }
    if ('error' in lots) throw new Error(`${r.code}: ${lots.error}`)
    return { itemId: r.itemId, countedQuantity, damagedQuantity: read(r.damaged, r.code, 'Số kém phẩm chất') ?? '0', cause: r.cause.trim() || null, surplusValue: state === 'ok' ? read(r.surplusValue, r.code, 'Giá trị hàng thừa') : null,
      ...(lots.lots.length ? { lots: lots.lots } : {}) }
  })
}
