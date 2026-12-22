// Mục 2 và P1 của prompt tổng thể (22/12/2026): số còn lại, nguồn của dòng và dữ liệu mang theo khi chuyển màn.
import test from 'node:test'
import assert from 'node:assert/strict'
import { call, confirmedOrder, ctx, enabledOption, goScreen, isoToday, labelled, newPartner, open, optionValue, postedInvoice, stockDoc, stockIn, visible, warehouse } from './lib.mjs'

const api = (path) => call('GET', path, null, ctx.preparerToken, ctx.company)
const cell = (page, name, row = 0) => page.locator(`[aria-label="${name}"]`).nth(row)
const invoiceBody = (partnerId, no, amount) => ({ kind: 'Sales', partnerId, invoiceSeries: 'E2E', invoiceNo: no, invoiceDate: isoToday(), postingDate: isoToday(), dueDate: null, currency: null, exchangeRate: null, description: 'Hóa đơn thử', lines: [{ quantity: '1', unitPrice: amount, accountId: ctx.A('SALESREV'), vatRate: null }] })
const dispatch = async (partner, quantity, order) => stockDoc({ type: 'Issue', partnerId: partner.id, warehouseId: await warehouse('K-AVG'), lines: [{ itemId: ctx.item('DAMSX'), quantity, counterAccountId: ctx.A('COGS'), orderId: order?.id ?? null, orderLineNo: order ? 1 : null }] })
const chooseSource = async (page, text, row = 0) => { await enabledOption(page, '[aria-label="Dòng phiếu kho"]', text); const s = cell(page, 'Dòng phiếu kho', row); await s.selectOption(await optionValue(s, text)) }

test('Mục 2: phiếu 100, lập 40 rồi còn 60, 25 rồi còn 35; màn hình tự điền số còn lại và gửi đúng phần đã nhập', async () => {
  await stockIn(ctx.item('DAMSX'), '1000', '500000000')
  const kh = await newPartner('Customer')
  const order = await confirmedOrder({ kind: 'Sales', partnerId: kh.id, lines: [{ itemId: ctx.item('DAMSX'), quantity: '100', unitPrice: '900000', vatRate: '8', discountPercent: '2' }] })
  const slip = await dispatch(kh, '100', order)
  const page = await open('ketoan')
  await goScreen(page, 'trade', 'Sales')
  for (const [i, [before, take]] of [['100', '40'], ['60', '25'], ['35', null]].entries()) {
    await chooseSource(page, slip.number)
    assert.equal(await cell(page, 'Số lượng').inputValue(), before)
    if (i === 0) {
      assert.deepEqual([await cell(page, 'Đơn giá').inputValue(), await cell(page, 'Thuế suất').inputValue(), await cell(page, 'Chiết khấu %').inputValue()], ['900.000', '8', ''], 'chiết khấu để trống = máy chủ kế thừa theo đơn, không tính hai lần')
      assert.equal(await labelled(page, 'Khách hàng').locator('select').inputValue(), kh.id, 'đối tượng lấy theo phiếu')
    }
    if (!take) break
    await cell(page, 'Số lượng').fill(take)
    await labelled(page, 'Ký hiệu HĐ').locator('input').fill('E2E'); await labelled(page, 'Số HĐ').locator('input').fill(`P${i}`)
    const sent = page.waitForRequest(r => r.method() === 'POST' && r.url().endsWith('/api/invoices'))
    await page.getByRole('button', { name: 'Lưu hóa đơn nháp' }).click()
    assert.equal((await sent).postDataJSON().lines[0].stockQuantity, take)
    await visible(page, 'text=Đã lập')
    await page.waitForFunction(() => document.querySelector('[aria-label="Dòng phiếu kho"]').value === '')
  }
  const saved = (await api('/invoices?kind=Sales&page=1&pageSize=20')).items.filter(x => x.partnerId === kh.id)
  assert.deepEqual(saved.map(x => Number(x.total)).sort((a, b) => a - b), [22050000, 35280000])   // 25 và 40 × 900.000 × 98%
})

test('Mục 2: vừa lưu hóa đơn, danh sách nguồn chưa tải lại xong thì chưa cho chọn nguồn theo số cũ', async () => {
  await stockIn(ctx.item('DAMSX'), '100', '50000000')
  const kh = await newPartner('Customer'), slip = await dispatch(kh, '100')
  const page = await open('ketoan')
  await goScreen(page, 'trade', 'Sales')
  await chooseSource(page, slip.number)
  await cell(page, 'Số lượng').fill('40'); await cell(page, 'Đơn giá').fill('1000')
  await labelled(page, 'Ký hiệu HĐ').locator('input').fill('E2E'); await labelled(page, 'Số HĐ').locator('input').fill('CHAM')
  let release; const gate = new Promise(r => { release = r })
  await page.route('**/api/invoices/sources*', async r => { await gate; await r.continue() })
  await page.getByRole('button', { name: 'Lưu hóa đơn nháp' }).click()
  await visible(page, 'text=Đã lập')
  assert.equal(await cell(page, 'Dòng phiếu kho').isDisabled(), true)
  release()
  await chooseSource(page, slip.number)
  assert.equal(await cell(page, 'Số lượng').inputValue(), '60')
})

