// Đợt 26/12/2026: thử công thức trước khi lưu, nhân bản / sửa / xóa bộ kết chuyển, rà nhãn báo cáo, danh sách thiết lập ban đầu, bộ test quy tắc hạch toán.
import test from 'node:test'
import assert from 'node:assert/strict'
import { mkdirSync } from 'node:fs'
import path from 'node:path'
import { WEB, addUser, answerConfirms, browser, call, ctx, goScreen, opened, visible } from './lib.mjs'

const shot = async (page, name) => { if (process.env.E2E_OUT) { mkdirSync(process.env.E2E_OUT, { recursive: true }); await page.screenshot({ path: path.join(process.env.E2E_OUT, `${name}.png`), fullPage: true }) } }
const PW = 'E2e-Thiet-Lap-1'
let code, user, one, ready

/** Một công ty riêng dùng chung cho cả tệp, dựng ở lần gọi đầu. */
const prepare = () => ready ??= (async () => {
  code = `TL${Date.now().toString(36).slice(-5)}`.toUpperCase(); user = `tl${code}`.toLowerCase()
  const admin = await ctx.login('admin')
  const regimeVersionId = (await call('POST', '/admin/regime-versions', { regimeCode: 'TT99', regimeName: 'Chế độ kế toán doanh nghiệp', versionCode: code, effectiveFrom: '2025-01-01', effectiveTo: null, sources: [{ ruleGroup: 'BCTC', documentNo: 'TT99', issuedDate: null, article: null, url: null }] }, admin)).id
  const company = (await call('POST', '/admin/companies', { code, name: 'Công ty thử thiết lập', taxCode: null, functionalCurrency: 'VND', regimeVersionId }, admin)).id
  const userId = await addUser(admin, user, user, PW)
  for (const roleCode of ['ADMIN', 'CHIEF_ACCOUNTANT']) await call('POST', '/admin/grants', { userId, companyId: company, roleCode }, admin)
  const token = (await call('POST', '/auth/login', { userName: user, password: PW })).token
  one = (m, p, b) => call(m, p, b, token, company)
  const plain = { parentId: null, isPostable: true, requiresPartner: false, openItemNature: 'None', cashKind: 'None' }
  for (const [c, name, more] of [['1111', 'Tiền mặt', { cashKind: 'Cash' }], ['1281', 'Tiền gửi có kỳ hạn'], ['511', 'Doanh thu'], ['632', 'Giá vốn'], ['911', 'Xác định kết quả'], ['4212', 'Lãi năm nay']])
    await one('POST', '/accounts', { ...plain, code: c, name, ...more })
})()

async function openCompany() {
  await prepare()
  const page = await browser.newPage({ viewport: { width: 1360, height: 900 } }), log = []
  opened.push({ page, log }); page.on('console', m => log.push(m.text())); page.on('pageerror', e => log.push(e.message)); await answerConfirms(page)
  await page.goto(WEB + '/'); await page.getByLabel('Tên đăng nhập').fill(user); await page.getByLabel('Mật khẩu').fill(PW); await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
  await page.locator(`button:has-text("${code}"), .quick-add-btn`).first().waitFor()
  if (!await page.locator('.quick-add-btn').count()) await page.locator('button', { hasText: code }).first().click()
  await visible(page, '.quick-add-btn')
  return page
}

test('Thiết lập ban đầu: chín việc đúng thứ tự, chọn kỳ thuế tại chỗ, nút đi thẳng tới chỗ xử lý', { timeout: 120_000 }, async () => {
  const page = await openCompany()
  await goScreen(page, 'setup', undefined, { setupTab: 'start' })
  const row = key => page.locator(`tr[data-step=${key}]`)
  await row('regime').waitFor()
  assert.deepEqual(await page.locator('tr[data-step]').evaluateAll(r => r.map(x => x.dataset.step)), ['regime', 'accounts', 'roles', 'stock', 'vat', 'closing', 'approval', 'operation', 'opening'])
  await row('regime').getByText('Chưa xong').waitFor(); await row('accounts').getByText('Đã xong').waitFor()
  await row('vat').getByText('Chưa xong').waitFor()
  assert.equal(await page.getByLabel('Kỳ kê khai thuế GTGT').inputValue(), '', 'chưa chọn thì không được hiện sẵn một kỳ')
  await page.getByLabel('Kỳ kê khai thuế GTGT').selectOption('quarter')
  await row('vat').getByText('Theo quý.', { exact: true }).waitFor()
  assert.equal((await one('GET', '/settings/vat-frequency')).quarterly, true)
  await shot(page, 'thiet-lap-ban-dau')
  await row('opening').getByRole('button', { name: 'Mở Năm tài chính' }).click()
  await page.getByRole('heading', { name: 'Mở năm tài chính mới' }).waitFor()
  await one('POST', '/fiscal-years', { code: '2026', startDate: '2026-01-01', endDate: '2026-12-31' })
  await page.getByRole('button', { name: 'Thiết lập ban đầu', exact: true }).click()
  await row('closing').getByRole('button').click()
  await page.getByRole('heading', { name: 'Bút toán kết chuyển cuối kỳ' }).waitFor()
})

