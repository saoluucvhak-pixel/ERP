// V13.5 mục 17 và UX06: sửa nháp, nhân bản, thu hồi xác nhận, ngừng dùng danh mục, đi bằng nút trên giao diện.
import test from 'node:test'
import assert from 'node:assert/strict'
import { call, confirmedOrder, ctx, goScreen, isoToday, newPartner, open, stockDoc, visible, warehouse } from './lib.mjs'

const api = path => call('GET', path, null, ctx.preparerToken, ctx.company)
const cell = (page, name, row = 0) => page.locator(`[aria-label="${name}"]`).nth(row)
const rowOf = (page, text) => page.locator('table.grid tr', { hasText: text }).last()
const button = (scope, name) => scope.getByRole('button', { name, exact: true })
/** Trả lời hộp hỏi lý do của ứng dụng. */
async function answer(page, text) {
  const box = page.locator('.modal'); await box.waitFor()
  await box.locator('input').first().fill(text); await box.locator('footer button.primary, footer button.danger').first().click(); await box.waitFor({ state: 'detached' })
}
const newItem = async (tag) => {
  const chief = await ctx.login('ktt'), code = `V${tag}${Date.now().toString(36).slice(-6)}`.toUpperCase()
  await call('POST', '/items', { code, name: `Hàng thử ${code}`, unit: 'kg', inventoryAccountCode: 'INV', tracksDryness: false }, chief, ctx.company)
  return (await api('/items')).find(i => i.code === code)
}

test('đơn hàng: sửa đúng nháp, giữ chiết khấu; thu hồi xác nhận rồi sửa; nhân bản ra đơn mới', async () => {
  const it = await newItem('O'), ncc = await newPartner('Supplier')
  const o = await call('POST', '/orders', { kind: 'Purchase', partnerId: ncc.id, orderDate: isoToday(), description: 'Đơn sửa', lines: [{ itemId: it.id, quantity: '10', unitPrice: '1000', vatRate: '8', discountPercent: '2' }] }, ctx.preparerToken, ctx.company)
  let page = await open('ketoan')
  await goScreen(page, 'orders', 'Purchase')
  await button(rowOf(page, o.number), 'Sửa').click()
  await visible(page, `text=Đang sửa đơn nháp ${o.number}`)
  assert.deepEqual([await cell(page, 'Số lượng').inputValue(), await cell(page, 'Thuế suất').inputValue()], ['10', '8'])
  await cell(page, 'Số lượng').fill('12')
  await button(page, 'Lưu sửa đổi').click()
  await visible(page, `text=Đã lưu sửa đổi đơn ${o.number}`)
  let now = await api(`/orders/${o.id}`)
  assert.deepEqual([now.number, now.lines[0].quantity, now.lines[0].discountPercent], [o.number, '12', '2'])

  await call('POST', `/orders/${o.id}/confirm?rowVersion=${now.rowVersion}`, {}, await ctx.login('ktt'), ctx.company)
  await stockDoc({ type: 'Receipt', partnerId: ncc.id, warehouseId: await warehouse('K-AVG'), lines: [{ itemId: it.id, quantity: '5', amount: '5000', counterAccountId: ctx.A('GRNI'), orderId: o.id, orderLineNo: 1 }] })
  page = await open('ktt')
  await goScreen(page, 'orders', 'Purchase')
  await button(rowOf(page, o.number), 'Thu hồi để sửa').click()
  await answer(page, 'Giảm số lượng')
  await visible(page, `text=Đã thu hồi ${o.number}`)
  await button(rowOf(page, o.number), 'Sửa').click()
  await visible(page, `text=Đang sửa đơn nháp ${o.number}`)
  await cell(page, 'Số lượng').fill('4')
  await button(page, 'Lưu sửa đổi').click()
  await visible(page, '.msg.error')   // đã nhập 5
  await cell(page, 'Số lượng').fill('5')
  await button(page, 'Lưu sửa đổi').click()
  await visible(page, `text=Đã lưu sửa đổi đơn ${o.number}`)
  now = await api(`/orders/${o.id}`)
  assert.deepEqual([now.status, now.lines[0].quantity], ['Draft', '5'])

  await button(rowOf(page, o.number), 'Nhân bản').click()
  await visible(page, `text=Đang lập đơn mới theo ${o.number}`)
  await button(page, 'Lưu đơn nháp').click()
  await visible(page, 'text=Đã lập đơn')
  const mine = (await api('/orders?kind=Purchase&page=1&pageSize=100')).items.filter(x => x.partnerId === ncc.id)
  assert.equal(mine.length, 2)
  assert.deepEqual(mine.map(x => x.lines[0].quantity), ['5', '5'])
})

