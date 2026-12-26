// V13.3: chỉ tiêu xuống Sổ chi tiết rồi quay lại; bộ báo cáo lẫn mẫu không chốt được; khung "Chưa có hóa đơn tại ngày"; thanh toán từng phần; lệnh sản xuất nhập nhiều đợt và trả vật tư.
import test from 'node:test'
import assert from 'node:assert/strict'
import { call, ctx, goScreen, isoToday, labelled, newPartner, open, postedInvoice, postedJournal, stockDoc, stockIn, visible, warehouse } from './lib.mjs'

const define = async (code, formula) => call('POST', '/report-definitions', { code, name: `Mẫu ${code}`, category: 'Kiểm thử', legalReference: null, lines: [{ code: '10', name: 'Tiền', formula, indent: 0, bold: false, note: null }], checks: [], columns: null }, await ctx.login('ktt'), ctx.company)

test('V13.2 điểm 10: chi tiết chỉ tiêu mở đúng Sổ chi tiết, quay lại thì báo cáo và chỉ tiêu còn mở', async () => {
  await postedJournal('Thu tiền cho báo cáo', [{ accountId: ctx.A('CASH'), side: 'D', amount: '1000' }, { accountId: ctx.A('REV'), side: 'C', amount: '1000' }])
  await define('E2EDRILL', 'BAL_D(CASH)')
  const page = await open('ktt')
  await goScreen(page, 'reports')
  const pick = labelled(page, 'Mẫu').locator('select')
  await pick.locator('option', { hasText: 'E2EDRILL' }).waitFor({ state: 'attached' })
  await pick.selectOption(await pick.locator('option', { hasText: 'E2EDRILL' }).getAttribute('value'))
  await page.getByRole('button', { name: 'Chạy', exact: true }).click()
  await page.locator('tbody tr', { hasText: 'Tiền' }).first().click()
  await page.getByRole('button', { name: 'Sổ chi tiết CASH' }).click()
  await visible(page, 'text=Số tồn đầu kỳ')
  assert.equal(await labelled(page, 'Từ ngày').locator('input').inputValue(), `${isoToday().slice(0, 4)}-01-01`)
  await goScreen(page, 'reports')
  await visible(page, 'h3:has-text("Chi tiết chỉ tiêu 10")')
})

test('V13.3 khung chưa có hóa đơn tại ngày; chấp nhận thanh toán một phần rồi lập lệnh đúng số đó', async () => {
  const ncc = await newPartner('Supplier'), wh = await warehouse('K-AVG')
  const doc = await stockDoc({ type: 'Receipt', partnerId: ncc.id, warehouseId: wh, lines: [{ itemId: ctx.item('DAMSX'), quantity: '10', amount: '1000000', counterAccountId: ctx.A('GRNI') }] })
  const page = await open('ktt')
  await goScreen(page, 'trade', 'Purchase')
  await page.getByText('Hàng về chưa có hóa đơn tại một ngày').click()
  const row = page.locator('details tbody tr', { hasText: doc.number }); await row.waitFor()
  assert.match(await row.innerText(), /1\.000\.000/)

  const inv = await postedInvoice({ kind: 'Purchase', partnerId: ncc.id, invoiceSeries: 'E2E', invoiceNo: `P${ncc.code}`, invoiceDate: isoToday(), postingDate: isoToday(), dueDate: null, currency: null, exchangeRate: null, description: 'Mua dăm',
    lines: [{ stockDocumentId: doc.id, stockLineNo: 1, unitPrice: '100000', vatRate: '0' }] })
  assert.ok(inv)
  await goScreen(page, 'procurement', 'Purchase')
  const due = page.locator('.panel tbody tr', { hasText: `E2E/P${ncc.code}` }).first()
  await due.getByRole('button', { name: 'Chấp nhận thanh toán' }).click()
  const box = page.getByRole('dialog'), amount = box.locator('input').first()
  await amount.fill('1.500.000')
  assert.equal(await box.getByRole('button', { name: 'Chấp nhận' }).isDisabled(), true, 'không chấp nhận vượt số còn nợ')
  await amount.fill('400.000'); await box.getByRole('button', { name: 'Chấp nhận' }).click()
  await visible(page, 'text=Đã chấp nhận thanh toán')
  const inbox = page.locator('.panel', { hasText: 'Hộp thư chu trình thanh toán' }).locator('tbody tr', { hasText: `E2E/P${ncc.code}` })
  await inbox.waitFor(); assert.match(await inbox.innerText(), /400\.000/)
})

test('V13.3 6.7: lệnh sản xuất nhập thành phẩm một đợt và trả vật tư thừa từ màn lệnh', async () => {
  const gokeo = ctx.item('GOKEO'), damsx = ctx.item('DAMSX'), today = isoToday()
  await stockIn(gokeo, '100', '60000000')
  await call('PUT', `/production/boms/${damsx}`, { lines: [{ rawItemId: gokeo, quantityPerUnit: '1', scrapRate: '0' }], note: 'E2E' }, ctx.preparerToken, ctx.company)
  const chief = await ctx.login('ktt')
  const obj = (await call('GET', '/production/cost-objects', null, chief, ctx.company)).find(o => o.code === 'SX-DAM')
  const order = await call('POST', '/production/orders', { itemId: damsx, costObjectId: obj.id, warehouseId: await warehouse('K-AVG'), plannedQuantity: '50', plannedStart: today, note: 'E2E nhiều đợt' }, ctx.preparerToken, ctx.company)
  await call('POST', `/production/orders/${order.id}/release`, null, chief, ctx.company)
  const issue = await call('POST', `/production/orders/${order.id}/issues`, { date: today, lines: null }, ctx.preparerToken, ctx.company)
  const { rowVersion } = await call('GET', `/stock-documents/${issue.id}`, null, chief, ctx.company)
  await call('POST', `/stock-documents/${issue.id}/post?rowVersion=${rowVersion}`, null, chief, ctx.company)

  const page = await open('ketoan')
  await goScreen(page, 'production', undefined, { open: { type: 'productionOrder', id: order.id } })
  await labelled(page, 'Thành phẩm nhập đợt này').locator('input').fill('20')
  await page.getByRole('button', { name: 'Nhập thành phẩm một đợt' }).click()
  await visible(page, 'text=Đã lập phiếu nhập thành phẩm')
  await page.getByText('Trả nguyên vật liệu thừa về kho').click()
  await page.getByLabel('Trả lại GOKEO').fill('5')
  await page.getByRole('button', { name: 'Lập phiếu trả nguyên vật liệu' }).click()
  await visible(page, 'text=Đã lập phiếu trả nguyên vật liệu')
  const docs = await call('GET', `/production/orders/${order.id}/issues`, null, chief, ctx.company)
  assert.deepEqual(docs.map(d => d.kind).sort(), ['MaterialIssue', 'MaterialReturn', 'Output'])
})
