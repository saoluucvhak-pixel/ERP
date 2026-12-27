// Đợt 27/12/2026 (2): ô tìm tài khoản, đối tượng; thanh bên và hàng tab gọn; tab MT / BDMT theo vật tư; đổi mật khẩu ở thanh bên.
import test from 'node:test'
import assert from 'node:assert/strict'
import { WEB, addUser, answerConfirms, browser, call, ctx, goScreen, isoToday, open, opened, openTab, pick, picked, visible } from './lib.mjs'

const shot = async (page, name) => { if (process.env.E2E_OUT) await page.screenshot({ path: `${process.env.E2E_OUT}/${name}.png` }) }
const cell = (page, name, i = 0) => page.getByRole('combobox', { name, exact: true }).nth(i)
const list = page => page.locator('.item-list')
const more = page => page.locator('.tab-menu > button')
const entry = (page, name) => page.getByRole('menuitemradio', { name })
async function newVoucher(page) {
  await goScreen(page, 'vouchers'); await page.getByRole('button', { name: 'Thêm chứng từ', exact: true }).click()
  await visible(page, 'h2:text-is("Chứng từ mới")')
}

test('Tài khoản, đối tượng: gõ tên không dấu, mũi tên, Enter nhận rồi sang ô kế; Esc chỉ đóng danh sách; gõ dở thì ô về trống', { timeout: 120_000 }, async () => {
  const page = await open('ktt'), accounts = await call('GET', '/accounts', null, ctx.preparerToken, ctx.company)
  await newVoucher(page)
  const account = cell(page, 'Tài khoản'), cash = accounts.find(a => a.code === 'CASH')
  await account.click(); await list(page).locator('[role=option]').nth(3).waitFor()
  await account.fill('cash'); await page.keyboard.press('Enter')
  assert.equal(await picked(account), cash.id); assert.equal(await account.inputValue(), `CASH – ${cash.name}`)
  assert.equal(await page.evaluate(() => document.activeElement.getAttribute('aria-label')), 'Đối tượng', 'Enter nhận dòng rồi sang ô kế tiếp')
  // Mũi tên xuống dòng thứ hai, Tab nhận đúng dòng đang sáng.
  await account.fill('bank'); await page.keyboard.press('ArrowDown')
  const second = await list(page).locator('[role=option]').nth(1).getAttribute('data-value')
  await page.keyboard.press('Tab'); assert.equal(await picked(account), second)
  // Esc bỏ phần đang gõ, giữ lựa chọn và giữ nguyên form.
  await account.fill('cas'); await page.keyboard.press('Escape')
  assert.equal(await list(page).count(), 0); assert.equal(await picked(account), second); await visible(page, 'h2:text-is("Chứng từ mới")')
  // Chữ khớp nhiều mục rồi rời ô: không giữ lại tài khoản cũ.
  await account.fill('a'); await page.getByLabel('Diễn giải dòng').first().click()
  assert.equal(await picked(account), ''); assert.equal(await account.inputValue(), '')
  // Đối tượng tìm theo tên bỏ dấu.
  const partner = cell(page, 'Đối tượng'), kh = (await call('GET', '/partners', null, ctx.preparerToken, ctx.company)).find(p => p.code === 'KH01')
  await partner.fill(kh.name.normalize('NFD').replace(/\p{M}/gu, '').replace(/đ/g, 'd').replace(/Đ/g, 'D').toLowerCase())
  await list(page).locator(`[data-value="${kh.id}"]`).waitFor(); await shot(page, 'tim-doi-tuong')
  await list(page).locator(`[data-value="${kh.id}"]`).click(); assert.equal(await picked(partner), kh.id)
  // Tài khoản tổng hợp không ghi sổ được thì không có trong danh sách.
  await account.click(); const ids = await list(page).locator('[role=option]').evaluateAll(els => els.map(e => e.dataset.value).filter(Boolean))
  assert.ok(ids.length > 0 && ids.every(id => accounts.find(a => a.id === id).isPostable))
})

