// Prompt V13 (23/12/2026): đường đi của dữ liệu giữa các màn mới nối (LT26, LT31, LT33) và hộp nhập trong phần mềm.
import test from 'node:test'
import assert from 'node:assert/strict'
import { call, confirmedOrder, ctx, goScreen, isoToday, labelled, newPartner, open, postedInvoice, stockDoc, stockIn, visible, warehouse } from './lib.mjs'

const api = (path) => call('GET', path, null, ctx.preparerToken, ctx.company)

test('LT31: phần giữ hàng mở phiếu xuất đúng kho, đơn, dòng và số còn giữ; phần đã nhả thì không điền', async () => {
  await stockIn(ctx.item('DAMSX'), '100', '50000000')
  const kh = await newPartner('Customer')
  const order = await confirmedOrder({ kind: 'Sales', partnerId: kh.id, lines: [{ itemId: ctx.item('DAMSX'), quantity: '10', unitPrice: '900000' }] })
  const [hold] = await api(`/reservations?orderId=${order.id}`)
  assert.ok(hold, 'xác nhận đơn phải giữ hàng')
  await stockDoc({ type: 'Issue', partnerId: kh.id, warehouseId: hold.warehouseId, lines: [{ itemId: ctx.item('DAMSX'), quantity: '4', counterAccountId: ctx.A('COGS'), orderId: order.id, orderLineNo: 1 }] })
  const page = await open('ketoan')
  await goScreen(page, 'stock')
  await page.getByRole('button', { name: /[Gg]iữ hàng/ }).first().click()
  await page.locator('tr', { hasText: order.number }).getByRole('button', { name: 'Lập phiếu xuất' }).click()
  const qty = page.locator('[aria-label="Số lượng"]').first()
  await page.waitForFunction(() => document.querySelector('[aria-label="Số lượng"]')?.value === '6')
  assert.equal(await qty.inputValue(), '6')
  assert.equal(await labelled(page, 'Loại phiếu').locator('select').inputValue(), 'Issue')
  const sent = page.waitForRequest(r => r.method() === 'POST' && r.url().endsWith('/api/stock-documents'))
  await page.getByRole('button', { name: 'Lưu nháp' }).click()
  const body = (await sent).postDataJSON()
  assert.deepEqual([body.type, body.warehouseId, body.partnerId, body.lines[0].orderId, body.lines[0].orderLineNo, body.lines[0].quantity], ['Issue', hold.warehouseId, kh.id, order.id, 1, '6'])
  // Phần giữ đã nhả: màn đích báo rõ, không điền số cũ.
  await call('POST', `/reservations/${hold.id}/release`, { reason: 'Khách đổi lịch' }, await ctx.login('ktt'), ctx.company).catch(() => {})
  await goScreen(page, 'home')
  await goScreen(page, 'stock', undefined, { stockTab: 'docs', stockType: 'Issue', from: { type: 'reservation', id: hold.id, orderId: order.id } })
  await visible(page, 'text=đã xuất hết hoặc đã được nhả')
})

test('LT33: từ khoản phải thu sang đề nghị xóa nợ đúng khách, đúng khoản và đúng số còn nợ', async () => {
  const kh = await newPartner('Customer'), other = await newPartner('Customer')
  const body = (p, no, amount) => ({ kind: 'Sales', partnerId: p, invoiceSeries: 'E2E', invoiceNo: no, invoiceDate: isoToday(), postingDate: isoToday(), dueDate: null, currency: null, exchangeRate: null, description: 'Hóa đơn thử', lines: [{ quantity: '1', unitPrice: amount, accountId: ctx.A('SALESREV'), vatRate: null }] })
  await postedInvoice(body(kh.id, 'XN1', '700000')); await postedInvoice(body(kh.id, 'XN2', '300000')); await postedInvoice(body(other.id, 'XN3', '900000'))
  const cands = await api(`/sales-approvals/write-offs/candidates?partnerId=${kh.id}&asOf=${isoToday()}`)
  const target = cands.find(c => c.open === '300000')
  const page = await open('ketoan')
  await goScreen(page, 'salesapproval', undefined, { from: { type: 'receivable', partnerId: kh.id, lineIds: [target.journalLineId] } })
  const box = page.getByRole('dialog', { name: 'Phiếu xóa nợ phải thu khó đòi' })
  await box.locator('tbody tr').nth(1).waitFor()
  assert.equal(await box.getByLabel(`Xóa ${target.voucherNumber}`).inputValue(), '300.000')
  assert.equal(await box.locator('tbody tr').count(), 2, 'chỉ khoản của đúng khách')
  // Phản hồi của khách cũ về muộn không được ghép vào khách mới.
  let release; const gate = new Promise(r => { release = r })
  await page.route(`**/write-offs/candidates?partnerId=${other.id}*`, async r => { await gate; await r.continue() })
  const select = box.locator('select').first()
  await select.selectOption(other.id); await select.selectOption(kh.id)
  const late = page.waitForResponse(r => r.url().includes(other.id)); release(); await late
  await box.locator('tbody tr').nth(1).waitFor()
  assert.equal(await box.locator('tbody tr').count(), 2)
})

test('LT26: trả hàng mua chọn dòng từ bảng của hóa đơn gốc, không gõ số dòng', async () => {
  const ncc = await newPartner('Supplier')
  const receipt = await stockDoc({ type: 'Receipt', partnerId: ncc.id, warehouseId: await warehouse('K-AVG'), lines: [{ itemId: ctx.item('DAMSX'), quantity: '10', amount: '5000000', counterAccountId: ctx.A('GRNI') }] }, false)
  const inv = await postedInvoice({ kind: 'Purchase', partnerId: ncc.id, invoiceSeries: 'E2E', invoiceNo: 'TH1', invoiceDate: isoToday(), postingDate: isoToday(), dueDate: null, currency: null, exchangeRate: null, description: 'Mua để trả', lines: [{ stockDocumentId: receipt.id, stockLineNo: 1, unitPrice: '500000', vatRate: null }] })
  const options = await api(`/invoices/${inv.id}/return-options`)
  assert.deepEqual([options.length, options[0].quantity, options[0].remaining], [1, '10', '10'])
})

test('Hộp nhập trong phần mềm: Escape bỏ thao tác, thiếu lý do thì không gửi được', async () => {
  const page = await open('ketoan')
  const answer = page.evaluate(async () => { const { askText } = await import('/src/ask.ts'); return askText('Lý do hủy thử:') })
  const box = page.getByRole('dialog', { name: /Lý do hủy thử/ })
  await box.waitFor()
  assert.equal(await box.getByRole('button', { name: 'Đồng ý' }).isDisabled(), true)
  await page.keyboard.press('Escape')
  assert.equal(await answer, null)
  const second = page.evaluate(async () => { const { askText } = await import('/src/ask.ts'); return askText('Lý do hủy thử:') })
  await box.locator('input').fill('  Nhập nhầm  '); await box.getByRole('button', { name: 'Đồng ý' }).click()
  assert.equal(await second, 'Nhập nhầm')
})
