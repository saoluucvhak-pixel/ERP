// Rà soát đợt 14 (01/01/2027), phần tiếp: mục menu đang chọn và nút lọc đang chọn ở kiểu mặc định sáng đạt 4,5:1; kiểu mặc định tối giữ màu cũ.
import test from 'node:test'
import assert from 'node:assert/strict'
import { goScreen, open } from './lib.mjs'

const measure = (page, selector) => page.locator(selector).first().evaluate(e => {
  const rgb = v => v.match(/[\d.]+/g).slice(0, 3).map(Number)
  const lum = c => c.reduce((a, n, i) => a + [0.2126, 0.7152, 0.0722][i] * (n / 255 <= 0.04045 ? n / 255 / 12.92 : ((n / 255 + 0.055) / 1.055) ** 2.4), 0)
  const cs = getComputedStyle(e), a = lum(rgb(cs.color)), b = lum(rgb(cs.backgroundColor))
  return { ratio: (Math.max(a, b) + 0.05) / (Math.min(a, b) + 0.05), color: cs.color, background: cs.backgroundColor }
})

test('R14 P2: mục menu đang chọn và nút lọc đang chọn ở kiểu mặc định sáng đạt 4,5:1, ở 1280, 1440 và zoom 125%', { timeout: 120_000 }, async () => {
  const page = await open('ketoan')
  await page.emulateMedia({ colorScheme: 'light' })
  await goScreen(page, 'procurement', undefined, { section: 'requests' })
  await page.locator('.sf-chip.on').first().waitFor()
  for (const [width, zoom] of [[1280, 1], [1440, 1], [1280, 1.25], [1440, 1.25]]) {
    await page.setViewportSize({ width: Math.round(width / zoom), height: Math.round(900 / zoom) })
    for (const [name, selector] of [['menu đang chọn', '.sidebar button.active'], ['nút lọc đang chọn', '.sf-chip.on']]) {
      const m = await measure(page, selector)
      assert.ok(m.ratio >= 4.5, `${name} ở ${width}px, zoom ${zoom * 100}%: ${m.color} trên ${m.background} = ${m.ratio.toFixed(2)}`)
    }
  }
  assert.deepEqual((await measure(page, '.sidebar button.active')).background, 'rgb(21, 128, 61)')
})

test('R14 P2: kiểu mặc định tối giữ màu mục menu đang chọn cũ', { timeout: 60_000 }, async () => {
  const page = await open('ketoan')
  await page.emulateMedia({ colorScheme: 'dark' })
  await page.waitForFunction(() => document.documentElement.dataset.theme === 'dark')
  const m = await measure(page, '.sidebar button.active')
  assert.deepEqual([m.color, m.background], ['rgb(11, 20, 32)', 'rgb(63, 179, 106)'])
})
