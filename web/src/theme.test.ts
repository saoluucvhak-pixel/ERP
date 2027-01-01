import { test } from 'node:test'
import assert from 'node:assert/strict'
import { existsSync, readFileSync } from 'node:fs'
import { DEFAULT_LOOK, PHOTOS, SKINS, lookAttributes, parseLook } from './theme.ts'

const css = readFileSync(new URL('./themes.css', import.meta.url), 'utf8')
type Rgb = number[]
const rgb = (hex: string): Rgb => { const h = hex.length === 4 ? [...hex.slice(1)].map(c => c + c).join('') : hex.slice(1); return [0, 2, 4].map(i => parseInt(h.slice(i, i + 2), 16)) }
const luminance = (c: Rgb) => { const [r, g, b] = c.map(v => v / 255).map(v => (v <= .03928 ? v / 12.92 : ((v + .055) / 1.055) ** 2.4)); return .2126 * r + .7152 * g + .0722 * b }
const contrast = (a: Rgb, b: Rgb) => { const [x, y] = [luminance(a), luminance(b)].sort((p, q) => q - p); return (x + .05) / (y + .05) }

/** Biến màu của một kiểu, gộp phần chung `[data-skin]` với phần riêng, giống thứ tự trình duyệt áp dụng. */
function tokens(skin: string, dark: boolean): Record<string, string> {
  const own = dark ? `[data-skin="${skin}"][data-theme="dark"]` : `[data-skin="${skin}"]`
  const out: Record<string, string> = {}
  let found = false
  for (const line of css.split('\n').map(l => l.trim())) {
    const at = line.indexOf(' {'); const selector = line.slice(0, at)
    if (at < 0 || ![ '[data-skin]', ...(dark ? ['[data-skin][data-theme="dark"]'] : []), own].includes(selector)) continue
    if (selector === own) found = true
    for (const [, k, v] of line.matchAll(/--([\w-]+): ([^;]+);/g)) out[k] = v
  }
  assert.ok(found, `thiếu bảng màu ${own}`)
  return out
}
const looks = SKINS.flatMap(s => [...(s.darkOnly ? [] : [{ s, dark: false }]), { s, dark: true }])
const hexes = (v: string) => v.match(/#[0-9a-f]{6}\b|#[0-9a-f]{3}\b/g)!.map(rgb)

for (const { s, dark } of looks.filter(l => l.s.key !== 'macdinh'))   // kiểu mặc định giữ nguyên màu cũ
  test(`${s.name} ${dark ? 'tối' : 'sáng'}: chữ, nút, trạng thái đạt tương phản 4,5:1`, () => {
    const t = tokens(s.key, dark)
    const low: string[] = []
    const check = (fg: string, bg: string) => { for (const b of hexes(t[bg])) { const c = contrast(hexes(t[fg])[0], b); if (c < 4.5) low.push(`${fg} trên ${bg}: ${c.toFixed(2)}`) } }
    for (const bg of ['bg', 'panel', 'head']) for (const fg of ['text', 'muted', 'accent', 'danger', 'ok', 'warn']) check(fg, bg)
    check('accent-text', 'accent'); check('sidebar-text', 'sidebar'); check('sidebar-title', 'sidebar')
    if (s.glass) check('sidebar-active-text', 'sidebar-active')
    assert.deepEqual(low, [])
  })

// R14 (01/01/2027): nút chính của mọi kiểu, kể cả kiểu mặc định, đạt 4,5:1. Kiểu mặc định chỉ đổi riêng cặp màu nút (--primary), màu nhấn khác giữ nguyên.
for (const { s, dark } of looks)
  test(`${s.name} ${dark ? 'tối' : 'sáng'}: chữ trên nút chính đạt tương phản 4,5:1`, () => {
    const t = tokens(s.key, dark)
    // Cặp màu nút khai ở dòng sáng cũng áp cho chế độ tối (cùng bộ chọn thấp hơn), nên dòng tối phải khai lại.
    if (dark && !s.darkOnly && tokens(s.key, false)['primary']) assert.ok(t['primary'] && t['primary-text'], 'dòng tối phải khai lại --primary, --primary-text')
    const bg = t['primary'] ?? t['accent'], fg = t['primary-text'] ?? t['accent-text']
    for (const b of hexes(bg)) assert.ok(contrast(hexes(fg)[0], b) >= 4.5, `${fg} trên ${bg}: ${contrast(hexes(fg)[0], b).toFixed(2)}`)
  })

// R14 (01/01/2027): mục menu đang chọn có chữ đạt 4,5:1 trên nền của nó ở mọi kiểu, kể cả mặc định (nền đặc; kiểu kính dùng nền trong suốt pha màu, đo ở e2e).
for (const { s, dark } of looks.filter(l => !l.s.glass))
  test(`${s.name} ${dark ? 'tối' : 'sáng'}: mục menu đang chọn đạt tương phản 4,5:1`, () => {
    const t = tokens(s.key, dark), bg = t['sidebar-active']
    if (!bg || !/^#/.test(bg.trim())) return   // pha màu (color-mix): đo bằng trình duyệt
    const fg = t['sidebar-active-text'] ?? t['sidebar-title']
    assert.ok(contrast(hexes(fg)[0], hexes(bg)[0]) >= 4.5, `${fg} trên ${bg}: ${contrast(hexes(fg)[0], hexes(bg)[0]).toFixed(2)}`)
  })

test('kiểu kính có đủ ba ảnh nền nằm sẵn trong phần mềm và có nền đặc dự phòng', () => {
  const images = [...css.matchAll(/url\("([^"]+)"\)/g)].map(m => m[1])
  assert.equal(new Set(images).size, PHOTOS.length * 3)
  for (const i of images) assert.ok(i.startsWith('/themes/') && existsSync(new URL(`../public${i}`, import.meta.url)), i)
  assert.match(css, /prefers-reduced-transparency: no-preference/)
  assert.match(css, /@supports \(backdrop-filter/)
})

test('bảng màu chỉ áp cho màn hình, bản in giữ màu sáng gốc', () => {
  const screen = css.slice(css.indexOf('@media screen {'), css.indexOf('\n}\n'))
  assert.equal(css.replace(screen, '').match(/^\s*:?\[?(html)?\[data-/gm), null)
  assert.doesNotMatch(readFileSync(new URL('./index.css', import.meta.url), 'utf8'), /prefers-color-scheme/)
})

test('lựa chọn đã lưu bị hỏng hoặc quá cũ thì về mặc định từng phần', () => {
  assert.deepEqual(parseLook(null), DEFAULT_LOOK)
  assert.deepEqual(parseLook('{hỏng'), DEFAULT_LOOK)
  assert.deepEqual(parseLook('{"skin":"luc","mode":"xx","photo":"thong"}'), { skin: 'luc', mode: 'auto', photo: 'thong' })
})

test('chế độ sáng, tối, theo máy; Kính Đêm luôn tối; màu phẳng không mang ảnh nền', () => {
  assert.deepEqual(lookAttributes(DEFAULT_LOOK, true), { 'data-skin': 'macdinh', 'data-theme': 'dark', 'data-photo': undefined })
  assert.equal(lookAttributes({ skin: 'suong', mode: 'light', photo: null }, true)['data-theme'], 'light')
  assert.deepEqual(lookAttributes({ skin: 'dem', mode: 'light', photo: null }, false), { 'data-skin': 'dem', 'data-theme': 'dark', 'data-photo': 'thung' })
})
