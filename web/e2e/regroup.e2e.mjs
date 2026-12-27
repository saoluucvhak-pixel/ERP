// Cây phân hệ mới, nút nhóm trên hàng tab, danh mục dọc ở Thiết lập, đổi mật khẩu ở chân thanh bên, tab đo độ khô.
import assert from 'node:assert/strict'
import { mkdirSync } from 'node:fs'
import path from 'node:path'
import { test } from 'node:test'
import { addUser, call, ctx, goScreen, open, openTab, visible, API, WEB, browser, opened } from './lib.mjs'

const shot = async (page, name) => { if (process.env.E2E_OUT) { mkdirSync(process.env.E2E_OUT, { recursive: true }); await page.screenshot({ path: path.join(process.env.E2E_OUT, `${name}.png`) }) } }
const side = (page, name) => page.locator('.sidebar > button').filter({ hasText: name })
const active = page => page.locator('.sidebar > button.active').textContent()

test('Laptop: mười ba phân hệ, hàng tab mọi phân hệ nằm trên một dòng', { timeout: 120_000 }, async () => {
  const page = await open('ktt')
  await page.setViewportSize({ width: 1366, height: 768 })
  // Ngày bận: mọi màn có số việc chờ đều mang số hai chữ số.
  const busy = [...['orders', 'services', 'trade'].flatMap(s => ['Sales', 'Purchase'].map(kind => ({ screen: s, kind }))), ...['revenue', 'procurement', 'stock', 'payroll', 'cash', 'bank', 'assets', 'tools', 'prepaid', 'assetcycle', 'production', 'loans', 'vouchers'].map(screen => ({ screen }))]
  await page.route(u => u.pathname.endsWith('/cycles/home/work-queue'), r => r.fulfill({ json: busy.map(b => ({ kind: null, ...b, count: 12, hint: 'thử' })) }))
  await page.evaluate(() => window.dispatchEvent(new Event('hak-written')))   // chuyển phân hệ không tải lại số việc chờ; ghi xong thì có
  const labels = ['Tổng quan', 'Quỹ & Ngân hàng', 'Mua hàng', 'Bán hàng', 'Kho', 'Sản xuất', 'Tài sản, CCDC', 'Tiền lương', 'Thuế', 'Tổng hợp & Tài chính', 'Bảng dữ liệu', 'Danh mục', 'Thiết lập & Quản trị']
  const shown = await page.locator('.sidebar > button:has(.nav-icon)').evaluateAll(els => els.map(e => e.childNodes[1].textContent))
  assert.deepEqual(shown, labels)
  const tall = []
  for (const [i, label] of labels.entries()) {
    await side(page, label).click()
    await page.locator('.sidebar > button.active', { hasText: label }).waitFor()
    if (![0, 8, 10, 11, 12].includes(i)) await page.locator('.module-tabs .nav-count').first().waitFor()
    const h = await page.locator('.module-tabs').evaluate(e => e.offsetHeight); if (h > 55) tall.push(`${label}: ${h}px`)
    if ([0, 1, 2, 9, 12].includes(i)) await shot(page, `phan-he-${i}`)
  }
  assert.deepEqual(tall, [])
})

test('Nút Nghiệp vụ khác: mở đúng màn con theo chiều, Esc đóng, có lối sang chi phí mua', { timeout: 120_000 }, async () => {
  const page = await open('ktt')
  await page.setViewportSize({ width: 1366, height: 768 })
  await side(page, 'Bán hàng').click()
  const group = page.locator('.module-tabs [aria-haspopup=menu]')
  await group.click(); await page.getByRole('menuitem', { name: 'Phê duyệt bán hàng' }).waitFor()
  await shot(page, 'nghiep-vu-khac')
  await page.keyboard.press('Escape'); await page.getByRole('menuitem', { name: 'Phê duyệt bán hàng' }).waitFor({ state: 'hidden' })
  await openTab(page, 'Phê duyệt bán hàng')
  await page.locator('.module-tabs [aria-haspopup=menu][aria-selected=true]', { hasText: 'Phê duyệt bán hàng' }).waitFor()
  await goScreen(page, 'paydiscount', 'Purchase')   // như bấm từ sơ đồ, Việc cần làm
  await page.locator('.module-tabs [aria-haspopup=menu][aria-selected=true]', { hasText: 'CK thanh toán được hưởng' }).waitFor()
  assert.match(await active(page), /Mua hàng/)
  await openTab(page, 'Phân bổ chi phí mua (ở Kho)')
  await page.locator('main .toolbar button.primary', { hasText: 'Chi phí mua' }).waitFor()
  assert.match(await active(page), /Kho/)
})

