// Phần còn lại của V13: mật khẩu lần đầu; hóa đơn bán ngoại tệ ở hàng chờ thu và kế hoạch tiền; nhãn báo cáo theo ngày; in trọn bộ báo cáo.
import test from 'node:test'
import assert from 'node:assert/strict'
import { WEB, browser, call, ctx, goScreen, isoToday, newPartner, open, opened, labelled, postedInvoice, postedJournal, visible } from './lib.mjs'

/** Thay window.print: giữ lại nội dung trang in thay vì mở hộp thoại của trình duyệt. */
const capturePrint = page => page.evaluate(() => { window.printed = null; window.print = () => { window.printed = document.querySelector('.print-sheet').innerText } })
const printed = async page => (await page.waitForFunction(() => window.printed)).jsonValue()
const shot = async (page, name) => { if (process.env.E2E_SHOT) await page.screenshot({ path: `${process.env.E2E_SHOT}/${name}.png`, fullPage: true }) }

test('Người mới đăng nhập phải đổi mật khẩu quản trị giao rồi mới vào ERP', async () => {
  const chief = await ctx.login('admin'), name = `moi${Date.now().toString(36)}`, temporary = 'Tam-thoi-123456', mine = 'Cua-toi-123456'
  const { id } = await call('POST', '/admin/users', { userName: name, fullName: 'Người mới', password: temporary }, chief)
  await call('POST', '/admin/grants', { userId: id, companyId: ctx.company, roleCode: 'ACCOUNTANT' }, chief)
  const page = await browser.newPage(); opened.push({ page, log: [] })
  const enter = async pw => { await page.goto(WEB + '/'); await page.fill('input[autocomplete=username]', name); await page.fill('input[autocomplete=current-password]', pw); await page.click('button:has-text("Đăng nhập")') }
  await enter(temporary)
  await visible(page, 'h2:has-text("Đặt mật khẩu của bạn")')
  await shot(page, 'mat-khau')
  const [current, next, confirm] = await page.locator('input[type=password]').all()
  await current.fill(temporary); await next.fill(mine); await confirm.fill('khac-khac-123')
  const save = page.getByRole('button', { name: 'Đổi mật khẩu và vào ERP' })
  await save.click(); await visible(page, 'text=Hai lần nhập mật khẩu mới không khớp')
  await confirm.fill(mine); await save.click()
  await page.locator('button:has-text("DEV01"), .quick-add-btn').first().waitFor()
})

test('Hóa đơn bán USD: hàng chờ thu hiện nguyên tệ và phần thuế, sang đúng màn thu, vào kế hoạch tiền; thông báo nợ không quy USD ra đồng', async () => {
  const kh = await newPartner('Customer'), old = `${Number(isoToday().slice(0, 4))}-01-15`
  const base = { kind: 'Sales', partnerId: kh.id, invoiceSeries: 'E2E', invoiceDate: isoToday(), postingDate: isoToday(), currency: 'USD', exchangeRate: '25000', description: 'Bán USD', lines: [{ quantity: '1', unitPrice: '100', accountId: ctx.A('REV'), vatRate: '10' }] }
  await postedInvoice({ ...base, invoiceNo: `S${kh.code}`, dueDate: isoToday() })
  const page = await open('ketoan')
  await goScreen(page, 'home')
  const plan = page.locator('.panel', { hasText: 'Kế hoạch tiền theo ngày đáo hạn' })
  await plan.locator('tbody tr', { hasText: /gồm .*USD/ }).first().waitFor()
  await shot(page, 'ke-hoach-tien')

  await goScreen(page, 'revenue', 'Sales')
  const row = page.locator('.panel', { hasText: 'Hàng chờ thu tiền theo ngày đáo hạn' }).locator('tbody tr', { hasText: kh.code })
  await row.waitFor()
  assert.match(await row.textContent(), /2\.750\.000.*100 USD \+ thuế 250\.000/)
  await shot(page, 'hang-cho-thu')
  await row.getByRole('button', { name: 'Thu USD' }).click()
  const panel = page.locator('section.panel', { hasText: 'Thu / chi ngoại tệ theo hóa đơn' })
  await panel.locator('tbody tr input[type=checkbox]:checked').waitFor()
  assert.equal(await panel.getByLabel('Nguyên tệ thanh toán').inputValue(), '100')
  await goScreen(page, 'revenue', 'Sales')
  await row.getByRole('button', { name: 'Thu phần thuế' }).click()
  await page.waitForFunction(() => [...document.querySelectorAll('input')].some(i => i.value === '250.000'))

  await postedInvoice({ ...base, invoiceNo: `Q${kh.code}`, invoiceDate: old, postingDate: old, dueDate: old })
  await goScreen(page, 'home'); await goScreen(page, 'revenue', 'Sales')
  await capturePrint(page)
  await page.locator('.panel', { hasText: 'Nợ quá hạn theo khách hàng' }).locator('tbody tr', { hasText: kh.code }).getByRole('button', { name: 'In thông báo' }).click()
  const text = await printed(page)
  assert.match(text, /100 USD \+ 250\.000 VND/); assert.doesNotMatch(text, /2\.750\.000/)
})

