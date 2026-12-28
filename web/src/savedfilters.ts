/** Bộ lọc cá nhân có đặt tên, lưu trên máy này theo người dùng, công ty và màn hình. Khoảng ngày theo mốc nhanh được lưu dạng tương đối (mở lại tháng sau vẫn là "Tháng này" của tháng đó). */
import type { FilterState } from './filterstate.ts'

export interface SavedFilter { name: string; q: string; sel: Record<string, string>; chip: string | null; preset: string | null; from: string; to: string }
export interface Preset { key: string; from: string; to: string }
type Store = Pick<Storage, 'getItem' | 'setItem'>

/**
 * Khóa nhớ bộ lọc trên máy: theo người dùng, công ty và màn hình, để người khác dùng chung máy hay công ty khác không nhận bộ lọc của mình (lỗi 6, 28/12/2026).
 * Chưa biết người dùng hoặc công ty thì không nhớ (null). Khóa cũ `hak.filter.<màn>` dùng chung mọi người nên không đọc nữa.
 */
export const filterKey = (user: string | null | undefined, company: string | null | undefined, id: string): string | null => (user && company ? `hak.filter.${user}.${company}.${id}` : null)
export const savedKey = (user: string, company: string, screen: string) => `hak.savedfilters.${user}.${company}.${screen}`
export function readSaved(store: Store, key: string): SavedFilter[] {
  try { const v = JSON.parse(store.getItem(key) ?? '[]'); return Array.isArray(v) ? v.filter(x => typeof x?.name === 'string') : [] } catch { return [] }
}
export const describeFilter = (name: string, s: FilterState, presets: Preset[]): SavedFilter =>
  ({ name, q: s.q, sel: Object.fromEntries(Object.entries(s.sel).filter(([, v]) => v)), chip: s.chip, preset: presets.find(p => p.from === s.from && p.to === s.to)?.key ?? null, from: s.from, to: s.to })
/** Lưu trùng tên thì thay bộ lọc cũ cùng tên. */
export function writeSaved(store: Store, key: string, list: SavedFilter[]) { store.setItem(key, JSON.stringify([...list].sort((a, b) => a.name.localeCompare(b.name, 'vi')))) }
export const putSaved = (list: SavedFilter[], f: SavedFilter) => [...list.filter(x => x.name !== f.name), f]

/**
 * Áp bộ lọc đã lưu. Điều kiện không còn dùng được (trạng thái, nhóm đã bỏ, ô chọn màn không còn) thì KHÔNG áp và báo rõ, không âm thầm áp điều kiện người dùng không thấy.
 * `keys`: các khóa hợp lệ của màn không nằm trong `selects` (ví dụ tài khoản ở màn Chứng từ chọn bằng ô riêng).
 */
export function applySaved(f: SavedFilter, presets: Preset[], selects: { key: string; label: string; options: { value: string }[] }[], chips: { key: string }[], keys: string[] = []): { state: FilterState } | { problem: string } {
  const gone = Object.entries(f.sel).filter(([k, v]) => v && !selects.some(s => s.key === k) && !keys.includes(k)).map(([k]) => `ô "${k}" màn này không còn`)
  const lost = [...selects.filter(s => f.sel[s.key] && s.options.length > 0 && !s.options.some(o => o.value === f.sel[s.key])).map(s => s.label), ...gone, ...(f.chip && !chips.some(c => c.key === f.chip) ? ['lọc nhanh'] : [])]
  const range = f.preset ? presets.find(p => p.key === f.preset) : f
  if (!range) lost.push('khoảng ngày')
  if (lost.length || !range) return { problem: `Bộ lọc "${f.name}" có điều kiện không còn dùng được: ${lost.join(', ')}. Đặt lại điều kiện rồi lưu lại bộ lọc.` }
  return { state: { q: f.q, sel: { ...f.sel }, chip: f.chip, from: range.from, to: range.to } }
}
