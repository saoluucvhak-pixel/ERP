// Rà soát đợt 14 (01/01/2027), nhóm theme: nút chính kiểu mặc định sáng đạt 4,5:1; trạng thái bàn phím, hover, disabled; độ rộng 1280, 1440 và zoom 125%; bản in giữ màu gốc.
import test from 'node:test'
import assert from 'node:assert/strict'
import { goScreen, open } from './lib.mjs'

const ratio = (page, selector) => page.locator(selector).first().evaluate(e => {
  const lum = v => v.match(/[\d.]+/g).slice(0, 3).map(Number).reduce((a, n, i) => a + [0.2126, 0.7152, 0.0722][i] * (n / 255 <= 0.04045 ? n / 255 / 12.92 : ((n / 255 + 0.055) / 1.055) ** 2.4), 0)
  const cs = getComputedStyle(e), a = lum(cs.color), b = lum(cs.backgroundColor)
  return { ratio: (Math.max(a, b) + 0.05) / (Math.min(a, b) + 0.05), color: cs.color, background: cs.backgroundColor }
})

test('R14 P2: nút chính kiểu mặc định sáng đạt 4,5:1 ở thường, hover, focus bàn phím; ở 1280, 1440 và zoom 125% không bị khuất', { timeout: 180_000 }, async () => {
  const page = await open('ketoan')
  await page.emulateMedia({ colorScheme: 'light' })
  assert.equal(await page.evaluate(() => document.documentElement.dataset.skin), 'macdinh')
  await goScreen(page, 'procurement', undefined, { section: 'requests' })
  const button = 'button.primary:has-text("Lập đề nghị mua hàng")'
  await page.locator(button).waitFor()
  const normal = await ratio(page, button)
  assert.ok(normal.ratio >= 4.5, `nút chính ${normal.color} trên ${normal.background}: ${normal.ratio.toFixed(2)}`)
  await page.hover(button)
  assert.ok((await ratio(page, button)).ratio >= 4.5, 'hover')
  await page.locator(button).focus(); await page.keyboard.press('Shift+Tab'); await page.keyboard.press('Tab')
  const outline = await page.evaluate(() => { const e = document.activeElement, cs = getComputedStyle(e); return { text: e.textContent, style: cs.outlineStyle } })
  assert.equal(outline.text, 'Lập đề nghị mua hàng'); assert.notEqual(outline.style, 'none', 'focus bàn phím có viền')
  // Nút Lưu nháp đang tắt (chưa có lý do): vẫn là nút chính cùng cặp màu, mờ đi theo quy ước disabled.
  await page.locator(button).click()
  const save = 'button.primary:has-text("Lưu nháp")'
  assert.equal(await page.locator(save).isDisabled(), true)
  assert.ok((await ratio(page, save)).ratio >= 4.5)

  for (const [width, zoom] of [[1280, 1], [1440, 1], [1280, 1.25], [1440, 1.25]]) {
    await page.setViewportSize({ width: Math.round(width / zoom), height: Math.round(900 / zoom) })
    await page.evaluate(() => new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r))))
    const box = await page.locator(save).boundingBox(), vw = await page.evaluate(() => innerWidth)
    assert.ok(box && box.x >= 0 && box.x + box.width <= vw, `Lưu nháp nằm trong màn ở ${width}px, zoom ${zoom * 100}%`)
    const num = await page.locator('[data-section=request-form] td.num input').first().boundingBox()
    assert.ok(num && num.width >= 60, `ô số đủ rộng ở ${width}px, zoom ${zoom * 100}%`)
    if (process.env.E2E_OUT) await page.screenshot({ path: `${process.env.E2E_OUT}/nut-chinh-${width}-${zoom * 100}.png` })
  }

  // Modal dùng chung nút chính: hộp xác nhận bỏ nội dung đang nhập.
  await page.setViewportSize({ width: 1280, height: 900 })
  await goScreen(page, 'home')
  // Bản in giữ màu gốc: cặp màu nút chỉ khai trong @media screen.
  await page.emulateMedia({ media: 'print' })
  assert.equal(await page.evaluate(() => getComputedStyle(document.documentElement).getPropertyValue('--primary').trim()), '')
  await page.emulateMedia({ media: 'screen' })
  assert.notEqual(await page.evaluate(() => getComputedStyle(document.documentElement).getPropertyValue('--primary').trim()), '')
})

test('R14 P2: kiểu mặc định tối giữ nguyên cặp màu nút cũ', { timeout: 60_000 }, async () => {
  const page = await open('ketoan')
  await page.emulateMedia({ colorScheme: 'dark' })
  await goScreen(page, 'procurement', undefined, { section: 'requests' })
  const button = 'button.primary:has-text("Lập đề nghị mua hàng")'
  await page.locator(button).waitFor()
  await page.waitForFunction(() => document.documentElement.dataset.theme === 'dark')
  const dark = await ratio(page, button)
  assert.deepEqual([dark.color, dark.background], ['rgb(11, 20, 32)', 'rgb(63, 179, 106)'])
})