test('Màn chuyển chỗ vẫn mở đúng phân hệ: việc cần làm, vay, ngoại tệ, phân tích, số dư ban đầu', { timeout: 120_000 }, async () => {
  const page = await open('ktt')
  for (const [screen, module] of [['cycles', 'Tổng quan'], ['loans', 'Tổng hợp & Tài chính'], ['fx', 'Tổng hợp & Tài chính'], ['equity', 'Tổng hợp & Tài chính'], ['analysis', 'Tổng hợp & Tài chính'], ['reconciliation', 'Tổng hợp & Tài chính'], ['opening', 'Thiết lập & Quản trị'], ['bank', 'Quỹ & Ngân hàng']]) {
    await goScreen(page, screen)
    await page.locator('.sidebar > button.active', { hasText: module }).waitFor()
    await page.locator('.module-tabs [aria-selected=true]').waitFor()
  }
  await side(page, 'Quỹ & Ngân hàng').click()
  await page.locator('.flow-node', { hasText: 'Thu, chi ngoại tệ' }).click()
  await page.locator('.module-tabs [aria-selected=true]', { hasText: 'Ngoại tệ' }).waitFor()
  await side(page, 'Tổng hợp & Tài chính').click()
  assert.deepEqual(await page.locator('.flow-lane h3').allTextContents(), ['Chứng từ & Sổ sách', 'Vay, Vốn & Ngoại tệ', 'Khóa kỳ, BCTC & Phân tích'])
})

test('Kỳ kê khai GTGT ở Thiết lập và ở màn Thuế GTGT là một', { timeout: 120_000 }, async () => {
  const chief = await ctx.login('ktt'), before = await call('GET', '/settings/vat-frequency', null, chief, ctx.company)
  const page = await open('ktt')
  await goScreen(page, 'setup', undefined, { setupTab: 'vat' })
  const pick = page.getByLabel('Kỳ kê khai thuế GTGT của công ty'); await pick.waitFor()
  assert.equal(await pick.inputValue(), before.quarterly == null ? '' : before.quarterly ? 'quarter' : 'month')
  await shot(page, 'thiet-lap-ky-gtgt')
  if (await pick.isDisabled()) await visible(page, 'text=cần quyền thiết lập')
  else { await pick.selectOption('quarter'); await visible(page, 'text=Đã lưu kỳ kê khai') }
  const now = await call('GET', '/settings/vat-frequency', null, chief, ctx.company)
  await goScreen(page, 'vat', undefined, { tab: 'offset' })
  await page.waitForFunction(v => [...document.querySelectorAll('main label')].find(l => l.textContent.startsWith('Kỳ kê khai'))?.querySelector('select')?.value === v, now.quarterly ? 'quarter' : 'month')
})

test('Người dùng thường tự đổi mật khẩu ở chân thanh bên, không thấy Quản trị', { timeout: 120_000 }, async () => {
  const admin = await ctx.login('admin'), userName = `mk${Date.now()}`
  const id = await addUser(admin, userName, 'Người thử mật khẩu', 'MatKhau#Cu2026')
  await call('POST', '/admin/grants', { userId: id, companyId: ctx.company, roleCode: 'GL_ACCOUNTANT' }, admin)
  const page = await browser.newPage(); opened.push({ page, log: [] })
  await page.goto(WEB + '/')
  await page.getByLabel('Tên đăng nhập').fill(userName); await page.getByLabel('Mật khẩu').fill('MatKhau#Cu2026')
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click(); await page.getByRole('button', { name: /DEV01/ }).click()
  await side(page, 'Đổi mật khẩu của tôi').click()
  const box = page.getByRole('dialog', { name: 'Đổi mật khẩu của tôi' }), save = box.getByRole('button', { name: 'Đổi mật khẩu', exact: true })
  await box.getByLabel('Mật khẩu hiện tại').fill('MatKhau#Cu2026')
  await box.getByLabel('Mật khẩu mới', { exact: true }).fill('MatKhau#Moi2026'); await box.getByLabel('Nhập lại mật khẩu mới').fill('khac')
  assert.ok(await save.isDisabled(), 'nhập lại chưa giống thì chưa đổi được')
  await box.getByLabel('Nhập lại mật khẩu mới').fill('MatKhau#Moi2026'); await save.click()
  await box.getByText('Đã đổi mật khẩu').waitFor(); await shot(page, 'doi-mat-khau')
  await box.getByRole('button', { name: 'Đóng', exact: true }).last().click()
  assert.ok((await call('POST', '/auth/login', { userName, password: 'MatKhau#Moi2026' })).token)
  await assert.rejects(call('POST', '/auth/login', { userName, password: 'MatKhau#Cu2026' }))
  await side(page, 'Thiết lập & Quản trị').click()
  assert.equal(await page.getByRole('tab', { name: 'Quản trị', exact: true }).count(), 0)
})

test('Tab MT / BDMT ẩn khi công ty chưa có vật tư đo độ khô, hiện lại khi có', { timeout: 120_000 }, async () => {
  const page = await open('ktt'), tab = page.locator('main .toolbar button', { hasText: 'MT / BDMT' })
  let tracked = false
  await page.route(u => u.href.startsWith(API) || u.pathname.startsWith('/api/'), async route => {
    const path = new URL(route.request().url()).pathname
    if (path.endsWith('/measurements/pending')) return route.fulfill({ json: [] })
    if (!path.endsWith('/items')) return route.continue()
    const res = await route.fetch(); return route.fulfill({ response: res, json: (await res.json()).map((x, i) => ({ ...x, tracksDryness: tracked && i === 0 })) })
  })
  await goScreen(page, 'stock'); await page.waitForLoadState('networkidle')
  await page.locator('main .toolbar button', { hasText: 'Giữ hàng' }).waitFor(); assert.equal(await tab.count(), 0)
  tracked = true
  await goScreen(page, 'home'); await goScreen(page, 'stock'); await tab.waitFor()
})
