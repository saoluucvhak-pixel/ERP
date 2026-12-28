// Đợt 27/12/2026: ô tìm chức năng (Ctrl+K, "/"): đi thẳng tới màn, tab, mẫu báo cáo; giữ nội dung đang nhập dở.
import test from 'node:test'
import assert from 'node:assert/strict'
import { WEB, answerConfirms, browser, call, creds, ctx, labelled, open, opened, selected, visible } from './lib.mjs'

const field = page => page.getByRole('combobox', { name: 'Tìm chức năng' })
const options = page => page.locator('.search-list [role=option]')
const shot = async (page, name) => { if (process.env.E2E_OUT) await page.screenshot({ path: `${process.env.E2E_OUT}/${name}.png` }) }
/** Mở bằng Ctrl+K, gõ, chờ dòng đầu đúng nhãn rồi Enter. */
async function find(page, text, top) {
  await page.keyboard.press('Control+k'); await field(page).fill(text)
  await options(page).first().filter({ hasText: top }).waitFor()
  assert.equal(await options(page).first().getAttribute('aria-selected'), 'true')
  await page.keyboard.press('Enter'); await field(page).waitFor({ state: 'detached' })
}

test('Ctrl+K: "so cai", "phieu chi", "4212" mở đúng màn, đúng loại chứng từ, đúng khối', { timeout: 120_000 }, async () => {
  const page = await open('ktt')
  await find(page, 'so cai', 'Sổ Cái')
  await visible(page, 'h2:text-is("Sổ Cái")')
  await shot(page, 'tim-so-cai')

  await find(page, 'phieu chi', 'Phiếu chi')
  await page.waitForFunction(() => [...document.querySelectorAll('.main select')].some(s => s.selectedOptions[0]?.textContent.includes('Phiếu chi')))
  assert.ok((await selected(page)).some(t => t.includes('Phiếu chi')))

  await find(page, '4212', 'Chuyển lãi, lỗ đầu năm')
  const block = page.locator('[data-section="year-result"]'); await block.waitFor()
  await page.waitForFunction(() => { const r = document.querySelector('[data-section="year-result"]').getBoundingClientRect(); return r.top >= 0 && r.top < innerHeight - 40 })

  await find(page, 'don mua', 'Đơn mua hàng'); await visible(page, '.main :text("Đơn mua")')
  await find(page, 'don ban', 'Đơn bán hàng'); await visible(page, '.main :text("Đơn bán")')
})

const YEAR = new Date().getFullYear()
/** Công ty theo TT99 chưa nạp mẫu báo cáo; quản trị hệ thống cũng là kế toán trưởng ở đây nên thấy cả phần sao lưu. */
async function openTt99() {
  const root = await ctx.login('admin'), code = `TK${Date.now().toString(36).slice(-5)}`.toUpperCase()
  const version = (await call('POST', '/admin/regime-versions', { regimeCode: 'TT99', regimeName: 'Chế độ TT99', versionCode: code, effectiveFrom: '2017-01-01', effectiveTo: null, sources: [{ ruleGroup: 'BCTC', documentNo: 'TT99' }] }, root)).id
  const company = (await call('POST', '/admin/companies', { code, name: 'Công ty thử tìm kiếm', taxCode: '0100000001', functionalCurrency: 'VND', regimeVersionId: version }, root)).id
  const users = await call('GET', '/admin/users', null, root), userId = users.find(u => u.userName === 'admin').id
  for (const roleCode of ['ADMIN', 'CHIEF_ACCOUNTANT']) await call('POST', '/admin/grants', { userId, companyId: company, roleCode }, root)
  await call('POST', '/fiscal-years', { code: String(YEAR), startDate: `${YEAR}-01-01`, endDate: `${YEAR}-12-31` }, root, company)
  const page = await browser.newPage(), log = []
  page.on('console', m => log.push(`[${m.type()}] ${m.text()}`)); page.on('pageerror', e => log.push(`[pageerror] ${e.message}`)); opened.push({ page, log }); await answerConfirms(page)
  await page.goto(WEB + '/'); await page.fill('input[type=text], input:not([type])', 'admin'); await page.fill('input[type=password]', creds.users.admin); await page.click('button:has-text("Đăng nhập")')
  await page.locator('button', { hasText: code }).first().click(); await page.waitForSelector('.quick-add-btn')
  return { page, as: (method, path, body) => call(method, path, body, root, company) }
}

