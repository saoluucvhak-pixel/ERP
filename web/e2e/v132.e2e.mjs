// V13.2, điểm 1, 3 và 4: chốt trọn bộ theo đúng số đã xem; hóa đơn mua từng phần; phiếu nhập nháp còn dòng chưa có hóa đơn phải xác nhận.
import test from 'node:test'
import assert from 'node:assert/strict'
import { call, ctx, goScreen, isoToday, labelled, newPartner, open, postedJournal, stockDoc, visible, warehouse } from './lib.mjs'

test('V13.2 BC04: chốt bộ chỉ mở sau khi xem; sổ đổi giữa chừng thì cả bộ bị từ chối và phải xem lại', async () => {
  const chief = await ctx.login('ktt')
  const def = code => call('POST', '/report-definitions', { code, name: `Mẫu ${code}`, category: 'Kiểm thử', legalReference: null, lines: [{ code: '10', name: 'Doanh thu', formula: 'MOV_C(REV)', indent: 0, bold: false, note: null }], checks: [], columns: null }, chief, ctx.company)
  await def('E2EBO1'); await def('E2EBO2')
  const saved = async () => (await call('GET', '/report-runs/snapshots', null, chief, ctx.company)).filter(s => s.definitionCode.startsWith('E2EBO')).length
  const page = await open('ktt')
  await goScreen(page, 'reports')
  await page.getByRole('button', { name: 'Chốt trọn bộ…' }).click()
  for (const code of ['E2EBO1', 'E2EBO2']) await page.locator('label', { hasText: code, has: page.locator('input[type=checkbox]') }).locator('input').check()
  await labelled(page, 'Ghi chú của bộ').locator('input').fill('Bộ thử')
  const view = page.getByRole('button', { name: 'Xem trọn bộ' }), snap = page.getByRole('button', { name: 'Chốt 2 báo cáo' })
  assert.equal(await snap.isDisabled(), true, 'chưa xem thì chưa chốt được')
  await view.click(); await visible(page, 'summary:has-text("E2EBO2")')
  await postedJournal('Doanh thu ghi ở máy khác', [{ accountId: ctx.A('CASH'), side: 'D', amount: '1000' }, { accountId: ctx.A('REV'), side: 'C', amount: '1000' }])
  await snap.click()
  await visible(page, 'text=đã khác kết quả đang xem')
  assert.equal(await saved(), 0)
  assert.equal(await snap.isDisabled(), true, 'số cũ bị bỏ, phải xem lại')
  await view.click(); await visible(page, 'summary:has-text("E2EBO2")'); await snap.click()
  await visible(page, 'text=Đã chốt bộ')
  assert.equal(await saved(), 2)
})

test('V13.2 7.6 và LT03: lập hóa đơn mua một phần phiếu đã ghi sổ; phiếu nháp nhiều dòng phải xác nhận dòng còn lại', async () => {
  const ncc = await newPartner('Supplier'), wh = await warehouse('K-AVG'), chief = await ctx.login('ktt')
  const line = (quantity, amount) => ({ itemId: ctx.item('DAMSX'), quantity, amount, counterAccountId: ctx.A('GRNI') })
  const posted = await stockDoc({ type: 'Receipt', partnerId: ncc.id, warehouseId: wh, lines: [line('6', '600000')] })
  const page = await open('ketoan')
  await goScreen(page, 'trade', 'Purchase')
  const source = page.locator('[aria-label="Dòng phiếu kho"]').first()
  const option = source.locator('option', { hasText: posted.number })
  await option.waitFor({ state: 'attached' }); await source.selectOption(await option.getAttribute('value'))
  const qty = page.locator('[aria-label="Số lượng"]').first()
  assert.equal(await qty.isDisabled(), false, 'phiếu đã ghi sổ thì sửa được số lượng')
  await qty.fill('5'); await page.locator('[aria-label="Đơn giá"]').first().fill('100000')
  await labelled(page, 'Ký hiệu HĐ').locator('input').fill('E2E'); await labelled(page, 'Số HĐ').locator('input').fill(`V1${ncc.code}`)
  await page.getByRole('button', { name: 'Lưu hóa đơn nháp' }).click(); await visible(page, 'text=Đã lập')
  const left = async doc => (await call('GET', `/invoices/sources?kind=Purchase&asOf=${isoToday()}`, null, chief, ctx.company)).filter(s => s.stockDocumentId === doc.id).map(s => `${s.lineNo}:${s.remainingQuantity}`).join(' ')
  assert.equal(await left(posted), '1:1')

  const draft = await stockDoc({ type: 'Receipt', partnerId: ncc.id, warehouseId: wh, lines: [line('6', '0'), line('4', '0')] }, false)
  const inv = await call('POST', '/invoices', { kind: 'Purchase', partnerId: ncc.id, invoiceSeries: 'E2E', invoiceNo: `V2${ncc.code}`, invoiceDate: isoToday(), postingDate: isoToday(), dueDate: null, currency: null, exchangeRate: null, description: 'Hóa đơn dòng 1',
    lines: [{ stockDocumentId: draft.id, stockLineNo: 1, unitPrice: '100000', vatRate: '8' }] }, ctx.preparerToken, ctx.company)
  const boss = await open('ktt')
  await goScreen(boss, 'trade', 'Purchase')
  const row = boss.locator('tr', { hasText: inv.number }), box = boss.getByRole('dialog', { name: /còn dòng chưa có hóa đơn/ })
  await row.getByRole('button', { name: 'Ghi sổ' }).click(); await box.waitFor()
  assert.match(await box.innerText(), /dòng 2 \(DAMSX\): 4 chưa có hóa đơn, vào kho với giá trị 0/)
  await boss.keyboard.press('Escape'); await visible(boss, 'text=Đã hủy ghi sổ')
  assert.equal((await call('GET', `/invoices/${inv.id}`, null, chief, ctx.company)).status, 'Draft')
  await row.getByRole('button', { name: 'Ghi sổ' }).click(); await box.getByRole('button', { name: 'Ghi sổ cả phiếu' }).click()
  await visible(boss, `text=Đã ghi sổ ${inv.number}`)
  assert.equal(await left(draft), '2:4')
})