test('Nhãn báo cáo đổi từ một ngày; in trọn bộ có cả báo cáo, bảng thuyết minh và phần lời', async () => {
  const chief = await ctx.login('ktt'), year = isoToday().slice(0, 4), api = (m, p, b) => call(m, p, b, chief, ctx.company)
  await postedJournal('Thu tiền cho bộ báo cáo', [{ accountId: ctx.A('CASH'), side: 'D', amount: '7000' }, { accountId: ctx.A('REV'), side: 'C', amount: '7000' }])
  const page = await open('ktt')
  await goScreen(page, 'setup')
  await page.getByRole('button', { name: 'Hệ thống tài khoản' }).first().click()
  const acc = page.locator('tbody tr', { hasText: 'RETAINED' }).first()
  await acc.getByRole('button', { name: 'Sửa' }).click()
  const box = page.getByRole('dialog')
  await labelled(box, 'Nhãn BC').locator('input').fill('DH')
  await labelled(box, 'Nhãn mới áp dụng từ ngày').locator('input').fill(`${year}-07-01`)
  await shot(page, 'nhan')
  await box.getByRole('button', { name: 'Lưu' }).click(); await box.waitFor({ state: 'detached' })
  assert.deepEqual(await api('GET', `/accounts/${ctx.A('RETAINED')}/tag-history`), [{ validTo: `${year}-06-30`, tags: null }])

  const define = (code, name) => api('POST', '/report-definitions', { code, name, category: 'Kiểm thử', legalReference: null, lines: [{ code: '10', name: `Tiền ${code}`, formula: 'BAL_D(CASH)', indent: 0, bold: false, note: null }], checks: [], columns: null })
  await define('B01-DN', 'Tình hình tài chính thử'); await define('B09-DN-V9', 'Bảng mục chín thử')
  await api('POST', '/report-narratives', { input: { fromDate: `${year}-01-01`, toDate: isoToday(), section: 'V.9', title: 'Tài sản cố định', content: 'Lời của mục chín', responsiblePerson: '', sourceReference: '', relatedLines: '', reviewedAfterCarry: false }, rowVersion: null })
  await goScreen(page, 'reports')
  await page.getByRole('button', { name: 'Chốt trọn bộ…' }).click()
  for (const code of ['B01-DN v', 'B09-DN-V9 v']) await page.locator('label', { hasText: code }).locator('input').first().check()
  await page.getByRole('button', { name: 'Xem trọn bộ' }).click()
  await capturePrint(page)
  await page.getByRole('button', { name: 'In trọn bộ' }).click()
  const text = await printed(page)
  const at = ['Tình hình tài chính thử', 'Bản thuyết minh báo cáo tài chính', 'V.9. Tài sản cố định (bản nháp, chưa duyệt)', 'Lời của mục chín', 'Bảng mục chín thử', 'Bản xem trước, chưa chốt'].map(s => text.toLowerCase().lastIndexOf(s.toLowerCase()))
  assert.ok(at.every(i => i >= 0) && at.every((x, i) => i === 0 || x > at[i - 1]), JSON.stringify(at) + text)

  await page.getByRole('button', { name: /^Chốt 2 báo cáo/ }).click()
  await visible(page, 'text=Đã chốt bộ')
  await page.getByRole('button', { name: 'Kết quả đã chốt' }).click()
  await page.locator('details', { hasText: 'B09-DN-V9' }).first().locator('summary').click()
  await page.evaluate(() => { window.printed = null })
  await page.getByRole('button', { name: 'In trọn bộ' }).first().click()
  assert.match(await printed(page), /Bản nội bộ, chốt lúc/)
})
