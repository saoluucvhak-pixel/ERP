// Mục 6 của prompt tổng thể (22/12/2026): các điểm phải sửa khi rà 14 nhóm điều hướng.
import test from 'node:test'
import assert from 'node:assert/strict'
import { call, ctx, goScreen, isoToday, labelled, newPartner, open, postedJournal, stockDoc, stockIn, visible, warehouse, WEB } from './lib.mjs'

const api = path => call('GET', path, null, ctx.preparerToken, ctx.company)
const write = (method, path, body) => call(method, path, body, ctx.preparerToken, ctx.company)
const chief = async (method, path, body) => call(method, path, body, await ctx.login('ktt'), ctx.company)
const tag = p => `${p}${Date.now().toString(36).slice(-6)}`.toUpperCase()
/** Thay cách trả lời hộp thoại mặc định (luôn đồng ý) để đọc nội dung và chọn. */
const dialogs = (page, answer) => { const seen = []; page.removeAllListeners('dialog'); page.on('dialog', d => { seen.push(d.message()); return answer() ? d.accept() : d.dismiss() }); return seen }

test('6.6: phiếu xuất đã tính giá hiện đúng giá trị xuất theo sổ kho, không còn "chờ tính giá"', async () => {
  await stockIn(ctx.item('GOKEO'), '10', '5000000')
  const d = await stockDoc({ type: 'Issue', warehouseId: await warehouse('K-AVG'), lines: [{ itemId: ctx.item('GOKEO'), quantity: '2', amount: null, counterAccountId: ctx.A('EXP') }] })
  const value = (await api(`/stock-documents/${d.id}/values`))[0].value
  assert.ok(Number(value) > 0)
  const page = await open('ketoan')
  await goScreen(page, 'stock', undefined, { open: { type: 'stockDocument', id: d.id } })
  const cell = page.locator('.panel', { hasText: 'In phiếu' }).locator('table.grid tbody tr').first().locator('td').nth(4)
  await cell.filter({ hasText: /\d/ }).waitFor()
  assert.equal((await cell.innerText()).replaceAll('.', ''), String(value).replace(/[.,]0+$/, ''))
})

test('6.3: lịch vay đã sửa tay không bị sinh lại im lặng; đổi thông số sau khi xem trước thì báo lệch', async () => {
  const bank = await newPartner('Other')
  const loan = await write('POST', '/loans', { code: tag('KU'), description: 'Vay thử', lenderId: bank.id, principalAccountId: ctx.A('LOAN'), interestExpenseAccountId: ctx.A('INT_EXP'), accruedInterestAccountId: ctx.A('INT_ACC'),
    contractAmount: '120000000', startDate: isoToday(), maturityDate: `${Number(isoToday().slice(0, 4)) + 2}-12-31`, annualRatePercent: '8' })
  await chief('POST', `/loans/${loan.id}/activate`)
  const page = await open('ketoan')
  await goScreen(page, 'loans')
  await page.locator('tr', { hasText: loan.code }).getByRole('button', { name: 'Lịch trả nợ' }).click()
  await labelled(page, 'Ngày trả đầu tiên').locator('input').fill(`${Number(isoToday().slice(0, 4)) + 1}-02-10`)
  await page.getByRole('button', { name: 'Sinh lịch xem trước' }).click()
  const first = page.locator('[aria-label="Gốc kỳ 1"]'); await first.waitFor()
  await labelled(page, 'Số kỳ').locator('input').fill('6')
  await visible(page, 'text=Thông số đã đổi sau khi sinh lịch')
  await labelled(page, 'Số kỳ').locator('input').fill('12')
  await page.locator('text=Thông số đã đổi sau khi sinh lịch').waitFor({ state: 'detached' })

  await first.fill('12345678')
  await labelled(page, 'Số kỳ').locator('input').fill('6')
  let ok = false
  const seen = dialogs(page, () => ok)
  await page.getByRole('button', { name: 'Sinh lịch xem trước' }).click()
  await page.waitForFunction(() => document.querySelector('[aria-label="Gốc kỳ 12"]'))
  assert.equal(seen.length, 1); assert.match(seen[0], /sửa tay/)
  assert.equal(await first.inputValue(), '12345678')
  ok = true
  await page.getByRole('button', { name: 'Sinh lịch xem trước' }).click()
  await page.locator('[aria-label="Gốc kỳ 12"]').waitFor({ state: 'detached' })
  assert.notEqual(await first.inputValue(), '12345678')
})

