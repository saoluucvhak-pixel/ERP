// Kiểu giao diện: chọn trong hộp "Giao diện", nhớ trên máy, dùng cả ở màn đăng nhập, không làm hỏng lớp nổi và bản in.
import assert from 'node:assert/strict'
import { test } from 'node:test'
import { goScreen, open, visible } from './lib.mjs'

const attributes = page => page.evaluate(() => ({ ...document.documentElement.dataset }))
const pick = async (page, name) => { await page.locator('.skin-option', { hasText: name }).click() }

test('Chọn Kính Lục và ảnh rừng thông: đổi ngay, còn nguyên sau khi tải lại và ở màn đăng nhập', async () => {
  const page = await open('ktt')
  await page.emulateMedia({ colorScheme: 'light' })
  assert.deepEqual(await attributes(page), { skin: 'macdinh', theme: 'light' })
  await page.click('.sidebar button:has-text("Giao diện")')
  await visible(page, '.skin-option')     // hộp Giao diện chỉ tải khi bấm
  assert.equal(await page.locator('.skin-option').count(), 11, 'kiểu phẳng không hiện phần chọn ảnh')
  await pick(page, 'Kính Lục')
  await pick(page, 'Rừng thông')
  assert.deepEqual(await attributes(page), { skin: 'luc', theme: 'light', photo: 'thong' })
  assert.ok(await page.evaluate(async () => { const url = getComputedStyle(document.body, '::before').backgroundImage.match(/url\("([^"]+)"\)/)[1]; return url.endsWith('thong-luc.webp') && (await (await fetch(url)).blob()).type === 'image/webp' }), 'ảnh nền phải tải được từ phần mềm')
  await page.click('.modal footer button:has-text("Xong")')
  await page.reload(); await visible(page, '.quick-add-btn')
  assert.equal((await attributes(page)).skin, 'luc')
  await page.click('.sidebar button:has-text("Đăng xuất")')
  await visible(page, 'button:has-text("Đăng nhập")')
  assert.equal((await attributes(page)).skin, 'luc')
  // Đổi được ngay ở màn đăng nhập, khi chưa vào công ty nào.
  await page.click('button.skin-corner'); await pick(page, 'Kính Đêm')
  assert.deepEqual(await attributes(page), { skin: 'dem', theme: 'dark', photo: 'thong' })
  assert.ok(await page.locator('.skin-modes button').first().isDisabled())
})

test('Chế độ theo máy đổi cùng máy; chọn hẳn sáng thì giữ sáng', async () => {
  const page = await open('ktt')
  await page.emulateMedia({ colorScheme: 'dark' })
  await page.waitForFunction(() => document.documentElement.dataset.theme === 'dark')
  await page.click('.sidebar button:has-text("Giao diện")')
  await page.click('.skin-modes button:has-text("Sáng")')
  assert.equal((await attributes(page)).theme, 'light')
  await page.emulateMedia({ colorScheme: 'light' }); await page.emulateMedia({ colorScheme: 'dark' })
  assert.equal((await attributes(page)).theme, 'light')
})

test('Kính: bảng Thêm nhanh nằm trên hàng tab; bảng số liệu nền đặc; bản in giữ nền trắng chữ đen', async () => {
  const page = await open('ktt')
  await page.click('.sidebar button:has-text("Giao diện")'); await pick(page, 'Kính Đêm'); await page.click('.modal footer button:has-text("Xong")')
  await goScreen(page, 'vouchers'); await visible(page, '.grid tbody tr')
  await page.click('.quick-add-btn')
  // Mọi mục trong bảng Thêm nhanh phải bấm tới được, không bị hàng tab hay nội dung che.
  const covered = await page.locator('.quick-add-pop button').evaluateAll(els => els.filter(e => { const r = e.getBoundingClientRect(); const top = document.elementFromPoint(r.left + r.width / 2, r.top + r.height / 2); return top !== e }).map(e => e.textContent))
  assert.deepEqual(covered, [])
  await page.keyboard.press('Escape')
  const alpha = await page.locator('.grid').first().evaluate(e => getComputedStyle(e).backgroundColor)
  assert.match(alpha, /^rgb\(/, 'bảng số liệu không được trong mờ')
  await page.emulateMedia({ media: 'print' })
  const print = await page.evaluate(() => ({ photo: getComputedStyle(document.body, '::before').content, body: getComputedStyle(document.body).backgroundColor, content: getComputedStyle(document.querySelector('.content')).backgroundColor, cell: getComputedStyle(document.querySelector('.grid td')).color, muted: getComputedStyle(document.documentElement).getPropertyValue('--muted') }))
  assert.deepEqual(print, { photo: 'none', body: 'rgb(255, 255, 255)', content: 'rgba(0, 0, 0, 0)', cell: 'rgb(0, 0, 0)', muted: '#5f6b7a' })
})
