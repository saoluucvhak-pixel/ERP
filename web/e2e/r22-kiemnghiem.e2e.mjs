// ERP 22 (rà soát 01/01/2027), kiểm nghiệm hàng mua: lỗi tải, ô để trống không được gửi lines=[] (máy chủ cũ hiểu là đạt 100%);
// gửi đủ từng dòng kèm phiên bản phiếu đã xem; phiếu đổi sau khi mở biên bản thì bị từ chối, tải lại giữ số của dòng còn nguyên. Số liệu là số thử.
import test from 'node:test'
import assert from 'node:assert/strict'
import { call, ctx, goScreen, newPartner, open, stockDoc, visible, warehouse } from './lib.mjs'

const sent = (page, pattern) => page.waitForRequest(r => r.method() === 'POST' && pattern.test(r.url())).then(r => r.postDataJSON())

test('R22 P0 kiểm nghiệm: tải lỗi thì không lưu được; ô trống chặn lưu; 80 gửi đúng kèm phiên bản; phiếu đổi thì tải lại rồi mới lưu', { timeout: 180_000 }, async () => {
  const chief = await ctx.login('ktt')
  const as = (m, p, b, t = ctx.preparerToken) => call(m, p, b, t, ctx.company)
  const code = `R22QC${Date.now().toString(36).toUpperCase()}`
  const item = await as('POST', '/items', { code, name: `Phụ gia R22 ${code}`, unit: 'kg', inventoryAccountCode: 'INV' }, chief)
  await as('POST', `/items/${item.id}/requires-qc`, { requires: true }, chief)
  const supplier = await newPartner(['Supplier'])
  const wh = await warehouse('K-AVG')
  const receipt = qty => stockDoc({ type: 'Receipt', warehouseId: wh, partnerId: supplier.id, description: `R22 kiểm nghiệm ${code}`, lines: [{ itemId: item.id, quantity: qty, amount: '5000000', counterAccountId: ctx.A('GRNI') }] }, false)
  const first = await receipt('100'), second = await receipt('100')

  const page = await open('ketoan')
  let posts = 0
  page.on('request', r => { if (r.method() === 'POST' && /\/api\/cycles\/procurement\/inspections$/.test(r.url())) posts++ })
  // Dòng phiếu tải lỗi (mất mạng): không hiện bảng rỗng, không lưu được, có nút Tải lại.
  await page.route(`**/api/stock-documents/${first.id}`, route => route.abort('internetdisconnected'))
  await goScreen(page, 'procurement')
  const rowOf = d => page.locator('[data-section=receipts] tr', { hasText: d.number })
  await rowOf(first).getByRole('button', { name: 'Lập biên bản' }).click()
  await page.getByLabel('Người / ban kiểm nghiệm').fill('Ban kiểm nghiệm R22')
  await visible(page, '[role=alert]:has-text("Không tải được dòng phiếu nhập")')
  const save = page.getByRole('button', { name: 'Lưu biên bản', exact: true })
  assert.ok(await save.isDisabled(), 'tải lỗi thì không lưu được')
  await page.unroute(`**/api/stock-documents/${first.id}`)
  await page.locator('[role=alert]').getByRole('button', { name: 'Tải lại', exact: true }).click()
  const qty = page.getByLabel('Số lượng đạt dòng 1')
  await qty.waitFor()
  // Ô trống (chưa kiểm nghiệm) không phải đạt toàn bộ.
  assert.equal(await qty.inputValue(), '', 'không điền sẵn số nhận')
  assert.ok(await save.isDisabled(), 'ô trống thì không lưu được')
  await visible(page, 'text=Dòng 1 chưa nhập số lượng đạt')
  assert.equal(posts, 0, 'chưa gửi gì')
  await qty.fill('80'); await qty.blur()
  const body = sent(page, /\/api\/cycles\/procurement\/inspections$/)
  await save.click()
  const b = await body
  assert.equal(b.stockDocumentRowVersion, first.rowVersion)
  assert.deepEqual(b.lines.map(l => [l.stockLineNo, l.acceptedQty, l.itemId, String(l.receivedQty)]), [[1, '80', item.id, '100']])
  await visible(page, 'text=Đã lập biên bản kiểm nghiệm')

  // Phiếu thứ hai bị sửa (100 → 90) sau khi mở biên bản: máy chủ từ chối, màn tải lại dòng phiếu mới, số cũ của dòng đã đổi bị bỏ.
  await rowOf(second).getByRole('button', { name: 'Lập biên bản' }).click()
  await page.getByLabel('Người / ban kiểm nghiệm').fill('Ban kiểm nghiệm R22')
  await page.getByRole('button', { name: 'Điền đạt toàn bộ' }).click()
  assert.equal(await qty.inputValue(), '100')
  await as('PUT', `/stock-documents/${second.id}?rowVersion=${second.rowVersion}`, { type: 'Receipt', warehouseId: wh, documentDate: second.documentDate, postingDate: second.postingDate, partnerId: supplier.id,
    description: `R22 kiểm nghiệm ${code}`, lines: [{ itemId: item.id, quantity: '90', amount: '4500000', counterAccountId: ctx.A('GRNI') }] })
  await save.click()
  await visible(page, 'text=đã thay đổi sau khi bạn mở biên bản')
  await page.locator('td', { hasText: /^90/ }).first().waitFor()
  assert.equal(await qty.inputValue(), '', 'số của dòng đã đổi phải nhập lại')
  await page.getByRole('button', { name: 'Điền đạt toàn bộ' }).click()
  const body2 = sent(page, /\/api\/cycles\/procurement\/inspections$/)
  await save.click()
  assert.deepEqual((await body2).lines.map(l => l.acceptedQty), ['90'])
  await visible(page, 'text=Đã lập biên bản kiểm nghiệm')
  const rows = await as('GET', '/cycles/procurement/receipts')
  assert.deepEqual(rows.filter(r => [first.id, second.id].includes(r.stockDocumentId)).map(r => r.inspection.lines[0].acceptedQty).map(String).sort(), ['80', '90'])
  await page.close()
})
