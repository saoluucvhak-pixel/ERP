// Đợt 27/12/2026: số việc chờ chỉ tải khi cần; nhắc tải lại khi máy chủ vừa đổi bản.
import test from 'node:test'
import assert from 'node:assert/strict'
import { goScreen, open, visible } from './lib.mjs'

test('Số việc chờ: chuyển tab, phân hệ không gọi lại máy chủ; ghi xong và mở lại Tổng quan thì có', { timeout: 120_000 }, async () => {
  const page = await open('ktt')
  let asked = 0
  page.on('request', r => { if (new URL(r.url()).pathname.endsWith('/cycles/home/work-queue')) asked++ })
  await page.click('.sidebar button:has-text("Bán hàng")'); await page.waitForTimeout(600)
  asked = 0
  for (const m of ['Mua hàng', 'Kho', 'Bán hàng']) { await page.locator('.sidebar button', { hasText: m }).first().click(); await page.waitForTimeout(300) }
  assert.equal(asked, 0, 'chuyển phân hệ không tải lại số việc chờ')
  // Ba lần ghi liền nhau chỉ tải lại một lần.
  await page.evaluate(() => { for (let i = 0; i < 3; i++) window.dispatchEvent(new Event('hak-written')) })
  await page.waitForTimeout(900); assert.equal(asked, 1)
  await page.locator('.sidebar button', { hasText: 'Tổng quan' }).first().click(); await page.waitForTimeout(600)
  assert.equal(asked, 2, 'mở lại Tổng quan thì tải lại')
})

test('Máy chủ đổi bản: hiện thanh nhắc, bấm Tải lại thì hết', { timeout: 120_000 }, async () => {
  const page = await open('ktt')
  assert.equal(await page.locator('.update-banner').count(), 0)
  await page.route('**/api/**', async r => { const res = await r.fetch(); await r.fulfill({ response: res, headers: { ...res.headers(), 'x-app-build': 'banmoi.' } }) })
  await goScreen(page, 'vouchers')
  await visible(page, '.update-banner')
  assert.match(await page.locator('.update-banner').innerText(), /vừa được cập nhật[\s\S]*Tải lại/)
  if (process.env.E2E_OUT) await page.screenshot({ path: `${process.env.E2E_OUT}/nhac-tai-lai.png` })
  await Promise.all([page.waitForEvent('load'), page.locator('.update-banner button').click()])
  await page.locator('.sidebar').waitFor(); await page.waitForTimeout(500)
  assert.equal(await page.locator('.update-banner').count(), 0)
  // Yêu cầu còn dở lúc trình duyệt đóng không phải lỗi của ca này.
  await page.unrouteAll({ behavior: 'ignoreErrors' })
})
