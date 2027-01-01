// ERP 22 (chị duyệt 01/01/2027), hậu kiểm sau ghi sổ: phiếu bắt buộc kiểm nghiệm đã ghi sổ thì không hủy được biên bản lúc ghi;
// lập biên bản hậu kiểm riêng trên màn Cung ứng, người khác duyệt, số dư kho không đổi. Số liệu là số thử.
import test from 'node:test'
import assert from 'node:assert/strict'
import { call, ctx, goScreen, newPartner, open, stockDoc, visible, warehouse } from './lib.mjs'

const sent = (page, pattern) => page.waitForRequest(r => r.method() === 'POST' && pattern.test(r.url())).then(r => r.postDataJSON())

test('R22 hậu kiểm: biên bản lúc ghi sổ giữ nguyên; hậu kiểm lập trên màn, người khác duyệt, số dư không đổi', { timeout: 180_000 }, async () => {
  const chief = await ctx.login('ktt')
  const as = (m, p, b, t = ctx.preparerToken) => call(m, p, b, t, ctx.company)
  const code = `R22HK${Date.now().toString(36).toUpperCase()}`
  const item = await as('POST', '/items', { code, name: `Phụ gia hậu kiểm ${code}`, unit: 'kg', inventoryAccountCode: 'INV' }, chief)
  await as('POST', `/items/${item.id}/requires-qc`, { requires: true }, chief)
  const supplier = await newPartner('Supplier')
  const wh = await warehouse('K-AVG')
  const doc = await stockDoc({ type: 'Receipt', warehouseId: wh, partnerId: supplier.id, description: `R22 hậu kiểm ${code}`, lines: [{ itemId: item.id, quantity: '100', amount: '5000000', counterAccountId: ctx.A('GRNI') }] }, false)
  const bb = await as('POST', '/cycles/procurement/inspections', { stockDocumentId: doc.id, inspectionDate: doc.documentDate, inspector: 'Ban kiểm nghiệm', lines: [{ stockLineNo: 1, acceptedQty: '100', itemId: item.id, receivedQty: '100' }], stockDocumentRowVersion: doc.rowVersion })
  const fresh = await as('GET', `/stock-documents/${doc.id}`)
  await as('POST', `/stock-documents/${doc.id}/post?rowVersion=${fresh.rowVersion}`, {}, chief)
  const onHand = async () => (await as('GET', `/stock/availability?itemId=${item.id}&warehouseId=${wh}`, null, chief))

  // Biên bản lúc ghi sổ là căn cứ: hủy bị chặn.
  await assert.rejects(as('POST', `/cycles/procurement/inspections/${bb.id}/cancel`, { reason: 'Kiểm lại' }), /hậu kiểm/)
  const before = await onHand()

  const page = await open('ketoan')
  await goScreen(page, 'procurement')
  const row = page.locator('[data-section=receipts] tr', { hasText: doc.number })
  await row.getByRole('button', { name: 'Hậu kiểm' }).click()
  await visible(page, `text=Biên bản hậu kiểm cho ${doc.number}`)
  await page.getByLabel('Người / ban kiểm nghiệm').fill('Ban hậu kiểm R22')
  const qty = page.getByLabel('Số lượng đạt dòng 1')
  await qty.waitFor()
  assert.equal(await qty.inputValue(), '', 'không điền sẵn số')
  const save = page.getByRole('button', { name: 'Lưu hậu kiểm', exact: true })
  assert.ok(await save.isDisabled(), 'ô trống thì không lưu được')
  await qty.fill('70'); await qty.blur()
  const body = sent(page, /\/api\/cycles\/procurement\/reinspections$/)
  await save.click()
  const b = await body
  assert.equal(b.inspectionId, bb.id)
  assert.deepEqual(b.lines.map(l => [l.stockLineNo, l.acceptedQty, l.itemId, String(l.receivedQty)]), [[1, '70', item.id, '100']])
  await visible(page, 'text=chờ người khác duyệt')
  const panel = page.locator('[data-panel=reinspections] tr', { hasText: doc.number })
  await panel.locator('text=Chờ duyệt').waitFor()
  await panel.locator('text=thêm 30 không đạt').waitFor()

  // Người lập không tự duyệt; kế toán trưởng duyệt. Duyệt không đổi tồn kho, biên bản lúc ghi vẫn còn.
  const [r] = (await as('GET', `/cycles/procurement/reinspections?stockDocumentId=${doc.id}`))
  await assert.rejects(as('POST', `/cycles/procurement/reinspections/${r.id}/approve?rowVersion=${r.rowVersion}`, { note: null }), / → 4\d\d /)
  await as('POST', `/cycles/procurement/reinspections/${r.id}/approve?rowVersion=${r.rowVersion}`, { note: 'Đã xem' }, chief)
  assert.deepEqual(await onHand(), before, 'số dư không đổi')
  const rec = (await as('GET', '/cycles/procurement/receipts')).find(x => x.stockDocumentId === doc.id)
  assert.equal(rec.inspection.id, bb.id)
  assert.equal(String(rec.inspection.lines[0].acceptedQty), '100')
  await page.locator('[data-panel=reinspections]').getByRole('button', { name: 'Tải lại', exact: true }).click()
  await panel.locator('text=Đã duyệt').waitFor()
  await page.close()
})