test('Danh mục dài: mở ô rồi Tab vẫn giữ mục đang chọn; Enter trong hộp thoại chỉ nhận dòng, không lưu hộp', { timeout: 120_000 }, async () => {
  const page = await open('ktt'), kh = ctx.P('KH01')
  const real = await call('GET', '/partners', null, ctx.preparerToken, ctx.company), sample = real.find(p => p.id === kh)
  const long = [...Array.from({ length: 70 }, (_, i) => ({ ...sample, id: `gia-${i}`, code: `AA${100 + i}`, name: `Khách giả ${i}` })), ...real]
  await page.route('**/api/partners', r => r.request().method() === 'GET' ? r.fulfill({ json: long }) : r.continue())
  await page.click('.sidebar button:has-text("Bán hàng")'); await openTab(page, 'CK thương mại cho khách')
  await page.getByRole('button', { name: 'Lập thỏa thuận' }).first().click()
  const box = page.locator('.modal'), partner = box.getByRole('combobox', { name: 'Đối tượng' })
  let saved = 0; page.on('request', r => { if (r.method() === 'POST' && r.url().endsWith('/discounts/agreements')) saved++ })
  await partner.fill('KH01'); await list(page).locator(`[data-value="${kh}"]`).waitFor(); await page.keyboard.press('Enter')
  assert.equal(await picked(partner), kh); assert.ok(await box.isVisible())
  await partner.click(); await list(page).locator(`[data-value="${kh}"].at`).waitFor(); await page.keyboard.press('Tab')
  assert.equal(await picked(partner), kh, 'mở ô rồi Tab không được xóa mục đang chọn')
  await partner.click(); await page.keyboard.press('Escape'); assert.ok(await box.isVisible(), 'Esc chỉ đóng danh sách, hộp còn nguyên')
  assert.equal(saved, 0)
})

test('Mục đang giữ không có trong danh sách: mở ô rồi Tab không xóa lựa chọn', { timeout: 60_000 }, async () => {
  const page = await open('ktt'), cash = ctx.A('CASH'), box = page.locator('label', { hasText: /^Tài khoản/ }).getByRole('combobox')
  const rest = (await call('GET', '/accounts', null, ctx.preparerToken, ctx.company)).filter(a => a.id !== cash)
  await page.route('**/api/accounts', r => r.request().method() === 'GET' ? r.fulfill({ json: rest }) : r.continue())
  await goScreen(page, 'mainledger', undefined, { ledger: { accountId: cash, from: isoToday(), to: isoToday() } })
  await box.click(); await list(page).locator('[role=option]').nth(1).waitFor(); assert.equal(await list(page).locator('.at').count(), 0)
  await page.keyboard.press('Tab'); assert.equal(await list(page).count(), 0); assert.equal(await picked(box), cash)
  // Vẫn chọn được mục khác bằng mũi tên.
  await box.click(); await page.keyboard.press('ArrowDown'); await page.keyboard.press('ArrowDown')
  const second = await list(page).locator('.at').getAttribute('data-value'); await page.keyboard.press('Enter')
  assert.ok(second); assert.equal(await picked(box), second)
})