test('6.7: thành phẩm có nhiều đối tượng tính giá thành thì phải chọn, không tự lấy đối tượng đầu tiên', async () => {
  await write('PUT', `/production/boms/${ctx.item('DAMSX')}`, { lines: [{ rawItemId: ctx.item('GOKEO'), quantityPerUnit: '1.2', scrapRate: '0' }], note: null })
  const page = await open('ketoan')
  await goScreen(page, 'production')
  const item = labelled(page, 'Thành phẩm (đã có định mức)').locator('select'), object = labelled(page, 'Đối tượng tính giá thành').locator('select')
  await item.locator('option', { hasText: 'DAMSX' }).waitFor({ state: 'attached' })
  await item.selectOption(ctx.item('DAMSX'))
  assert.notEqual(await object.inputValue(), '', 'chỉ có một đối tượng thì tự điền')

  const wip2 = await chief('POST', '/accounts', { code: tag('WIP'), name: 'Dở dang dây chuyền 2', parentCode: null, isPostable: true, requiresPartner: false, balanceDisplay: 'Net', openItemNature: 'None', cashKind: 'None', negativeBalancePolicy: 'None' })
  await chief('POST', '/production/cost-objects', { code: tag('SX'), name: 'Dây chuyền 2', itemId: ctx.item('DAMSX'), wipAccountId: wip2.id, plannedUnitCost: '700000' })
  const again = await open('ketoan')
  await goScreen(again, 'production')
  const item2 = labelled(again, 'Thành phẩm (đã có định mức)').locator('select')
  await item2.locator('option', { hasText: 'DAMSX' }).waitFor({ state: 'attached' })
  await item2.selectOption(ctx.item('DAMSX'))
  assert.equal(await labelled(again, 'Đối tượng tính giá thành').locator('select').inputValue(), '')
  await visible(again, 'text=có 2 đối tượng tính giá thành')
})

test('6.8: lập thẻ từ đề nghị đã duyệt: kế thừa tên, loại; lưu xong đề nghị chuyển "Đã lập thẻ"', async () => {
  const name = `Máy nghiền ${tag('M')}`
  const req = await write('POST', '/assets/requests', { class: 'FixedAsset', name, department: 'Xưởng 1', estimatedCost: '50000000', neededDate: isoToday(), reason: 'Thay máy cũ' })
  await chief('POST', `/assets/requests/${req.id}/decide`, { approve: true, note: null })
  const buy = await postedJournal(`Mua ${name}`, [{ accountId: ctx.A('FA'), side: 'D', amount: '50000000' }, { accountId: ctx.A('AP'), side: 'C', amount: '50000000', partnerId: ctx.P('NCC01') }])
  const page = await open('ketoan')
  await goScreen(page, 'assets')
  await page.locator('tr', { hasText: req.number }).getByRole('button', { name: 'Lập thẻ' }).click()
  await visible(page, `text=Lập thẻ cho đề nghị ${req.number}`)
  const form = page.locator('section.panel', { hasText: 'Thẻ tài sản mới' })
  assert.equal(await form.locator('label', { hasText: /^Tên/ }).locator('input').inputValue(), name)
  assert.equal(await form.locator('label', { hasText: /^Loại/ }).locator('select').inputValue(), 'FixedAsset')
  assert.equal(await form.locator('input[type=checkbox][aria-label^="Chọn"]:checked').count(), 0, 'không tự coi hóa đơn là nguyên giá')
  await form.locator('label', { hasText: /^Mã/ }).locator('input').fill(tag('TS'))
  for (const [label, code] of [['TK tài sản', 'FA'], ['TK hao mòn', 'FA_ACC'], ['TK chi phí', 'DEP_EXP']]) await form.locator(`select[aria-label="${label}"]`).selectOption(ctx.A(code))
  await form.locator(`[aria-label="Chọn ${buy.number}"]`).check()
  await form.getByRole('button', { name: 'Lưu nháp' }).click()
  await page.locator('tr', { hasText: req.number }).filter({ hasText: 'Đã lập thẻ' }).waitFor()
  const done = (await api('/assets/requests')).find(r => r.id === req.id)
  assert.equal((await api(`/assets?asOf=${isoToday()}`)).find(a => a.id === done.assetId)?.name, name)
})