test('"b01": chưa có mẫu thì báo cách nạp; có mẫu thì mở và chạy đúng mẫu. Quản trị hệ thống tìm được sao lưu', { timeout: 120_000 }, async () => {
  const { page, as } = await openTt99()
  await find(page, 'b01', 'B01 – Bảng cân đối kế toán')
  await page.locator('.main .msg', { hasText: 'B01' }).first().waitFor()
  await shot(page, 'tim-b01-chua-co-mau')

  await as('POST', '/report-library/load', { date: `${YEAR}-12-31`, codes: ['B01-DN', 'B01A-DN', 'B02-DN'] })
  await find(page, 'b01', 'B01-DN –')
  await page.waitForFunction(() => [...document.querySelectorAll('.main select')].some(s => s.selectedOptions[0]?.textContent.includes('B01-DN')))
  await page.locator('.main table td', { hasText: /tổng cộng tài sản/i }).first().waitFor()
  await shot(page, 'tim-b01')
  // Hỏi mẫu chưa nạp: báo thiếu, không hiện lại B01 vừa xem.
  await find(page, 'b03', 'B03 – Báo cáo lưu chuyển tiền tệ')
  await page.locator('.main .msg', { hasText: 'chưa nạp mẫu B03' }).waitFor()
  assert.equal(await page.locator('.main table td', { hasText: /tổng cộng tài sản/i }).count(), 0)

  await find(page, 'sao luu', 'Sao lưu'); await page.locator('[data-section="backup"]').waitFor()
})

test('Mọi mục trong chỉ mục mở được: có đúng khối, không lỗi trang, không bị từ chối quyền', { timeout: 180_000 }, async () => {
  const page = await open('ktt'), broken = [], calls = new Set()
  let last = Date.now()
  page.on('request', r => { calls.add(r); last = Date.now() })
  for (const e of ['requestfinished', 'requestfailed']) page.on(e, r => { calls.delete(r); last = Date.now() })
  // Màn tải xong: không còn yêu cầu nào đang chạy trong một nhịp và chữ "Đang tải…" của phần nạp động đã hết.
  const settled = async () => { for (const end = Date.now() + 15000; Date.now() < end; await new Promise(r => setTimeout(r, 25))) if (!calls.size && Date.now() - last > 100 && (await page.locator('.main').innerText()).trim() !== 'Đang tải…') return true; return false }
  page.on('pageerror', e => broken.push(`pageerror ${e.message}`))
  const items = await page.evaluate(async () => {
    const [{ CATALOG, allowed }, { hasPermission }] = await Promise.all([import('/src/searchcatalog.ts'), import('/src/perms.ts')])
    return CATALOG.filter(i => !i.dialog && allowed(i, hasPermission, false))   // mục mở hộp không có màn đích: ca riêng ở v153
  })
  // Lời nhắc thiết lập của công ty thử: màn vẫn mở đúng, chỉ thiếu mẫu báo cáo hoặc ánh xạ vai trò. Các tệp chạy trước có thể đã nạp mẫu nháp.
  const reminders = { ptc: /^Chưa nhập mẫu B0[12]-DN/, 'dong-tien': /chưa có mẫu B02-DN/, 'vai-tro': /vai trò bắt buộc chưa ánh xạ/, 'ct-von': /Chưa có tài khoản 411 và chưa khai vai trò/ }
  assert.ok(items.length > 100, `chỉ ${items.length} mục`)
  for (const i of items) {
    await page.evaluate(async i => { const { navStore } = await import('/src/nav.ts'); await navStore.go(i.screen, i.kind, i.intent, { reopen: true }) }, i)
    last = Date.now(); if (!await settled()) broken.push(`${i.id}: tải mãi không xong`)
    if (i.intent?.section) await page.locator(`.main [data-section="${i.intent.section}"]`).first().waitFor({ timeout: 5000 }).catch(() => broken.push(`${i.id}: không thấy khối ${i.intent.section}`))
    const wrong = await page.locator('.main .msg.error').allInnerTexts().then(all => all.filter(t => !reminders[i.id]?.test(t) && !/^MẪU CHƯA XÁC MINH/.test(t)))
    if (wrong.length) broken.push(`${i.id}: ${wrong.join(' | ')}`)
    if ((await page.locator('.main').innerText()).trim().length < 10) broken.push(`${i.id}: màn trống`)
  }
  assert.deepEqual(broken, [])
})

