// Mục 3, 4 và P1-01…P1-04 của prompt tổng thể (22/12/2026): đi hết chuỗi bằng nút trên giao diện, kiểm tra ĐÚNG ID và đúng trường gửi lên máy chủ.
import test from 'node:test'
import assert from 'node:assert/strict'
import { call, confirmedOrder, ctx, enabledOption, goScreen, isoToday, labelled, newPartner, open, optionValue, postedInvoice, stockDoc, stockIn, visible, warehouse } from './lib.mjs'

const api = path => call('GET', path, null, ctx.preparerToken, ctx.company)
const cell = (page, name, row = 0) => page.locator(`[aria-label="${name}"]`).nth(row)
const vals = (page, ...names) => Promise.all(names.map(n => cell(page, n).inputValue()))
const sent = (page, path) => page.waitForRequest(r => r.method() === 'POST' && r.url().endsWith('/api' + path)).then(r => r.postDataJSON())
const day = n => { const d = new Date(); d.setDate(d.getDate() + n); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}` }

test('P1-01: số ở Tổng quan và bảng kiểm đóng kỳ mở ra danh sách đúng bằng số đã đếm', async () => {
  const old = await call('POST', '/vouchers', { voucherType: 'GJ', voucherDate: `${isoToday().slice(0, 4)}-01-15`, postingDate: `${isoToday().slice(0, 4)}-01-15`, description: 'Nháp tháng 1',
    lines: [{ accountId: ctx.A('CASH'), side: 'D', amount: '1000' }, { accountId: ctx.A('RETAINED'), side: 'C', amount: '1000' }] }, ctx.preparerToken, ctx.company)
  const count = (await api('/vouchers?status=Draft&take=1')).total
  const page = await open('ktt')
  await goScreen(page, 'home')
  await page.locator('tr', { hasText: 'Chứng từ nháp' }).locator('td.num').filter({ hasText: /^\d+$/ }).waitFor()
  await page.locator('tr', { hasText: 'Chứng từ nháp' }).click()
  await visible(page, `tr:has-text("${old.number}")`)
  assert.ok((await page.locator('.smart-filter').innerText()).includes(String(count)), 'số dòng trên bộ lọc bằng số ở Tổng quan')

  await goScreen(page, 'periods')
  await page.locator('tbody tr').first().getByRole('button', { name: 'Bảng kiểm và khóa sổ' }).click()
  const row = page.locator('tr', { hasText: 'Chứng từ nháp trong kỳ' }); await row.waitFor()
  const inPeriod = Number(await row.locator('td.num').first().innerText())
  await row.getByRole('button', { name: 'Mở' }).click()
  await visible(page, `tr:has-text("${old.number}")`)
  assert.equal(await page.locator('table.grid tbody tr:has(input[type=checkbox])').count(), inPeriod)
})

test('P1-03: tạo bút toán kết chuyển hiện số chứng từ và mở đúng chứng từ đó', async () => {
  const page = await open('ketoan')
  await goScreen(page, 'periods')
  const made = page.waitForResponse(r => r.url().endsWith('/closing/generate'))
  await page.locator('tbody tr').filter({ has: page.getByRole('button', { name: 'Xem trước kết chuyển' }) }).last().getByRole('button', { name: 'Xem trước kết chuyển' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Tạo bút toán kết chuyển' }).click()
  const res = await made
  if (!res.ok()) assert.fail(`kết chuyển: ${await res.text()}`)
  const v = await res.json()
  await page.getByRole('button', { name: `Mở ${v.number}` }).click()
  await visible(page, `.panel strong:has-text("${v.number}")`)
})

test('P1-03: danh sách lệnh thanh toán mở đúng tập lệnh vừa lập', async () => {
  const ncc = await newPartner('Supplier'), mk = n => call('POST', '/payment-orders', { bankAccountId: ctx.A('BANK'), partnerId: ncc.id, amount: '1000', requestedDate: isoToday(), description: `Lệnh ${n}`, beneficiaryAccountNo: null, beneficiaryBank: null, settleJournalLineId: null, businessEvent: 'SUPPLIER_PAYMENT' }, ctx.preparerToken, ctx.company)
  const [a, , c] = [await mk(1), await mk(2), await mk(3)]
  const page = await open('ketoan')
  await goScreen(page, 'bank', undefined, { tab: 'orders', list: { ids: [a.id, c.id] } })
  await visible(page, 'text=Đang lọc: 2 lệnh vừa lập')
  const numbers = page.locator('table.grid tbody tr td:nth-child(2)')
  await page.waitForFunction(() => document.querySelectorAll('table.grid tbody tr').length === 2)
  assert.deepEqual((await numbers.allInnerTexts()).sort(), [a.number, c.number].sort())
})

test('Mục 4: nhập sao kê xong mà tự khớp lỗi thì chỉ chạy lại tự khớp, sao kê không bị nhập hai lần', async () => {
  const acc = (await call('POST', '/accounts', { code: `NH${Date.now().toString(36).slice(-5)}`.toUpperCase(), name: 'Ngân hàng thử', parentCode: null, isPostable: true, requiresPartner: false, balanceDisplay: 'Net', openItemNature: 'None', cashKind: 'Bank', negativeBalancePolicy: 'None' }, await ctx.login('ktt'), ctx.company)).id
  const page = await open('ktt')
  await goScreen(page, 'bank'); await page.getByRole('button', { name: 'Sao kê & đối chiếu' }).click()
  await labelled(page, 'Tài khoản ngân hàng').locator('select').selectOption(acc)
  await page.locator('summary', { hasText: 'Nhập sao kê' }).click()
  await labelled(page, 'Số dư cuối').locator('input').fill('200')
  await cell(page, 'Nội dung sao kê').fill(`${isoToday()};100;;Hai giao dịch giống nhau\n${isoToday()};100;;Hai giao dịch giống nhau`)   // cùng ngày, cùng tiền nhưng là hai giao dịch thật
  let imports = 0; page.on('request', r => { if (r.method() === 'POST' && r.url().endsWith('/bank-statements')) imports++ })
  await page.route('**/auto-match*', r => r.fulfill({ status: 422, contentType: 'application/json', body: '{"code":"VALIDATION_FAILED","message":"Chưa khớp được."}' }), { times: 1 })
  await page.getByRole('button', { name: /Nhập & tự khớp/ }).click()
  await visible(page, 'text=Sao kê đã được lưu, không cần nhập lại')
  assert.equal(await cell(page, 'Nội dung sao kê').inputValue(), '', 'nội dung đã nhập xong không còn để bấm nhập lần nữa')
  await page.getByRole('button', { name: 'Chạy lại tự khớp' }).click()
  await visible(page, 'text=chưa khớp 2')
  assert.equal(imports, 1)
  assert.deepEqual((await api(`/bank-statements?bankAccountId=${acc}`)).map(s => s.lines), [2])
})

test('P1-04: số "sau điều chỉnh" có ở cả hóa đơn nằm ngoài trang đầu', { timeout: 240_000 }, async () => {
  const kh = await newPartner('Customer'), line = p => [{ quantity: '1', unitPrice: p, accountId: ctx.A('SALESREV'), basis: 'Quantity' }], date = `${isoToday().slice(0, 4)}-02-02`
  const base = { kind: 'Sales', partnerId: kh.id, invoiceSeries: 'E2E', description: 'Hóa đơn thử' }
  const old = await postedInvoice({ ...base, invoiceNo: 'CU1', invoiceDate: date, postingDate: date, lines: line('5000000') })
  const adj = await call('POST', '/invoices/adjustments', { originalInvoiceId: old.id, purpose: 'Discount', discountKind: 'Allowance', adjustmentReason: 'PriceChange', invoiceSeries: 'E2E', invoiceNo: 'DC1', invoiceDate: date, postingDate: date, description: 'Giảm giá', lines: [{ originalLineNo: 1, amount: '1000000' }] }, ctx.preparerToken, ctx.company)
  await call('POST', `/invoices/${adj.id}/post?rowVersion=${adj.rowVersion}`, {}, await ctx.login('ktt'), ctx.company)
  for (let i = 0; i < 100; i += 10) await Promise.all(Array.from({ length: 10 }, (_, j) => call('POST', '/invoices', { ...base, invoiceNo: `MOI${i + j}`, invoiceDate: isoToday(), postingDate: isoToday(), lines: line('1000') }, ctx.preparerToken, ctx.company)))
  const page = await open('ketoan')
  await goScreen(page, 'trade', 'Sales')
  await visible(page, 'text=Đang hiển thị 100/')
  assert.equal(await page.locator(`tr:has-text("${old.number}")`).count(), 0)
  await page.getByRole('button', { name: 'Tải thêm' }).click()
  await visible(page, `tr:has-text("E2E/CU1"):has-text("sau điều chỉnh")`)
})