test('Thanh bên 14 mục; Phân tích ở Tổng hợp, Số dư ban đầu ở Hệ thống; Nghiệp vụ khác có tổng việc chờ và mở đúng tab', { timeout: 120_000 }, async () => {
  const page = await open('ktt')
  const side = await page.locator('.sidebar > button').allTextContents(), has = t => side.some(s => s.includes(t))
  assert.ok(!has('Phân tích tài chính') && !has('Số dư ban đầu') && has('Đổi mật khẩu của tôi'))
  await page.route('**/api/cycles/home/work-queue', r => r.fulfill({ json: [{ screen: 'einvoice', count: 2, hint: '' }, { screen: 'salesapproval', count: 3, hint: '' }] }))
  await page.locator('.sidebar').getByRole('button', { name: /Tổng hợp/ }).click(); await openTab(page, 'Phân tích tài chính'); await visible(page, 'h2:has-text("Phân tích")')
  await page.locator('.sidebar').getByRole('button', { name: /Hệ thống/ }).click(); await openTab(page, 'Số dư ban đầu'); await visible(page, '.card-tile')

  await page.locator('.sidebar').getByRole('button', { name: /Bán hàng/ }).click()
  assert.equal(await page.locator('.module-tabs [role=tab]').count(), 7)
  // Phông rộng hẹp khác nhau tùy máy: thử cả phông của máy và một phông rộng.
  for (const font of ['', 'DejaVu Sans']) {
    const forced = font && await page.addStyleTag({ content: `:root, body { font-family: "${font}" !important }` })
    assert.ok((await page.locator('.module-tabs').boundingBox()).height < 60, `hàng tab nằm trên một dòng ở màn 1280 (phông ${font || 'của máy'})`)
    if (forced) await forced.evaluate(e => e.remove())
  }
  await more(page).locator('.nav-count').filter({ hasText: /^5$/ }).waitFor()
  await more(page).click(); assert.deepEqual(await page.locator('.tab-menu-pop [role=menuitemradio]').allTextContents(), ['Hóa đơn điện tử2', 'Phê duyệt bán hàng3', 'CK thương mại cho khách', 'CK thanh toán cho khách'])
  await shot(page, 'nghiep-vu-khac')
  // Bàn phím: mũi tên, Enter; Esc đóng và trả con trỏ về nút.
  await page.keyboard.press('Escape'); assert.equal(await page.locator('.tab-menu-pop').count(), 0); assert.ok(await more(page).evaluate(b => b === document.activeElement))
  await page.keyboard.press('ArrowDown'); await page.keyboard.press('ArrowDown'); await page.keyboard.press('Enter')
  await visible(page, 'h2:has-text("Phê duyệt bán hàng")'); assert.match(await more(page).textContent(), /Phê duyệt bán hàng/)
  // Ctrl+K và nút chuyển màn mở đúng tab nằm trong nhóm, đúng chiều.
  await page.keyboard.press('Control+k'); await page.getByRole('combobox', { name: 'Tìm chức năng' }).fill('chiet khau thanh toan duoc huong')
  await page.locator('.search-list [role=option]').first().filter({ hasText: 'được hưởng' }).waitFor(); await page.keyboard.press('Enter')
  await page.locator('.tab-menu > button.active', { hasText: 'CK thanh toán được hưởng' }).waitFor()
  await goScreen(page, 'einvoice', 'Purchase'); await page.locator('.tab-menu > button.active', { hasText: 'HĐĐT nhà cung cấp' }).waitFor()
  await page.click('.sidebar button:has-text("Quản lý chu trình")')
  for (const [tile, title] of [['Phân tích tài chính', 'Phân tích'], ['Số dư ban đầu', 'Số dư ban đầu']]) {
    await page.locator('.app-tile', { has: page.locator('.app-name', { hasText: tile }) }).click(); await visible(page, `h2:has-text("${title}")`)
    await page.click('.sidebar button:has-text("Quản lý chu trình")')
  }
})

test('Đang nhập dở: chọn mục trong Nghiệp vụ khác thì hỏi, bấm ở lại thì giữ nguyên nội dung', { timeout: 120_000 }, async () => {
  const page = await open('ktt'); await goScreen(page, 'trade', 'Sales')
  await pick(cell(page, 'Đối tượng'), ctx.P('KH01')); const no = page.locator('label:has-text("Số HĐ") input').first(); await no.fill('DANG-NHAP')
  const confirms = await answerConfirms(page, false)
  await more(page).click(); await entry(page, 'Phê duyệt bán hàng').click()
  await page.waitForFunction(() => window.__confirms.asked.length === 1 && !document.querySelector('.modal'))
  assert.equal(await no.inputValue(), 'DANG-NHAP'); assert.equal((await confirms.asked()).length, 1)
  await answerConfirms(page, true); await more(page).click(); await entry(page, 'Phê duyệt bán hàng').click()
  await visible(page, 'h2:has-text("Phê duyệt bán hàng")')
})