test('Đang nhập dở: bấm Hủy thì ở lại và giữ nội dung, bấm đồng ý mới chuyển màn; hộp hỏi chỉ hiện một lần', { timeout: 120_000 }, async () => {
  const page = await open('ketoan')
  await find(page, 'pkt', 'Chứng từ kế toán')
  const text = labelled(page, 'Diễn giải').locator('input'); await text.fill('Đang nhập dở')
  const box = page.getByRole('dialog', { name: /^Rời màn hình/ })
  await answerConfirms(page, null)

  await page.keyboard.press('Control+k'); await field(page).fill('so cai')
  // Esc chỉ đóng hộp tìm kiếm: form phía sau còn nguyên, không hỏi bỏ nội dung, con trỏ về ô đang nhập.
  await page.keyboard.press('Escape'); await field(page).waitFor({ state: 'detached' })
  assert.equal(await page.getByRole('dialog').count(), 0); assert.equal(await text.inputValue(), 'Đang nhập dở')
  assert.ok(await text.evaluate(e => e === document.activeElement))

  await find(page, 'so cai', 'Sổ Cái'); await box.waitFor()
  await box.locator('footer button').first().click(); await box.waitFor({ state: 'detached' })
  assert.equal(await text.inputValue(), 'Đang nhập dở'); assert.equal(await field(page).count(), 0)

  // Lần bị hủy không vào danh sách gần đây.
  await page.keyboard.press('Control+k'); await options(page).first().waitFor()
  assert.equal(await options(page).first().getAttribute('data-id'), 'gj'); await page.keyboard.press('Escape')

  const asked = await answerConfirms(page, true)
  await find(page, 'so cai', 'Sổ Cái'); await visible(page, 'h2:text-is("Sổ Cái")')
  assert.equal((await asked.asked()).length, 1)
})

test('Phím "/", mũi tên, bấm chuột, mở gần đây; không cướp phím khi đang gõ hoặc khi có hộp thoại khác', { timeout: 120_000 }, async () => {
  const page = await open('ktt')
  await page.locator('body').press('/'); await field(page).waitFor(); assert.equal(await field(page).inputValue(), '')
  await visible(page, '.search-title:has-text("Nhập liệu, lập chứng từ")')
  await shot(page, 'tim-o-trong')
  await field(page).fill('nhat ky')
  await page.keyboard.press('ArrowDown'); await page.keyboard.press('ArrowDown'); await page.keyboard.press('ArrowUp')
  assert.equal(await options(page).nth(1).getAttribute('aria-selected'), 'true')
  assert.equal(await field(page).getAttribute('aria-activedescendant'), await options(page).nth(1).getAttribute('id'))
  await shot(page, 'tim-nhat-ky')
  await page.keyboard.press('Control+k'); await field(page).waitFor({ state: 'detached' })   // bấm lần nữa thì đóng

  await page.getByRole('button', { name: /Tìm chức năng/ }).click(); await field(page).fill('cdps'); await options(page).first().click()
  await visible(page, 'h2:has-text("ân đối")')
  await page.keyboard.press('Control+k'); await visible(page, '.search-title:has-text("Mở gần đây")')
  assert.equal(await options(page).first().getAttribute('data-id'), 'cdps')
  // Mũi tên đi tới cuối danh sách dài vẫn thấy dòng đang chọn.
  await page.keyboard.press('ArrowUp')
  assert.ok(await options(page).last().evaluate(e => { const r = e.getBoundingClientRect(), b = e.closest('.search-list').getBoundingClientRect(); return r.top >= b.top - 1 && r.bottom <= b.bottom + 1 }))
  await page.keyboard.press('Escape')

  await find(page, 'pkt', 'Chứng từ kế toán')
  const text = labelled(page, 'Diễn giải').locator('input'); await text.click(); await page.keyboard.type('a/b'); assert.equal(await text.inputValue(), 'a/b')
  await text.fill('')
})

test('Lọc theo quyền: kế toán viên không thấy sao lưu, Enter khi không có kết quả thì không làm gì', { timeout: 60_000 }, async () => {
  const page = await open('ketoan')
  await page.keyboard.press('Control+k'); await field(page).fill('sao luu')
  await visible(page, 'text=Không có chức năng hay dữ liệu nào khớp'); await page.keyboard.press('Enter'); assert.equal(await field(page).count(), 1)
})

test('Điện thoại: hộp tìm vừa màn, không tràn ngang', { timeout: 60_000 }, async () => {
  const page = await open('ktt'); await page.setViewportSize({ width: 390, height: 780 })
  await page.getByRole('button', { name: /Tìm chức năng/ }).click(); await options(page).first().waitFor()
  assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth + 1))
  await shot(page, 'tim-dien-thoai')
})