test('Bộ kết chuyển: lập, sửa và xóa bản nháp, nhân bản bộ đang hiệu lực, hỏi khi bỏ dở', { timeout: 120_000 }, async () => {
  const page = await openCompany()
  await goScreen(page, 'setup', undefined, { setupTab: 'auto' })
  const panel = page.locator('section.panel', { hasText: 'Bút toán kết chuyển cuối kỳ' })
  const fill = async (i, text, from, to) => { await panel.getByLabel('Diễn giải').nth(i).fill(text); await panel.getByLabel('TK nguồn').nth(i).fill(from); const box = panel.getByRole('combobox', { name: 'TK đích', exact: true }).nth(i); await box.fill(to.split(' ')[0]); await page.locator('.item-list').getByRole('option', { name: to, exact: true }).click() }
  await panel.getByLabel('Mã bộ quy tắc').fill('KC')
  await fill(0, 'Doanh thu', '511', '911 – Xác định kết quả')
  await panel.getByRole('button', { name: 'Lưu bộ quy tắc (Nháp)' }).click()
  await panel.getByRole('button', { name: 'Sửa KC phiên bản 1' }).click()
  assert.ok(await panel.getByLabel('Mã bộ quy tắc').isDisabled())
  await panel.getByRole('button', { name: 'Thêm bước' }).click()
  await fill(1, 'Giá vốn', '632', '911 – Xác định kết quả')
  // Đang sửa dở: đổi tab thì hỏi, trả lời không thì nội dung còn nguyên; chưa cho kích hoạt bản đang sửa.
  const asked = await answerConfirms(page, false)
  await page.getByRole('button', { name: 'Vai trò tài khoản', exact: true }).click()
  await page.waitForFunction(() => window.__confirms.asked.length === 1)
  assert.match((await asked.asked())[0], /Rời màn hình/)
  assert.equal(await panel.getByLabel('TK nguồn').nth(1).inputValue(), '632')
  await panel.getByRole('button', { name: 'Kích hoạt KC phiên bản 1' }).click()
  await panel.getByText('Bộ này đang sửa dở').waitFor()
  await answerConfirms(page, true)
  await panel.getByRole('button', { name: 'Lưu bản nháp đã sửa' }).click()
  await page.getByText('Đã sửa bản nháp KC phiên bản 1.').waitFor()
  await panel.getByText('2. Giá vốn: 632 → 911').waitFor()
  await panel.getByRole('button', { name: 'Kích hoạt KC phiên bản 1' }).click()
  await page.getByText('Đã kích hoạt KC phiên bản 1.').waitFor()
  assert.equal(await panel.getByRole('button', { name: /^(Sửa|Xóa nháp) KC/ }).count(), 0, 'bộ đang hiệu lực không sửa, không xóa được')

  await panel.getByRole('button', { name: 'Nhân bản KC phiên bản 1' }).click()
  assert.deepEqual(await panel.getByLabel('TK nguồn').evaluateAll(x => x.map(i => i.value)), ['511', '632'])
  await panel.getByRole('button', { name: 'Thêm bước' }).click()
  await fill(2, 'Lãi lỗ', '911', '4212 – Lãi năm nay')
  await panel.getByRole('button', { name: 'Lưu bộ quy tắc (Nháp)' }).click()
  await panel.getByRole('button', { name: 'Xóa nháp KC phiên bản 2' }).waitFor()
  await shot(page, 'bo-ket-chuyen')
  let sets = await one('GET', '/closing/rule-sets')
  assert.deepEqual(sets.map(s => [s.version, s.status, s.steps.length]).sort(), [[1, 'Active', 2], [2, 'Draft', 3]])
  await panel.getByRole('button', { name: 'Xóa nháp KC phiên bản 2' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Xóa nháp', exact: true }).click()
  await page.getByText('Đã xóa bản nháp KC phiên bản 2.').waitFor()
  sets = await one('GET', '/closing/rule-sets')
  assert.deepEqual(sets.map(s => s.version), [1])
})

test('Soạn mẫu: báo đúng dòng sai, xem thử giá trị mà không lưu, bỏ dở thì hỏi', { timeout: 120_000 }, async () => {
  const page = await openCompany()
  if (!(await one('GET', '/periods')).length) await one('POST', '/fiscal-years', { code: '2026', startDate: '2026-01-01', endDate: '2026-12-31' })
  await goScreen(page, 'reports')
  await page.getByRole('button', { name: 'Mẫu báo cáo', exact: true }).click()
  await page.getByRole('button', { name: 'Mẫu mới' }).click()
  await page.getByText('Cú pháp công thức').click()
  await page.getByText('lũy kế từ ngày đầu năm tài chính').waitFor()
  await page.getByLabel('Mã mẫu').fill('THU'); await page.getByLabel('Tên', { exact: true }).fill('Mẫu thử')
  await page.getByLabel('Tên dòng 1').fill('Doanh thu'); await page.getByLabel('Công thức dòng 1').fill('NET_X(511*)')
  await page.getByRole('button', { name: 'Kiểm tra công thức' }).click()
  await page.getByText('Có 1 lỗi cần sửa trước khi lưu').waitFor()
  assert.equal(await page.getByLabel('Công thức dòng 1').getAttribute('aria-invalid'), 'true')
  await shot(page, 'soan-mau-loi')
  await page.getByLabel('Công thức dòng 1').fill('YTD(NET_C(511*))')
  assert.equal(await page.getByText('Có 1 lỗi cần sửa').count(), 0, 'sửa công thức thì kết quả cũ phải mất')
  await page.getByLabel('Chạy thử với số liệu').selectOption({ label: 'Tháng 03/2026' })
  await page.getByRole('button', { name: 'Kiểm tra công thức' }).click()
  await page.getByText('Công thức và quy tắc kiểm tra đều hợp lệ.').waitFor()
  await page.getByText('bản đang soạn, chưa lưu').waitFor()
  await shot(page, 'soan-mau-chay-thu')
  assert.deepEqual(await one('GET', '/report-definitions'), [])
  const asked = await answerConfirms(page, false)
  await page.getByRole('button', { name: 'Hủy', exact: true }).click()
  await page.waitForFunction(() => window.__confirms.asked.length === 1)
  assert.match((await asked.asked())[0], /Bỏ nội dung đang nhập/)
  assert.equal(await page.getByLabel('Mã mẫu').inputValue(), 'THU')
  await page.getByRole('button', { name: 'Lưu nháp' }).click()
  await page.getByRole('button', { name: 'Mẫu mới' }).waitFor()
  assert.deepEqual((await one('GET', '/report-definitions')).map(d => d.code), ['THU'])
})

test('Hệ thống tài khoản: lọc tài khoản chưa gắn nhãn báo cáo', { timeout: 120_000 }, async () => {
  const page = await openCompany()
  await goScreen(page, 'accounts')
  await page.getByRole('button', { name: /Chưa gắn nhãn BC/ }).click()
  await page.getByText('Chưa gắn không có nghĩa là sai').waitFor()
  const codes = await page.locator('table.grid tbody tr td:first-child').allTextContents()
  assert.ok(codes.some(c => c.trim().endsWith('1281')) && !codes.some(c => /1111|911/.test(c)), codes.join())
  await page.locator('tr', { hasText: '1281' }).getByText(/Mẫu xét: .*TDT/).waitFor()
  await shot(page, 'ra-nhan-bao-cao')
  await page.getByLabel('Sửa TK 1281').click()
  await page.getByRole('dialog').getByLabel('Nhãn BC').fill('TDT')
  await page.getByRole('dialog').getByRole('button', { name: 'Lưu' }).click()
  await page.getByText('Đã cập nhật TK 1281.').waitFor()
  assert.equal(await page.locator('table.grid tbody tr', { hasText: '1281' }).count(), 0)
})

test('Quy tắc hạch toán mẫu: chạy bộ test hiện từng tình huống đạt và không đạt', { timeout: 120_000 }, async () => {
  await prepare()
  const definition = { lines: [{ side: 'D', account: 'LINE:COUNTER_ACCOUNT' }, { side: 'C', account: 'DOC:MAIN_ACCOUNT' }] }
  const testCases = amount => [{ name: 'chi giá vốn', document: { main_account_code: '1111', lines: [{ amount: '5', counter_account_code: '632' }] }, expected: [{ side: 'D', account_code: '632', amount }, { side: 'C', account_code: '1111', amount }] }]
  for (const [c, amount] of [['CP-DUNG', '5'], ['CP-SAI', '6']])
    await one('POST', '/rules', { code: c, documentType: 'CP', businessEvent: 'EXPENSE', priority: 10, effectiveFrom: '2026-01-01', effectiveTo: null, definition, testCases: testCases(amount), description: null })
  const page = await openCompany()
  await goScreen(page, 'setup', undefined, { setupTab: 'auto' })
  await page.getByText('Xem và chạy bộ test quy tắc hạch toán mẫu').click()
  await page.getByLabel('Hiện cả bản nháp và bản đã thay thế').check()
  await page.getByRole('button', { name: 'Chạy bộ test kiểm tra CP-DUNG v1' }).click()
  await page.locator('tr', { hasText: 'CP-DUNG' }).getByText('✓ chi giá vốn').waitFor()
  await page.getByRole('button', { name: 'Chạy bộ test kiểm tra CP-SAI v1' }).click()
  await page.locator('tr', { hasText: 'CP-SAI' }).getByText('Không đạt', { exact: true }).waitFor()
  await page.locator('tr', { hasText: 'CP-SAI' }).getByText(/✗ chi giá vốn: ./).waitFor()
  await shot(page, 'quy-tac-mau')
})
