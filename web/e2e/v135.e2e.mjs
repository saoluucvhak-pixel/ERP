// V13.5 mục 17 và UX06: sửa nháp, nhân bản, thu hồi xác nhận, ngừng dùng danh mục, đi bằng nút trên giao diện.
import test from 'node:test'
import assert from 'node:assert/strict'
import { call, chooseItem, confirmedOrder, ctx, goScreen, isoToday, labelled, newPartner, open, stockDoc, visible, warehouse } from './lib.mjs'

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
  await button(page, 'Vẫn lưu').click()   // giống hệt đơn gốc nên được nhắc nghi trùng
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
  await chooseItem(page, cell(page, 'Vật tư'), 'DAMSX')   // danh mục đã tải xong
  await cell(page, 'Vật tư').fill(it.code)
  await visible(page, 'text=Không có mục nào khớp')
})

const journal = async (text, amount = '1234', date = isoToday()) => call('POST', '/vouchers', { voucherType: 'GJ', voucherDate: date, postingDate: date, description: text,
  lines: [{ accountId: ctx.A('CASH'), side: 'D', amount }, { accountId: ctx.A('RETAINED'), side: 'C', amount }] }, ctx.preparerToken, ctx.company)
const askBox = page => page.locator('.modal')

test('chứng từ: thu hồi khi chờ duyệt, tìm không dấu, chọn cả kết quả lọc và xem trước trước khi chạy loạt', async () => {
  const tag = `Lô thử ${Date.now().toString(36)}`, made = []
  for (let i = 0; i < 4; i++) made.push(await journal(`${tag} chi phí số ${i}`, String(2000 + i)))
  await call('POST', `/vouchers/${made[3].id}/submit?rowVersion=${made[3].rowVersion}`, {}, ctx.preparerToken, ctx.company)
  const page = await open('ketoan')
  await goScreen(page, 'vouchers')
  await page.locator('input[type=search]').fill(tag.toLowerCase().replace('lô thử', 'lo thu') + ' chi phi')
  await page.waitForFunction(() => document.querySelectorAll('.scroll table.grid tbody tr').length === 4)   // chờ bộ lọc áp xong
  assert.equal(await page.locator('table.grid tbody tr', { hasText: tag }).count(), 4)

  await rowOf(page, made[3].number).click()
  await button(page, 'Thu hồi').click()
  await answer(page, 'Sai số tiền')
  await visible(page, 'text=Đã thu hồi về nháp')
  assert.equal((await api(`/vouchers/${made[3].id}`)).status, 'Draft')

  await page.getByRole('checkbox', { name: /tất cả|trang/i }).first().check()
  await rowOf(page, made[0].number).getByRole('checkbox').uncheck()
  await button(page, 'Gửi duyệt (3)').click()
  assert.match(await askBox(page).innerText(), /Đã chọn 3, thực hiện 3, tổng 6\.006/)
  await button(askBox(page), 'Bỏ qua').click()
  assert.equal((await api(`/vouchers/${made[1].id}`)).status, 'Draft')   // bỏ qua thì không có gì chạy
  await button(page, 'Gửi duyệt (3)').click()
  await button(askBox(page), 'Làm').click()
  await rowOf(page, made[1].number).locator('text=Chờ duyệt').first().waitFor()
  const now = await Promise.all(made.map(m => api(`/vouchers/${m.id}`)))
  assert.deepEqual(now.map(v => v.status), ['Draft', 'Submitted', 'Submitted', 'Submitted'])
})

test('chứng từ mới: đi bằng Enter, dán từ Excel, hoàn tác, lưu và thêm mới, nhắc nghi trùng', async () => {
  const text = `Dán thử ${Date.now().toString(36)}`
  const page = await open('ketoan')
  await goScreen(page, 'vouchers')
  await page.getByRole('button', { name: /Chứng từ mới|Thêm chứng từ/ }).first().click()
  const desc = labelled(page, 'Diễn giải').locator('input')
  await desc.fill(text)
  await desc.press('Enter')
  assert.equal(await page.evaluate(() => document.activeElement.getAttribute('aria-label')), 'Nợ/Có')
  await page.keyboard.press('Shift+Enter')
  assert.equal(await page.evaluate(() => document.activeElement.value), text)

  const paste = async body => { await button(page, 'Dán từ Excel').click(); await page.getByLabel('Bảng dán từ Excel').fill(body) }
  await paste('Nợ\tEXP\t1.500\nCó\tKHONGCO\t1.500')
  await visible(page, 'text=1 dòng có ô sai (dòng 2)')
  assert.ok(await page.getByRole('button', { name: 'Thêm 2 dòng' }).isDisabled())
  await page.getByLabel('Bảng dán từ Excel').fill('Nợ\tEXP\t1.500\nCó\tCASH\t1.500')
  await button(page, 'Thêm 2 dòng').click()
  await visible(page, 'text=Cân bằng')
  assert.equal(await cell(page, 'Số tiền').count(), 1)
  assert.equal(await page.getByLabel('Số tiền', { exact: true }).count(), 2)
  await button(page, 'Hoàn tác dán 2 dòng').click()
  assert.equal(await page.getByLabel('Số tiền', { exact: true }).first().inputValue(), '')
  await paste('Nợ\tEXP\t1.500\nCó\tCASH\t1.500')
  await button(page, 'Thêm 2 dòng').click()
  await button(page, 'Lưu và thêm mới').click()
  await visible(page, 'text=Nhập tiếp chứng từ mới')
  assert.equal(await desc.inputValue(), '')

  await desc.fill(text)
  await paste('Nợ\tEXP\t1.500\nCó\tCASH\t1.500')
  await button(page, 'Thêm 2 dòng').click()
  await button(page, 'Lưu nháp').click()
  await visible(page, 'text=Có thể đã nhập chứng từ này')
  await button(askBox(page), 'Xem lại').click()
  const found = await api(`/vouchers?text=${encodeURIComponent(text)}`)
  assert.equal(found.total, 1)   // xem lại thì chưa lưu bản thứ hai
})

test('bộ lọc: lưu, xóa lọc rồi mở lại đúng điều kiện', async () => {
  const page = await open('ketoan')
  await goScreen(page, 'vouchers')
  await page.locator('input[type=search]').fill('tien thue kho')
  await button(page, 'Lưu bộ lọc').click()
  await answer(page, 'Tiền thuê kho')
  await page.locator('input[type=search]').fill('')
  await page.getByLabel('Bộ lọc đã lưu').selectOption({ label: 'Tiền thuê kho' })
  assert.equal(await page.locator('input[type=search]').inputValue(), 'tien thue kho')
})
