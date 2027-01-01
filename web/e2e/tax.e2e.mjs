// Hồ sơ thuế (V13 mục 14): lập, nhập số có lý do, người khác soát và duyệt, ghi nhận nộp rồi khóa; nối chứng từ nộp; quyền xuất và quyền xem lương.
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { test } from 'node:test'
import { answerConfirms, WEB, addUser, browser, call, ctx, goScreen, isoToday, opened, postedJournal, visible, pick } from './lib.mjs'

const YEAR = isoToday().slice(0, 4), MONTH = isoToday().slice(5, 7)
let n = 0
/** Người dùng thử với đúng các quyền đã nêu. */
async function person(permissions) {
  const admin = await ctx.login('admin'), tag = `T${Date.now().toString(36)}${n++}`.toUpperCase()
  await call('POST', '/admin/roles', { code: tag, name: `Vai trò ${tag}`, permissions }, admin)
  const u = { userName: tag.toLowerCase(), password: `Mk-${tag}-thu-1` }
  u.id = await addUser(admin, u.userName, `Người ${tag}`, u.password)
  await call('POST', '/admin/grants', { userId: u.id, companyId: ctx.company, roleCode: tag }, admin)
  u.token = (await call('POST', '/auth/login', { userName: u.userName, password: u.password })).token
  return u
}
async function signIn(u, viewport) {
  const page = await browser.newPage({ viewport }), log = []
  opened.push({ page, log }); page.on('pageerror', e => log.push(e.message)); page.on('console', m => log.push(m.text())); await answerConfirms(page)
  await page.goto(WEB + '/')
  await page.getByLabel('Tên đăng nhập').fill(u.userName); await page.getByLabel('Mật khẩu').fill(u.password)
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
  await page.getByRole('button', { name: /DEV01/ }).click()
  await visible(page, '.quick-add-btn')
  return page
}
// Ngày 01 không ghi nhận nộp được hồ sơ của tháng này (ngày nộp phải sau ngày đầu kỳ): lập hồ sơ tháng trước.
const first = isoToday().slice(8) === '01', prev = new Date(Date.UTC(Number(YEAR), Number(MONTH) - 2, 1))
const FILE_YEAR = first ? prev.getUTCFullYear() : Number(YEAR), FILE_MONTH = first ? prev.getUTCMonth() + 1 : Number(MONTH)
const pickYear = async (page, year) => { if (year !== Number(YEAR)) await page.getByLabel('Năm của kỳ tính thuế').selectOption(String(year)) }
const openFirst = async (page, year = Number(YEAR)) => { await goScreen(page, 'tax'); await pickYear(page, year); await page.locator('tr', { hasText: '01/GTGT' }).getByRole('button', { name: 'Mở' }).first().click(); await visible(page, '[aria-label="Chỉ tiêu 22"], td:has-text("[22]")') }