test('6.13: nhập thẻ tài sản đầu kỳ chọn OPB đã ghi sổ, thấy ngày và phần nguyên giá còn gán', async () => {
  const jan = `${isoToday().slice(0, 4)}-01-01`
  const v = await write('POST', '/vouchers', { voucherType: 'OPB', voucherDate: jan, postingDate: jan, description: 'Số dư đầu kỳ thử', lines: [{ accountId: ctx.A('FA'), side: 'D', amount: '70000000' }, { accountId: ctx.A('RETAINED'), side: 'C', amount: '70000000' }] })
  const page0 = await open('ketoan')
  const pick = async page => { await goScreen(page, 'opening'); await page.locator('.card-tile', { hasText: 'TSCĐ, CCDC' }).click(); return labelled(page, 'Chứng từ số dư đầu kỳ').locator('select') }
  assert.equal(await (await pick(page0)).locator('option', { hasText: v.number }).count(), 0, 'chưa ghi sổ thì chưa chọn được')
  let x = await api(`/vouchers/${v.id}`)
  for (const [step, who] of [['submit', write], ['approve', chief], ['post', chief]]) x = await who('POST', `/vouchers/${v.id}/${step}?rowVersion=${x.rowVersion}`, {})
  const page = await open('ketoan')
  const select = await pick(page)
  await select.locator('option', { hasText: v.number }).waitFor({ state: 'attached' })
  await select.selectOption(v.number)
  await visible(page, 'text=FA: còn 70.000.000 / 70.000.000')
  await chief('POST', `/vouchers/${v.id}/reverse`, { reversalDate: jan, reason: 'Dọn số dư thử: chưa gán thẻ thì thẻ và sổ cái lệch, ca khóa sổ không khóa được' })
})

