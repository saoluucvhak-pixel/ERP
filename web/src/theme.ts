import { useSyncExternalStore } from 'react'

export type Mode = 'light' | 'dark' | 'auto'
export type Photo = 'keo' | 'thung' | 'thong'
export interface Skin { key: string; name: string; glass?: boolean; /** Ảnh nền khi người dùng chưa chọn ảnh khác. */ photo?: Photo; /** Kiểu chỉ có chế độ tối. */ darkOnly?: boolean }

/** Màu của từng kiểu nằm ở themes.css; tên và khóa trùng với HAK_KHO_OFFLINE để người dùng nhận ra ngay. */
export const SKINS: Skin[] = [
  { key: 'suong', name: 'Kính Sương', glass: true, photo: 'keo' },
  { key: 'luc', name: 'Kính Lục', glass: true, photo: 'keo' },
  { key: 'dem', name: 'Kính Đêm', glass: true, photo: 'thung', darkOnly: true },
  { key: 'macdinh', name: 'Mặc định' },
  { key: 'luxe', name: 'Luxury HAK' },
  { key: 'ngoc', name: 'Xanh ngọc' },
  { key: 'emerald', name: 'Lục bảo' },
  { key: 'sapphire', name: 'Lam ngọc' },
  { key: 'ruby', name: 'Hồng ngọc' },
  { key: 'champagne', name: 'Vàng champagne' },
  { key: 'neutral', name: 'Trung tính' },
]
export const PHOTOS: { key: Photo; name: string }[] = [{ key: 'keo', name: 'Rừng keo' }, { key: 'thung', name: 'Thung lũng' }, { key: 'thong', name: 'Rừng thông' }]
export const MODES: { key: Mode; name: string }[] = [{ key: 'light', name: 'Sáng' }, { key: 'dark', name: 'Tối' }, { key: 'auto', name: 'Theo máy' }]

export interface Look { skin: string; mode: Mode; photo: Photo | null }
export const DEFAULT_LOOK: Look = { skin: 'macdinh', mode: 'auto', photo: null }

/** Lựa chọn đã lưu có thể cũ hoặc bị sửa tay: phần nào không nhận ra thì về mặc định. */
export function parseLook(raw: string | null): Look {
  let v: Partial<Look> | null = null
  try { v = JSON.parse(raw ?? 'null') } catch { /* bản lưu hỏng */ }
  return {
    skin: SKINS.find(s => s.key === v?.skin)?.key ?? DEFAULT_LOOK.skin,
    mode: MODES.find(m => m.key === v?.mode)?.key ?? DEFAULT_LOOK.mode,
    photo: PHOTOS.find(p => p.key === v?.photo)?.key ?? null,
  }
}

const skinOf = (key: string) => SKINS.find(s => s.key === key) ?? SKINS.find(s => s.key === DEFAULT_LOOK.skin)!

/** Thuộc tính gắn lên <html> (hoặc lên ô xem trước) để themes.css chọn đúng bảng màu và ảnh. */
export function lookAttributes(look: Look, systemDark: boolean) {
  const skin = skinOf(look.skin)
  const dark = skin.darkOnly || look.mode === 'dark' || (look.mode === 'auto' && systemDark)
  return { 'data-skin': skin.key, 'data-theme': dark ? 'dark' : 'light', 'data-photo': skin.glass ? look.photo ?? skin.photo : undefined }
}

const KEY = 'hak.look'
let look = DEFAULT_LOOK
const listeners = new Set<() => void>()
export const systemDark = () => window.matchMedia('(prefers-color-scheme: dark)').matches

function apply(next: Look) {
  look = next
  for (const [k, v] of Object.entries(lookAttributes(look, systemDark()))) if (v) document.documentElement.setAttribute(k, v); else document.documentElement.removeAttribute(k)
  listeners.forEach(f => f())
}

/** Gọi một lần trước khi dựng giao diện. Lựa chọn lưu theo máy, dùng chung cho mọi tài khoản và mọi tab trên máy đó. */
export function startTheme() {
  const read = () => { try { return parseLook(localStorage.getItem(KEY)) } catch { return DEFAULT_LOOK } }
  apply(read())
  window.matchMedia('(prefers-color-scheme: dark)').addEventListener('change', () => apply(look))
  window.addEventListener('storage', e => { if (e.key === KEY || e.key === null) apply(read()) })
}

export function setLook(change: Partial<Look>) {
  const next = { ...look, ...change }
  try { localStorage.setItem(KEY, JSON.stringify(next)) } catch { /* máy không cho lưu: chỉ đổi trong phiên này */ }
  apply(next)
}

export const useLook = () => useSyncExternalStore(f => { listeners.add(f); return () => { listeners.delete(f) } }, () => look)