test('Hồ sơ GTGT: lập, sửa có lý do, người khác soát và duyệt, ghi nhận nộp thì khóa; đưa vào sổ và nối chứng từ nộp', { timeout: 180000 }, async () => {
  const maker = await person(['report.view', 'voucher.view', 'tax.prepare']), checker = await person(['report.view', 'voucher.view', 'tax.review', 'tax.approve', 'tax.result'])
  const page = await signIn(maker)
  await goScreen(page, 'tax')
  assert.equal(await page.getByRole('button', { name: 'Bảng tính TNCN' }).count(), 0, 'không có quyền xem lương thì không có tab TNCN')
  await pickYear(page, FILE_YEAR)
  await page.getByRole('button', { name: 'Lập hồ sơ' }).click()
  const box = page.getByRole('dialog')
  await box.getByLabel('Kỳ tính thuế').selectOption(`M${FILE_MONTH}`)
  await page.waitForFunction(() => [...document.querySelectorAll('[role=dialog] select')].at(-1).value !== '')
  await box.getByRole('button', { name: 'Lập bản nháp' }).click()
  await visible(page, 'text=Dự thảo đối chiếu, chưa dùng để nộp')
  await visible(page, 'text=Chưa soát được vì còn')
  const cell = code => page.getByLabel(`Chỉ tiêu ${code}`, { exact: true })
  await cell('22').fill('0'); await page.getByLabel('Lý do 22').fill('Kỳ đầu dùng phần mềm (thử)')
  await cell('37').fill('5.000.000')
  await page.getByRole('button', { name: 'Lưu và tính lại' }).click()
  await visible(page, 'text=Đã lưu và tính lại')
  assert.equal(await cell('37').inputValue(), '5.000.000')
  for (const name of ['Soát xong', 'Duyệt', 'Xuất Excel', 'Ghi nhận đã nộp…']) assert.equal(await page.getByRole('button', { name, exact: true }).count(), 0, name)

  const p2 = await signIn(checker)
  await openFirst(p2, FILE_YEAR)
  assert.equal(await p2.getByLabel('Chỉ tiêu 37', { exact: true }).count(), 0, 'người soát không sửa số')
  await p2.getByRole('button', { name: 'Soát xong' }).click()
  await p2.getByRole('button', { name: 'Duyệt', exact: true }).click()
  await p2.getByRole('button', { name: 'Ghi nhận đã nộp…' }).click()
  const ask = p2.getByRole('dialog'); await ask.getByLabel('Mã giao dịch nộp hồ sơ').fill('THU-E2E'); await ask.locator('footer button').last().click()
  await visible(p2, 'text=Hồ sơ đã khóa')
  assert.equal(await p2.getByRole('button', { name: 'Trả lại…' }).count(), 0)
  await p2.getByRole('button', { name: 'Đưa vào sổ nghĩa vụ…' }).click()
  await p2.getByRole('dialog').getByLabel('Cơ quan thuế quản lý').fill('Thuế cơ sở (thử)'); await p2.getByRole('dialog').locator('footer button').last().click()
  await visible(p2, 'text=Đã đưa vào sổ nghĩa vụ thuế')

  // Chứng từ nộp thuế có trong sổ: nối, không sinh bút toán.
  const accounts = await call('GET', '/accounts', null, ctx.preparerToken, ctx.company), cash = accounts.find(a => a.cashKind === 'Bank' && a.isPostable), tax = ctx.A('RETAINED')
  await postedJournal('Vốn (thử thuế)', [{ accountId: cash.id, side: 'D', amount: '9000000' }, { accountId: tax, side: 'C', amount: '9000000' }])
  const slip = await postedJournal('Nộp thuế GTGT (thử)', [{ accountId: tax, side: 'D', amount: '5000000' }, { accountId: cash.id, side: 'C', amount: '5000000' }])
  const count = async () => (await call('GET', `/tax/obligations?asOf=${isoToday()}`, null, checker.token, ctx.company)).rows
  await p2.getByRole('button', { name: 'Sổ nghĩa vụ thuế' }).click()
  await p2.getByRole('button', { name: 'Nối chứng từ nộp thuế' }).click()
  const pay = p2.getByRole('dialog')
  await pick(pay.getByLabel('Tài khoản thuế', { exact: true }), tax)
  await pay.getByRole('button', { name: 'Tìm chứng từ nộp' }).click()
  const number = (await call('GET', `/vouchers/${slip.id}`, null, ctx.preparerToken, ctx.company)).number
  await pay.getByLabel(`Chọn ${number}`).check()
  await pay.getByLabel(/^Nộp cho GTGT/).first().fill('6.000.000')
  await visible(p2, 'text=vượt số của chứng từ')
  await pay.getByLabel(/^Nộp cho GTGT/).first().fill('5.000.000')
  await pay.getByRole('button', { name: 'Nối, không tạo bút toán' }).click()
  await pay.waitFor({ state: 'detached' })
  assert.equal((await count())[0].paid, '5000000')
})

test('Xuất cần cả quyền xuất dữ liệu và quyền xuất hồ sơ thuế; bị từ chối thì không có tệp', { timeout: 120000 }, async () => {
  const full = await person(['report.view', 'voucher.view', 'data.export', 'tax.export', 'tax.prepare'])
  if (!(await call('GET', `/tax/dossiers?year=${YEAR}`, null, full.token, ctx.company)).length)
    await call('POST', '/tax/dossiers', { formKey: Number(MONTH) >= 7 || YEAR > '2026' ? '01/GTGT@TT89' : '01/GTGT@TT80', periodFrom: `${YEAR}-${MONTH}-01`, periodTo: new Date(Date.UTC(Number(YEAR), Number(MONTH), 0)).toISOString().slice(0, 10), kind: 'Original' }, full.token, ctx.company)
  const only = await signIn(await person(['report.view', 'voucher.view', 'data.export']))
  await openFirst(only)
  assert.equal(await only.getByRole('button', { name: 'Xuất Excel' }).count(), 0)
  const page = await signIn(full)
  await openFirst(page)
  const file = page.waitForEvent('download')
  await page.getByRole('button', { name: 'Xuất Excel' }).click()
  assert.match((await file).suggestedFilename(), /^DEV01_Du_thao_01_GTGT/)
  await page.reload()
})

