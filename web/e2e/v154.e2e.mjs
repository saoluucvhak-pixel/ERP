// Đợt 27/12/2026 (2): ô gõ để tìm tài khoản, đối tượng; rời form đang nhập dở qua nút nhóm; tab MT / BDMT theo vật tư.
import test from 'node:test'
import assert from 'node:assert/strict'
import { answerConfirms, call, ctx, goScreen, isoToday, labelled, newPartner, open, openTab, pick, picked, postedJournal, visible } from './lib.mjs'

const shot = async (page, name) => { if (process.env.E2E_OUT) await page.screenshot({ path: `${process.env.E2E_OUT}/${name}.png` }) }
const cell = (page, name, i = 0) => page.getByRole('combobox', { name, exact: true }).nth(i)
const list = page => page.locator('.item-list')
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

test('Đang nhập dở: chọn mục trong Nghiệp vụ khác thì hỏi, bấm ở lại thì giữ nguyên nội dung', { timeout: 120_000 }, async () => {
  const page = await open('ktt'); await goScreen(page, 'trade', 'Sales')
  await pick(cell(page, 'Đối tượng'), ctx.P('KH01')); const no = page.locator('label:has-text("Số HĐ") input').first(); await no.fill('DANG-NHAP')
  const confirms = await answerConfirms(page, false)
  await openTab(page, 'Phê duyệt bán hàng')
  await page.waitForFunction(() => window.__confirms.asked.length === 1 && !document.querySelector('.modal'))
  assert.equal(await no.inputValue(), 'DANG-NHAP'); assert.equal((await confirms.asked()).length, 1)
  await answerConfirms(page, true); await openTab(page, 'Phê duyệt bán hàng')
  await visible(page, 'h2:has-text("Phê duyệt bán hàng")')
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

test('Thông tin ghi sổ của tài sản: lần tải đã bỏ về muộn không xóa phần vừa gõ', { timeout: 100_000 }, async () => {
  const line = (account, side, partnerId) => ({ accountId: ctx.A(account), side, amount: '60000000', partnerId }), code = `TR${Date.now().toString(36).slice(-5)}`.toUpperCase()
  const v = await postedJournal(`Mua ${code}`, [line('FA', 'D'), line('AP', 'C', (await newPartner('Supplier')).id)])
  const source = (await call('GET', `/assets/cost-candidates?accountId=${ctx.A('FA')}`, null, ctx.preparerToken, ctx.company)).find(x => x.voucherNumber === v.number)
  await call('POST', '/assets', { code, name: 'Máy thử', class: 'FixedAsset', assetAccountId: ctx.A('FA'), accumulatedAccountId: ctx.A('FA_ACC'), expenseAccountId: ctx.A('DEP_EXP'), proration: 'FullMonth', residualValue: '0', usefulLifeMonths: 60, inServiceDate: isoToday(), costSources: [{ journalLineId: source.journalLineId, amount: '60000000' }] }, ctx.preparerToken, ctx.company)
  // Chế độ dev chạy hiệu ứng tải hai lần: lần đầu trả về ngay, lần sau về muộn 1 giây.
  const page = await open('ktt'); let calls = 0
  await page.route(/\/card\?/, async r => { if (++calls === 2) await new Promise(ok => setTimeout(ok, 1000)); await r.continue() })
  let answered = 0; page.on('response', r => { if (/\/card\?/.test(r.url())) answered++ })
  await goScreen(page, 'assets'); await page.locator('tr', { hasText: code }).first().getByRole('button', { name: 'Thông tin ghi sổ' }).click()
  const specs = labelled(page, 'Ký mã hiệu, quy cách').locator('input'); await specs.fill('MX-5')
  while (answered < 2) await page.waitForResponse(/\/card\?/)
  await labelled(page, 'Nước sản xuất').locator('input').fill('Nhật Bản')
  assert.equal(await specs.inputValue(), 'MX-5')
})
