// Mục 3, 4 và P1-01…P1-04 của prompt tổng thể (22/12/2026): đi hết chuỗi bằng nút trên giao diện, kiểm tra ĐÚNG ID và đúng trường gửi lên máy chủ.
import test from 'node:test'
import assert from 'node:assert/strict'
import { call, confirmedOrder, ctx, enabledOption, goScreen, isoToday, labelled, newPartner, open, postedInvoice, stockDoc, stockIn, visible, warehouse } from './lib.mjs'

const api = path => call('GET', path, null, ctx.preparerToken, ctx.company)
const cell = (page, name, row = 0) => page.locator(`[aria-label="${name}"]`).nth(row)
const vals = (page, ...names) => Promise.all(names.map(n => cell(page, n).inputValue()))
const sent = (page, path) => page.waitForRequest(r => r.method() === 'POST' && r.url().endsWith('/api' + path)).then(r => r.postDataJSON())
const day = n => { const d = new Date(); d.setDate(d.getDate() + n); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}` }

async function activeContract(partnerId, qty, price, tax = '8') {
  const chief = await ctx.login('ktt'), c = await call('POST', '/contracts', { kind: 'Sales', name: 'Hợp đồng thử', category: 'Quantity', partnerId, effectiveDate: day(-5), expirationDate: day(30),
    lines: [{ itemId: ctx.item('DAMSX'), committedQty: qty, unitPrice: price, discountRate: '0', taxRate: tax }] }, ctx.preparerToken, ctx.company)
  const view = async () => (await api(`/contracts/${c.id}`)).header
  await call('POST', `/contracts/${c.id}/submit?version=${(await view()).version}`, {}, ctx.preparerToken, ctx.company)
  await call('POST', `/contracts/${c.id}/decide?version=${(await view()).version}`, { approve: true, note: null }, chief, ctx.company)
  return { id: c.id, code: (await view()).code }
}

test('Mục 3: hợp đồng 100 → đơn 80 → giao 30, còn 50 → hóa đơn; mỗi bước chỉ bấm nút chuyển nguồn', async () => {
  await stockIn(ctx.item('DAMSX'), '1000', '500000000')
  const kh = await newPartner('Customer'), hd = await activeContract(kh.id, '100', '900000')
  let page = await open('ketoan')
  await goScreen(page, 'contracts', 'Sales', { open: { type: 'contract', id: hd.id } })
  await page.getByRole('button', { name: 'Lập đơn hàng' }).click()
  await page.waitForFunction(() => [...document.querySelectorAll('button')].some(b => b.textContent.includes('Lấy các dòng cam kết còn lại')))
  assert.equal(await cell(page, 'Đối tác theo hợp đồng').inputValue(), `${kh.code} – Đối tượng thử ${kh.code}`)
  await page.getByRole('button', { name: /Lấy các dòng cam kết còn lại/ }).click()
  assert.deepEqual(await vals(page, 'Số lượng', 'Đơn giá', 'Thuế suất'), ['100', '900.000', '8'])
  await cell(page, 'Số lượng').fill('80')
  await labelled(page, 'Diễn giải').locator('input').fill('Đơn theo hợp đồng')
  let body = sent(page, '/orders')
  await page.getByRole('button', { name: 'Lưu đơn nháp' }).click()
  body = await body
  assert.deepEqual([body.contractId, body.partnerId, body.lines[0].quantity, body.lines[0].unitPrice, body.lines[0].vatRate], [hd.id, kh.id, '80', '900000', '8'])
  await visible(page, 'text=Đã lập đơn')
  const order = (await api(`/orders/page?kind=Sales&page=1&pageSize=20`).catch(async () => ({ items: await api('/orders?kind=Sales') }))).items.find(o => o.partnerId === kh.id)
  await call('POST', `/orders/${order.id}/confirm?rowVersion=1`, {}, await ctx.login('ktt'), ctx.company)

  page = await open('ketoan')
  await goScreen(page, 'orders', 'Sales', { open: { type: 'order', id: order.id } })
  await page.locator('tr', { hasText: order.number }).first().getByRole('button', { name: 'Lập phiếu xuất' }).click()
  await page.waitForFunction(() => document.querySelector('[aria-label="Theo đơn hàng"]')?.value)
  assert.deepEqual(await vals(page, 'Số lượng', 'Theo đơn hàng'), ['80', `${order.id}:1`])
  assert.equal(await cell(page, 'Vật tư').getAttribute('data-value'), ctx.item('DAMSX'))
  assert.equal(await cell(page, 'TK đối ứng').inputValue(), ctx.A('COGS'), 'tài khoản giá vốn theo vai trò của công ty')
  await labelled(page, 'Kho').locator('select').selectOption(await warehouse('K-AVG'))
  await cell(page, 'Số lượng').fill('30')
  body = sent(page, '/stock-documents')
  await page.getByRole('button', { name: 'Lưu nháp' }).click()
  body = await body
  assert.deepEqual([body.type, body.partnerId, body.lines[0].orderId, body.lines[0].orderLineNo, body.lines[0].quantity], ['Issue', kh.id, order.id, 1, '30'])
  await visible(page, 'text=Đã lập Phiếu xuất')
  const slip = (await api(`/stock-documents/page?partnerId=${kh.id}`)).items[0]
  await call('POST', `/stock-documents/${slip.id}/post?rowVersion=${slip.rowVersion}`, {}, await ctx.login('ktt'), ctx.company)
  assert.equal((await api(`/orders/deliverable?kind=Sales&orderId=${order.id}`)).lines[0].outstanding, '50')

  page = await open('ketoan')
  await goScreen(page, 'stock', undefined, { stockTab: 'docs', open: { type: 'stockDocument', id: slip.id } })
  await page.locator('tr', { hasText: slip.number }).first().getByRole('button', { name: 'Lập hóa đơn' }).click()
  await page.waitForFunction(() => document.querySelector('[aria-label="Dòng phiếu kho"]')?.value)
  assert.deepEqual(await vals(page, 'Số lượng', 'Đơn giá', 'Thuế suất'), ['30', '900.000', '8'])
  assert.equal(await labelled(page, 'Khách hàng').locator('select').inputValue(), kh.id)
})

test('Mục 3: chọn hợp đồng A rồi B khi mạng chậm thì điều khoản của A không đè lên B', async () => {
  const kh = await newPartner('Customer'), a = await activeContract(kh.id, '11', '111000'), b = await activeContract(kh.id, '22', '222000')
  const page = await open('ketoan')
  await goScreen(page, 'orders', 'Sales')
  let release; const gate = new Promise(r => { release = r })
  await page.route(`**/api/contracts/${a.id}`, async r => { await gate; await r.continue() })
  const pick = page.locator('label:has-text("Theo hợp đồng") select')
  await page.waitForFunction(t => [...document.querySelectorAll('option')].some(o => o.textContent.includes(t)), a.code)
  await pick.selectOption(a.id); await pick.selectOption(b.id)
  await page.getByRole('button', { name: /Lấy các dòng cam kết còn lại/ }).click()
  const late = page.waitForResponse(r => r.url().endsWith(`/contracts/${a.id}`)); release(); await late
  assert.deepEqual(await vals(page, 'Số lượng', 'Đơn giá'), ['22', '222.000'])
  await pick.selectOption('')
  assert.deepEqual(await vals(page, 'Số lượng', 'Đơn giá'), ['', ''], 'bỏ hợp đồng thì lượng và giá theo hợp đồng không ở lại')
})

test('P1-01: hồ sơ đơn hàng mở đúng phiếu kho theo ID', async () => {
  await stockIn(ctx.item('DAMSX'), '100', '50000000')
  const kh = await newPartner('Customer'), o = await confirmedOrder({ kind: 'Sales', partnerId: kh.id, lines: [{ itemId: ctx.item('DAMSX'), quantity: '5', unitPrice: '1000' }] })
  const slip = await stockDoc({ type: 'Issue', partnerId: kh.id, warehouseId: await warehouse('K-AVG'), documentDate: isoToday(), lines: [{ itemId: ctx.item('DAMSX'), quantity: '5', counterAccountId: ctx.A('COGS'), orderId: o.id, orderLineNo: 1 }] })
  const page = await open('ketoan')
  await goScreen(page, 'orders', 'Sales', { open: { type: 'order', id: o.id } })
  await page.getByRole('button', { name: `Mở ${slip.number}` }).click()
  await visible(page, `tr.selected:has-text("${slip.number}")`)
})

test('Mục 3: từ Công nợ chọn khoản còn nợ rồi lập phiếu thu đúng khoản, đúng số', async () => {
  const kh = await newPartner('Customer')
  await postedInvoice({ kind: 'Sales', partnerId: kh.id, invoiceSeries: 'E2E', invoiceNo: 'CN1', invoiceDate: isoToday(), postingDate: isoToday(), description: 'Hóa đơn thử', lines: [{ quantity: '1', unitPrice: '6000000', accountId: ctx.A('SALESREV'), basis: 'Quantity' }] })
  const page = await open('ketoan')
  await goScreen(page, 'arap', 'Sales')
  await enabledOption(page, 'select', kh.code)
  await labelled(page, 'Tài khoản công nợ').locator('select').selectOption(ctx.A('AR')); await labelled(page, 'Đối tượng (chi tiết)').locator('select').selectOption(kh.id)
  await page.getByRole('button', { name: 'Xem', exact: true }).click()
  await page.locator('table.grid input[type=checkbox]').first().check()
  await page.getByRole('button', { name: 'Lập phiếu thu (1 khoản)' }).click()
  await page.waitForFunction(() => document.querySelector('[aria-label="Chứng từ công nợ"]')?.value)
  assert.equal(await cell(page, 'Số tiền').inputValue(), '6.000.000')
})