test('Bảng tính TNDN, TNCN, danh mục mẫu mở được ở màn hẹp, không lỗi', { timeout: 120000 }, async () => {
  const page = await signIn(await person(['report.view', 'voucher.view', 'sensitive.view', 'tax.prepare']), { width: 390, height: 800 })
  await goScreen(page, 'tax')
  await page.getByRole('button', { name: 'Bảng tính TNDN' }).click()
  await page.getByRole('button', { name: 'Thêm khoản điều chỉnh' }).click()
  const box = page.getByRole('dialog')
  await box.getByLabel('Số tiền').fill('1.200.000'); await box.getByLabel('Nội dung').fill('Chi không có hóa đơn (thử)'); await box.getByLabel('Căn cứ pháp lý').fill('Căn cứ thử')
  await box.getByRole('button', { name: 'Lưu' }).click()
  await visible(page, 'td:has-text("1.200.000")')
  await visible(page, 'div:has-text("Thu nhập trước khi chuyển lỗ") b:has-text("chưa có")')
  await page.getByRole('button', { name: 'Bảng tính TNCN' }).click()
  for (const t of ['Quyết toán năm', 'Hồ sơ người lao động', 'Theo kỳ']) { await page.getByRole('button', { name: t }).click(); await page.waitForLoadState('networkidle') }
  await page.getByRole('button', { name: 'Danh mục mẫu' }).click()
  await visible(page, 'text=Hồ sơ chưa hỗ trợ')
  await page.getByRole('button', { name: 'Xem để đối chiếu' }).first().click()
  await visible(page, 'th:has-text("Cách có số")')
  assert.equal(await page.locator('main .msg.error[role=alert]').count(), 0)
})

test('Phụ lục chuyển lỗ mở từ hồ sơ quyết toán, khớp tờ khai; tải bản nháp XML rồi so lại', { timeout: 120000 }, async () => {
  const u = await person(['report.view', 'voucher.view', 'tax.prepare', 'tax.export', 'data.export'])
  const loss = await call('POST', '/tax/cit/losses', { lossYear: Number(YEAR) - 2, amount: '7000000', reference: 'QT thử' }, u.token, ctx.company)
  await call('POST', '/tax/cit/loss-uses', { lossId: loss.id, year: Number(YEAR), amount: '3000000' }, u.token, ctx.company)
  await call('POST', '/tax/dossiers', { formKey: YEAR >= '2026' ? '03/TNDN@TT89' : '03/TNDN@TT80', periodFrom: `${YEAR}-01-01`, periodTo: `${YEAR}-12-31` }, u.token, ctx.company)
  const page = await signIn(u)
  await goScreen(page, 'tax')
  await page.locator('tr', { hasText: '03/TNDN' }).getByRole('button', { name: 'Mở' }).first().click()
  const box = page.getByRole('region', { name: 'Phụ lục', exact: true })
  await box.getByRole('button', { name: '03-2/TNDN' }).click()
  await box.locator('td', { hasText: '4.000.000' }).first().waitFor()
  await box.getByText('Khớp', { exact: true }).waitFor()
  const file = page.waitForEvent('download')
  await box.getByRole('button', { name: 'Tải bản nháp XML' }).click()
  const saved = await (await file).path()
  await page.getByLabel('So với tệp XML của phần mềm kê khai').setInputFiles({ name: 'nhap.xml', mimeType: 'text/xml', buffer: readFileSync(saved) })
  const result = page.getByRole('region', { name: 'So với tệp XML' })
  await result.getByText('Phụ lục 03-2/TNDN: không ô nào lệch').waitFor()
})