test('Điện thoại và kiểu kính: bảng Nghiệp vụ khác nằm trong màn hình, không bị hàng tab cắt', { timeout: 120_000 }, async () => {
  const page = await open('ktt'); await goScreen(page, 'trade', 'Sales')
  for (const [width, height, skin] of [[390, 780, null], [1280, 800, 'suong']]) {
    await page.setViewportSize({ width, height }); await page.evaluate(s => { if (s) document.documentElement.dataset.skin = s }, skin)
    await more(page).scrollIntoViewIfNeeded(); await more(page).click()
    const b = await page.locator('.tab-menu-pop').boundingBox(), top = await more(page).boundingBox()
    assert.ok(b.x >= 0 && b.x + b.width <= width && b.y >= top.y && b.y + b.height <= height, JSON.stringify(b))
    assert.ok(await entry(page, 'CK thanh toán cho khách').evaluate(e => { const r = e.getBoundingClientRect(); return e.contains(document.elementFromPoint(r.x + r.width / 2, r.y + r.height / 2)) }), 'mục cuối phải bấm được')
    await shot(page, `nghiep-vu-khac-${width}`); await page.keyboard.press('Escape')
  }
})

test('Kho: không có vật tư đo độ khô thì không có tab MT / BDMT; Ctrl+K vẫn mở được', { timeout: 120_000 }, async () => {
  const page = await open('ktt'), tab = page.locator('.toolbar button:text-is("MT / BDMT")')
  await goScreen(page, 'stock'); await tab.waitFor()
  const items = (await call('GET', '/items', null, ctx.preparerToken, ctx.company)).map(i => ({ ...i, tracksDryness: false }))
  await page.route('**/api/items', r => r.request().method() === 'GET' ? r.fulfill({ json: items }) : r.continue())
  await page.route('**/api/measurements/pending', r => r.fulfill({ json: [] }))
  await goScreen(page, 'home'); const loaded = page.waitForResponse(r => r.url().endsWith('/api/items')); await goScreen(page, 'stock'); await loaded
  await page.locator('.toolbar button:text-is("Giữ hàng")').waitFor(); assert.equal(await tab.count(), 0)
  await page.keyboard.press('Control+k'); await page.getByRole('combobox', { name: 'Tìm chức năng' }).fill('bdmt')
  await page.locator('.search-list [role=option]').first().filter({ hasText: 'BDMT' }).waitFor(); await page.keyboard.press('Enter')
  await tab.waitFor(); await visible(page, 'text=Tồn MT / BDMT')
})

test('Đổi mật khẩu của tôi: người chỉ có quyền kho đổi được ngay ở thanh bên', { timeout: 120_000 }, async () => {
  const admin = await ctx.login('admin'), tag = Date.now().toString(36).toUpperCase(), old = `Mk-${tag}-cu-1`, next = `Mk-${tag}-moi-2`, userName = `mk${tag.toLowerCase()}`
  await call('POST', '/admin/roles', { code: `MK${tag}`, name: `Vai trò ${tag}`, permissions: ['stock.document'] }, admin)
  await call('POST', '/admin/grants', { userId: await addUser(admin, userName, 'Người đổi mật khẩu', old), companyId: ctx.company, roleCode: `MK${tag}` }, admin)
  const page = await browser.newPage(), log = []; opened.push({ page, log }); await answerConfirms(page)
  await page.goto(WEB + '/'); await page.getByLabel('Tên đăng nhập').fill(userName); await page.getByLabel('Mật khẩu').fill(old)
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click(); await page.getByRole('button', { name: /DEV01/ }).click()
  await page.locator('.sidebar').getByRole('button', { name: 'Đổi mật khẩu của tôi' }).click()
  const box = page.getByRole('dialog', { name: 'Đổi mật khẩu của tôi' }), save = box.getByRole('button', { name: 'Đổi mật khẩu', exact: true })
  await box.getByLabel('Mật khẩu hiện tại').fill(old); await box.getByLabel('Mật khẩu mới', { exact: true }).first().fill(next); await box.getByLabel('Nhập lại mật khẩu mới').fill('khac')
  await save.click(); await box.getByText('Hai lần nhập mật khẩu mới không khớp.').waitFor()
  await box.getByLabel('Nhập lại mật khẩu mới').fill(next); await save.click(); await box.getByText('Đã đổi mật khẩu').waitFor(); await shot(page, 'doi-mat-khau')
  assert.ok((await call('POST', '/auth/login', { userName, password: next })).token)
  await assert.rejects(call('POST', '/auth/login', { userName, password: old }))
})
