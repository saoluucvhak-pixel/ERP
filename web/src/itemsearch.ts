import { fold } from './filter.ts'

/** Một mục chọn được trong ô tìm. `label` thay cho cách hiện "mã – tên (đơn vị)". */
export interface SearchItem { id: string; code: string; name: string; unit?: string; label?: string }
export const itemLabel = (i: SearchItem) => i.label ?? `${i.code} – ${i.name}${i.unit ? ` (${i.unit})` : ''}`

/** Số mục hiện tối đa trong danh sách; còn nữa thì nhắc gõ thêm. */
export const SHOWN = 50

/**
 * Tìm theo mã hoặc tên, không phân biệt hoa thường và dấu, mọi từ đều phải có. Thứ tự: đúng mã, mã bắt đầu bằng, mã có chứa, tên có từ bắt đầu bằng, còn lại;
 * cùng hạng thì giữ thứ tự của danh mục. Chữ trống trả cả danh mục.
 */
export function searchItems<T extends SearchItem>(items: T[], query: string, shown = SHOWN): { hits: T[]; more: number } {
  const q = fold(query).trim().replace(/\s+/g, ' '), words = q.split(' ')
  if (!q) return { hits: items.slice(0, shown), more: Math.max(0, items.length - shown) }
  const ranked: T[][] = [[], [], [], [], []]
  for (const i of items) {
    const code = fold(i.code), name = fold(i.name), all = `${code} ${name} ${fold(i.label ?? '')}`
    if (!words.every(w => all.includes(w))) continue
    ranked[code === q ? 0 : code.startsWith(q) ? 1 : code.includes(q) ? 2 : ` ${name}`.includes(` ${q}`) ? 3 : 4].push(i)
  }
  const found = ranked.flat()
  return { hits: found.slice(0, shown), more: Math.max(0, found.length - shown) }
}

/**
 * Các dòng của danh sách đang mở. Chưa gõ gì thì mục đang chọn luôn có mặt, đứng đầu khi nó nằm ngoài phần hiện được:
 * dòng sáng phải là mục đó, nếu không thì mở ô rồi bấm Tab sẽ nhận dòng trống và xóa mất lựa chọn.
 */
export function openRows<T extends SearchItem>(items: T[], query: string, value: string, shown = SHOWN): { hits: T[]; more: number } {
  const found = searchItems(items, query, shown), chosen = query.trim() ? undefined : items.find(i => i.id === value)
  return !chosen || found.hits.includes(chosen) ? found : { hits: [chosen, ...found.hits], more: found.more - 1 }
}

/**
 * Dòng sáng khi vừa mở danh sách: mục đang chọn. -1 khi mục đó không có trong danh sách (dữ liệu còn đang tải, hoặc đã bị lọc):
 * không sáng dòng nào, để Tab hay Enter không nhận nhầm dòng trống và xóa mất lựa chọn.
 */
export const startRow = (rows: readonly { id: string }[], value: string): number => rows.findIndex(r => r.id === value)

/** Mục chắc chắn là ý người gõ: đúng mã, hoặc là kết quả duy nhất. null khi còn phải chọn. */
export function settled<T extends SearchItem>(items: T[], query: string): T | null {
  const q = fold(query).trim()
  if (!q) return null
  const exact = items.filter(i => fold(i.code) === q)
  if (exact.length === 1) return exact[0]
  const { hits, more } = searchItems(items, query, 2)
  return hits.length === 1 && more === 0 ? hits[0] : null
}

/** Vị trí dòng sáng sau khi bấm mũi tên, Home, End, Page; ở hai đầu thì dừng lại. */
export function step(key: string, at: number, count: number): number {
  const to = key === 'ArrowDown' ? at + 1 : key === 'ArrowUp' ? at - 1 : key === 'PageDown' ? at + 10 : key === 'PageUp' ? at - 10 : at
  return count === 0 ? -1 : Math.min(count - 1, Math.max(0, to))
}