test('6.8: ảnh báo sự cố gửi lỗi thì chỉ gửi lại đúng ảnh đó vào phiếu đã có', async () => {
  const line = (await api(`/assets/cost-candidates?accountId=${ctx.A('FA')}`))[0]
  const code = tag('QR')
  const asset = await write('POST', '/assets', { code, name: 'Máy quét thử', class: 'FixedAsset', assetAccountId: ctx.A('FA'), accumulatedAccountId: ctx.A('FA_ACC'), expenseAccountId: ctx.A('DEP_EXP'), proration: 'FullMonth', residualValue: '0', usefulLifeMonths: 60, inServiceDate: isoToday(), costSources: [{ journalLineId: line.journalLineId, amount: '1000000' }] })
  await chief('POST', `/assets/${asset.id}/activate`)
  const page = await open('ketoan')
  const requests = [], photos = []
  page.on('request', r => { if (r.method() !== 'POST') return; if (r.url().endsWith('/api/assets/maintenance/requests')) requests.push(r); if (r.url().includes('/api/attachments/')) photos.push(new URL(r.url())) })
  let fail = true
  await page.route(/\/api\/attachments\/.*hong\.png/, r => (fail && r.request().method() === 'POST' ? r.fulfill({ status: 422, contentType: 'application/json', body: '{"code":"TEST","message":"Đường truyền lỗi"}' }) : r.continue()))
  await page.goto(`${WEB}/#/m/a/${code}`)
  await visible(page, 'text=Máy quét thử')
  const png = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==', 'base64')
  await page.locator('section', { hasText: 'Báo sự cố' }).locator('input[type=file]').setInputFiles([{ name: 'tot.png', mimeType: 'image/png', buffer: png }, { name: 'hong.png', mimeType: 'image/png', buffer: png }])
  await page.locator('textarea').fill('Máy kêu to')
  await page.getByRole('button', { name: 'Gửi báo sự cố' }).click()
  const retry = page.getByRole('button', { name: 'Gửi lại 1 ảnh' })
  await visible(page, 'text=hong.png: không gửi được')   // nút đã hiện (khóa) từ lúc ảnh này còn đang gửi: phải chờ lần gửi đầu hỏng hẳn rồi mới cho đường truyền tốt lại
  fail = false
  await retry.click()
  await retry.waitFor({ state: 'detached' })
  assert.equal(requests.length, 1, 'không gửi lại yêu cầu')
  assert.deepEqual(photos.map(u => u.searchParams.get('fileName')), ['tot.png', 'hong.png', 'hong.png'])
  assert.equal(new Set(photos.map(u => u.pathname)).size, 1, 'cùng một phiếu')
})

test('6.3: khoản ngoại tệ ở báo cáo công nợ mở thẳng màn Ngoại tệ, chọn sẵn đúng khoản', async () => {
  const kh = await newPartner('Customer')
  await postedJournal('Bán USD thử', [{ accountId: ctx.A('AR'), side: 'D', amount: '5000000', partnerId: kh.id, foreignCurrency: 'USD', foreignAmount: '200', exchangeRate: '25000' }, { accountId: ctx.A('REV'), side: 'C', amount: '5000000' }])
  const page = await open('ketoan')
  await goScreen(page, 'arap', 'Sales')
  await labelled(page, 'Tài khoản công nợ').locator('select').selectOption(ctx.A('AR'))
  await labelled(page, 'Đối tượng (chi tiết)').locator('select').selectOption(kh.id)
  await page.getByRole('button', { name: 'Xem', exact: true }).click()
  const row = page.locator('table.grid', { hasText: 'Gốc' }).locator('tbody tr').first()
  await row.locator('input[type=checkbox]').check()
  await page.getByRole('button', { name: 'Thu / chi ngoại tệ (1 khoản)' }).click()
  await page.locator('[aria-label="Nguyên tệ thanh toán"]').waitFor()
  assert.equal(await page.locator('[aria-label="Nguyên tệ thanh toán"]').count(), 1)
  assert.equal(await page.locator('section', { hasText: 'Thu / chi ngoại tệ theo hóa đơn' }).locator('select[aria-label="Đối tượng"]').inputValue(), kh.id)
})

test('6.14: đổi công ty, đăng xuất khi đang nhập dở phải hỏi; từ chối thì còn nguyên nội dung', async () => {
  const page = await open('ketoan')
  await goScreen(page, 'bank'); await page.getByRole('button', { name: 'Sao kê & đối chiếu' }).click()
  await page.locator('summary', { hasText: 'Nhập sao kê' }).click()
  const box = page.locator('details textarea').first()
  await box.fill('đang nhập dở')
  let ok = false
  const seen = dialogs(page, () => ok)
  for (const name of ['Đổi công ty', 'Đăng xuất']) await page.getByRole('button', { name, exact: true }).first().click()
  assert.equal(seen.length, 2)
  assert.equal(await box.inputValue(), 'đang nhập dở')
  ok = true
  await page.getByRole('button', { name: 'Đổi công ty', exact: true }).first().click()
  await page.locator('button', { hasText: 'DEV01' }).first().waitFor()
})