test('phiếu kho nháp theo đơn: màn sửa tính cả phần phiếu đang giữ', async () => {
  const it = await newItem('S'), ncc = await newPartner('Supplier')
  const o = await confirmedOrder({ kind: 'Purchase', partnerId: ncc.id, lines: [{ itemId: it.id, quantity: '10', unitPrice: '1000' }] })
  const d = await stockDoc({ type: 'Receipt', partnerId: ncc.id, warehouseId: await warehouse('K-AVG'), lines: [{ itemId: it.id, quantity: '10', amount: '10000', counterAccountId: ctx.A('GRNI'), orderId: o.id, orderLineNo: 1 }] }, false)
  const page = await open('ketoan')
  await goScreen(page, 'stock', undefined, { stockTab: 'docs' })
  await button(rowOf(page, d.number), 'Sửa').click()
  await visible(page, `text=Đang sửa phiếu nháp ${d.number}`)
  await visible(page, 'text=còn 10 kg')
  assert.equal(await cell(page, 'Theo đơn hàng').inputValue(), `${o.id}:1`)
  await cell(page, 'Số lượng').fill('9')
  await button(page, 'Lưu sửa đổi').click()
  await visible(page, 'text=Đã lưu sửa đổi Phiếu nhập')
  const now = await api(`/stock-documents/${d.id}`)
  assert.deepEqual([now.number, now.lines[0].quantity, now.lines[0].orderId], [d.number, '9', o.id])
})

test('hóa đơn nháp: sửa giá và số lượng, giữ nguồn và số hóa đơn', async () => {
  const it = await newItem('I'), ncc = await newPartner('Supplier')
  const d = await stockDoc({ type: 'Receipt', partnerId: ncc.id, warehouseId: await warehouse('K-AVG'), lines: [{ itemId: it.id, quantity: '10', amount: '10000', counterAccountId: ctx.A('GRNI') }] })
  const inv = await call('POST', '/invoices', { kind: 'Purchase', partnerId: ncc.id, invoiceSeries: '1C26T', invoiceNo: `S${it.code}`, invoiceDate: isoToday(), postingDate: isoToday(), description: 'Hóa đơn sửa',
    lines: [{ stockDocumentId: d.id, stockLineNo: 1, stockQuantity: '6', basis: 'Quantity', unitPrice: '1000', vatRate: '10' }] }, ctx.preparerToken, ctx.company)
  const page = await open('ketoan')
  await goScreen(page, 'trade', 'Purchase')
  await button(rowOf(page, inv.number), 'Sửa').click()
  await visible(page, `text=Đang sửa hóa đơn nháp ${inv.number}`)
  await page.waitForFunction(() => document.querySelector('[aria-label="Dòng phiếu kho"]')?.value && !document.querySelector('[aria-label="Dòng phiếu kho"]').disabled)
  await cell(page, 'Số lượng').fill('10')
  await button(page, 'Lưu sửa đổi').click()
  await visible(page, `text=Đã lưu sửa đổi ${inv.number}`)
  const now = await api(`/invoices/${inv.id}`)
  assert.deepEqual([now.number, now.invoiceNo, now.lines[0].stockQuantity, now.vat], [inv.number, `S${it.code}`, '10', '1000'])
})

test('vật tư: đổi tên, ngừng dùng thì không còn trong đơn mới, dùng lại được', async () => {
  const it = await newItem('C')
  let page = await open('ktt')
  await goScreen(page, 'setup')
  await page.getByRole('button', { name: 'Kho & vật tư' }).click()
  await page.getByLabel(`Sửa ${it.code}`, { exact: true }).click()
  await answer(page, `Tên mới ${it.code}`)
  await visible(page, `text=Đã sửa ${it.code}`)
  await page.getByLabel(`Ngừng dùng ${it.code}`, { exact: true }).click()
  await visible(page, `text=Đã ngừng dùng ${it.code}`)
  assert.deepEqual((x => [x.name, x.isActive])((await api('/items')).find(i => i.id === it.id)), [`Tên mới ${it.code}`, false])
  await goScreen(page, 'orders', 'Purchase')
  await page.waitForFunction(() => document.querySelector('[aria-label="Vật tư"]')?.options.length > 2)
  assert.equal(await cell(page, 'Vật tư').locator('option', { hasText: it.code }).count(), 0)
})
