/** Bộ lọc cá nhân có đặt tên, lưu trên máy này theo người dùng, công ty và màn hình. Khoảng ngày theo mốc nhanh được lưu dạng tương đối (mở lại tháng sau vẫn là "Tháng này" của tháng đó). */
import type { FilterState } from './filterstate.ts'

export interface SavedFilter {
  name: string; q: string; sel: Record<string, string>; chip: string | null; preset: string | null; from: string; to: string
  /** Ghim: hiện thành nút trên thanh lọc, bấm một lần là áp. */
  pinned?: boolean
  /** Mặc định: tự áp khi mở màn mà chưa lọc gì. Mỗi màn có tối đa một bộ lọc mặc định. */
  isDefault?: boolean
}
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
/** Mốc nhanh người dùng vừa bấm (`s.preset`) được ưu tiên khi nhiều mốc trùng khoảng (thứ Hai: "Hôm nay" và "Tuần này"; cuối tháng: "Tháng này" và "Cả tháng này"). */
export const describeFilter = (name: string, s: FilterState, presets: Preset[]): SavedFilter => {
  const same = (p: Preset) => p.from === s.from && p.to === s.to
  const clicked = s.preset ? presets.find(p => p.key === s.preset && same(p)) : undefined
  return { name, q: s.q, sel: Object.fromEntries(Object.entries(s.sel).filter(([, v]) => v)), chip: s.chip, preset: (clicked ?? presets.find(same))?.key ?? null, from: s.from, to: s.to }
}
export function writeSaved(store: Store, key: string, list: SavedFilter[]) { store.setItem(key, JSON.stringify([...list].sort((a, b) => a.name.localeCompare(b.name, 'vi')))) }
/** Lưu trùng tên thì thay điều kiện của bộ lọc cũ cùng tên, giữ ghim và mặc định. */
export const putSaved = (list: SavedFilter[], f: SavedFilter) => {
  const old = list.find(x => x.name === f.name)
  return [...list.filter(x => x.name !== f.name), { ...f, ...(old?.pinned ? { pinned: true } : {}), ...(old?.isDefault ? { isDefault: true } : {}) }]
}

/** Đổi tên; tên trống hoặc trùng bộ lọc khác thì báo, không ghi đè. */
export function renameSaved(list: SavedFilter[], from: string, to: string): SavedFilter[] | { problem: string } {
  const name = to.trim()
  if (!name) return { problem: 'Tên bộ lọc không được để trống.' }
  if (name !== from && list.some(x => x.name === name)) return { problem: `Đã có bộ lọc tên "${name}". Chọn tên khác.` }
  return list.map(x => (x.name === from ? { ...x, name } : x))
}

/** Nhân bản thành "Tên (bản sao)", "(bản sao 2)"…; bản sao không ghim, không mặc định. */
export function duplicateSaved(list: SavedFilter[], name: string): { list: SavedFilter[]; name: string } {
  const f = list.find(x => x.name === name)
  if (!f) return { list, name }
  let copy = `${name} (bản sao)`
  for (let i = 2; list.some(x => x.name === copy); i++) copy = `${name} (bản sao ${i})`
  const { pinned: _p, isDefault: _d, ...rest } = f
  return { list: [...list, { ...rest, name: copy }], name: copy }
}

export const togglePinned = (list: SavedFilter[], name: string): SavedFilter[] => list.map(x => (x.name === name ? { ...x, pinned: !x.pinned } : x))

/** Đặt bộ lọc mặc định của màn (null: bỏ mặc định). Chỉ một bộ lọc là mặc định. */
export const setDefaultSaved = (list: SavedFilter[], name: string | null): SavedFilter[] =>
  list.map(({ isDefault: _d, ...x }) => (x.name === name ? { ...x, isDefault: true } : x))

export const defaultSaved = (list: SavedFilter[]) => list.find(x => x.isDefault) ?? null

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
  return { state: { q: f.q, sel: { ...f.sel }, chip: f.chip, from: range.from, to: range.to, preset: f.preset } }
}