test('6.10: nhập HĐĐT mà đường truyền lỗi thì báo rõ, giữ nội dung; gửi lại đúng nguyên văn chỉ nhập một lần', async () => {
  const text = JSON.stringify({ sourceName: `Thử ${tag('X')}`, invoices: [{ direction: 'Input', sellerTaxCode: '0301234567', sellerName: 'NCC thử', buyerTaxCode: '0101234567', series: 'C26T', number: tag('9'), issueDate: isoToday(), amountBeforeVat: '1000', vatAmount: '100', totalPayment: '1100', status: 'Original' }] }, null, 2)   // không có rates: phần chi tiết không bắt buộc
  const page = await open('ketoan')
  await goScreen(page, 'vat'); await page.getByRole('button', { name: /Nhập dữ liệu HĐĐT/ }).first().click()
  const box = page.locator('textarea[aria-label="Dữ liệu hóa đơn điện tử"]'); await box.fill(text)
  let broken = true
  await page.route('**/api/vat/einvoices/import', r => (broken ? r.fulfill({ status: 502, contentType: 'text/html', body: '<html>Bad gateway</html>' }) : r.continue()))
  await page.getByRole('button', { name: 'Nhập', exact: true }).click()
  await visible(page, '.msg.error')
  assert.doesNotMatch(await page.locator('.msg.error').first().innerText(), /Unexpected token|JSON/)
  assert.equal(await box.inputValue(), text)
  broken = false
  const sentBody = page.waitForRequest(r => r.url().endsWith('/vat/einvoices/import'))
  await page.getByRole('button', { name: 'Nhập', exact: true }).click()
  assert.equal((await sentBody).postData(), text)
  await visible(page, 'text=Đã nhập 1')
  await page.getByRole('button', { name: 'Nhập', exact: true }).click()
  await visible(page, '.msg.error')
  await box.fill('{"sourceName":"x","invoices":[{"direction":"Input","amountBeforeVat":"abc"}]}')
  await page.getByRole('button', { name: 'Nhập', exact: true }).click()
  await visible(page, 'text=không đúng định dạng')
})

test('6.1: bấm "Phải thu" ở Tổng quan mở công nợ phải thu, "Phải trả" mở công nợ phải trả', async () => {
  const page = await open('ketoan')
  for (const [label, title] of [['Phải thu', 'Công nợ phải thu'], ['Phải trả', 'Công nợ phải trả']]) {
    await page.getByRole('button', { name: 'Tổng quan' }).first().click()
    await page.locator('.ov-row', { hasText: label }).first().click()
    await page.getByRole('heading', { name: 'Công nợ', exact: true }).waitFor()
    assert.equal(await page.locator('.tabs .active, [aria-selected=true], [aria-current=page]').filter({ hasText: title }).count(), 1, `${label} phải mở ${title}`)
  }
})

test('6.4: danh mục cần đặt hiện lượng đã đặt chưa nhận và mở đúng đơn vừa tạo', async () => {
  const code = tag('VT')
  const item = await chief('POST', '/items', { code, name: 'Vật tư dưới tồn tối thiểu', unit: 'cái', inventoryAccountCode: 'INV' })
  await chief('PUT', `/items/${item.id}/commercial`, { salePrice: null, defaultVatRate: null, minStock: '50', reorderQty: '80' })
  const supplier = await newPartner('Supplier')
  const order = await write('POST', '/cycles/procurement/reorder-list/create-order', { partnerId: supplier.id, lines: [{ itemId: item.id, quantity: '80', unitPrice: '1000' }] })
  const page = await open('ketoan')
  await goScreen(page, 'procurement', 'Purchase')
  const row = page.locator('tr', { hasText: code }).filter({ has: page.locator('input[type=checkbox]') })
  await row.waitFor()
  assert.match(await row.locator('td').nth(4).innerText(), /^80/)
  const opened = page.waitForResponse(r => r.url().includes(order.id) && r.ok())
  await row.getByRole('button', { name: order.number }).click()
  await opened
})