test('Mục 2: đổi nguồn A → B → không nguồn thì số lượng, giá, thuế của nguồn cũ không ở lại', async () => {
  await stockIn(ctx.item('DAMSX'), '100', '50000000')
  const kh = await newPartner('Customer')
  const line = (q, p, v) => ({ kind: 'Sales', partnerId: kh.id, lines: [{ itemId: ctx.item('DAMSX'), quantity: q, unitPrice: p, vatRate: v }] })
  const a = await dispatch(kh, '10', await confirmedOrder(line('10', '900000', '8'))), b = await dispatch(kh, '7', await confirmedOrder(line('7', '800000', '10')))
  const page = await open('ketoan')
  await goScreen(page, 'trade', 'Sales')
  const row = async () => [await cell(page, 'Số lượng').inputValue(), await cell(page, 'Đơn giá').inputValue(), await cell(page, 'Thuế suất').inputValue()]
  await chooseSource(page, a.number); assert.deepEqual(await row(), ['10', '900.000', '8'])
  await chooseSource(page, b.number); assert.deepEqual(await row(), ['7', '800.000', '10'])
  await cell(page, 'Dòng phiếu kho').selectOption(''); assert.deepEqual((await row()).slice(0, 2), ['', ''])
})

test('P1-05: thu tiền từ hàng chờ thu điền đúng khoản và số còn lại; đổi khách thì bỏ liên kết; hủy điều hướng không để lại gì', async () => {
  const kh = await newPartner('Customer')
  await postedInvoice(invoiceBody(kh.id, 'THU1', '10000000'))
  const page = await open('ketoan')
await goScreen(page, 'revenue', 'Sales')
  await page.locator('tr', { hasText: 'E2E/THU1' }).filter({ hasText: kh.code }).first().getByRole('button', { name: 'Lập phiếu thu' }).click()
  await visible(page, 'h2:has-text("Thu / Chi tiền")')
  await page.waitForFunction(() => document.querySelector('[aria-label="Chứng từ công nợ"]')?.value)
  assert.equal(await cell(page, 'Số tiền').inputValue(), '10.000.000')
  assert.equal(await labelled(page, 'Đối tượng').locator('select').inputValue(), kh.id)
  await labelled(page, 'Đối tượng').locator('select').selectOption(ctx.P('KH01'))
  assert.deepEqual([await cell(page, 'Chứng từ công nợ').inputValue(), await cell(page, 'Số tiền').inputValue()], ['', ''])
  await labelled(page, 'Đối tượng').locator('select').selectOption(kh.id)
  await enabledOption(page, '[aria-label="Chứng từ công nợ"]', '10.000.000')
  const s = cell(page, 'Chứng từ công nợ'); await s.selectOption(await optionValue(s, '10.000.000'))
  await cell(page, 'Số tiền').fill('4000000')
  const sent = page.waitForRequest(r => r.method() === 'POST' && r.url().endsWith('/api/documents'))
  await page.getByRole('button', { name: 'Lưu nháp' }).click()
  const body = (await sent).postDataJSON()
  assert.deepEqual([body.partnerId, body.lines.length, body.lines[0].amount, !!body.lines[0].settleJournalLineId], [kh.id, 1, '4000000', true])
  await visible(page, 'text=Đã tạo')
})

test('P1-05: người dùng từ chối rời màn thì phiếu thu dựng sẵn không xuất hiện ở lần mở sau', async () => {
  const kh = await newPartner('Customer')
  await postedInvoice(invoiceBody(kh.id, 'HUY1', '3000000'))
  const page = await open('ketoan')
  await goScreen(page, 'trade', 'Sales')
  await labelled(page, 'Số HĐ').locator('input').fill('đang nhập dở')
  const lineId = (await api(`/documents/open-items?documentType=CR&businessEvent=CUSTOMER_RECEIPT&partnerId=${kh.id}&date=${isoToday()}`)).items[0].journalLineId
  await page.evaluate(() => { window.confirm = () => false })
  await goScreen(page, 'cash', undefined, { voucherType: 'CR', businessEvent: 'CUSTOMER_RECEIPT', from: { type: 'openItems', partnerId: kh.id, lineIds: [lineId] } })
  assert.equal(await labelled(page, 'Số HĐ').locator('input').inputValue(), 'đang nhập dở', 'đã từ chối rời màn')
  await page.evaluate(() => { window.confirm = () => true })
  await goScreen(page, 'cash')
  await visible(page, 'h2:has-text("Thu / Chi tiền")')
  assert.equal(await page.locator('[aria-label="Số tiền"]').first().inputValue(), '')
})
