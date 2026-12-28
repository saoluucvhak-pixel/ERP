// Mỗi màn nhập liệu có bảng chứng từ đã lập của chính nó: chứng từ mới nhất ở đầu, tìm được, bấm vào thì xem định khoản tại chỗ mà không mất phần đang nhập.
import assert from 'node:assert/strict'
import { mkdirSync } from 'node:fs'
import path from 'node:path'
import { test } from 'node:test'
import { call, ctx, goScreen, isoToday, newPartner, open, postedInvoice, postVoucher, stockIn, visible, warehouse } from './lib.mjs'

const post = (url, body) => call('POST', url, body, ctx.preparerToken, ctx.company)
const shot = async (page, name) => { if (process.env.E2E_OUT) { mkdirSync(process.env.E2E_OUT, { recursive: true }); await page.screenshot({ path: path.join(process.env.E2E_OUT, `${name}.png`) }) } }
const table = (page, title) => page.locator(`section[aria-label="${title}"]`)

test('Thu, chi: bảng phiếu cũ hiện ngay, tìm được, xem định khoản mà vẫn giữ phần đang nhập', { timeout: 120_000 }, async () => {
  const mark = `Rut tien ${Date.now()}`
  const v = await post('/documents', { documentType: 'CP', businessEvent: 'EXPENSE', voucherDate: isoToday(), postingDate: isoToday(), description: mark, partnerId: null, mainAccountId: ctx.A('CASH'), lines: [{ amount: '1230000', counterAccountId: ctx.A('EXP') }] })
  const page = await open('ketoan'); await goScreen(page, 'cash')
  const past = table(page, 'Phiếu thu, chi đã lập'); await past.waitFor()
  await past.locator('tbody tr').first().waitFor()
  await page.locator('.form-grid input, .form-row input').first().waitFor()
  const note = page.locator('label', { hasText: /^Diễn giải/ }).locator('input').first(); await note.fill('Đang nhập dở')
  await past.getByRole('searchbox').fill(mark)
  const row = past.locator('tbody tr', { hasText: v.number }); await row.waitFor()
  await row.click()
  await past.locator('tfoot', { hasText: '1.230.000' }).waitFor()
  assert.equal(await note.inputValue(), 'Đang nhập dở')
  await past.scrollIntoViewIfNeeded(); await shot(page, 'phieu-cu-thu-chi')
  await past.getByLabel('Lọc theo loại').selectOption('BR')
  await visible(page, 'text=Không có chứng từ trong khoảng ngày đã chọn')
  await page.close()
})

test('Thu, chi ngoại tệ và bù trừ công nợ: chứng từ cũ nằm ở đúng màn đã lập', { timeout: 120_000 }, async () => {
  const both = await newPartner('Customer, Supplier')
  const sale = (extra, price) => postedInvoice({ kind: 'Sales', partnerId: both.id, invoiceNo: `${both.code}${extra.currency ?? ''}`, invoiceSeries: 'E2E', invoiceDate: isoToday(), postingDate: isoToday(), dueDate: isoToday(), description: 'Bán thử', ...extra,
    lines: [{ quantity: '1', unitPrice: price, accountId: ctx.A('REV'), description: 'Dịch vụ thử', vatRate: '0' }] })
  await sale({ currency: 'USD', exchangeRate: '25000' }, '100')
  const items = account => call('GET', `/settlement/open-items?accountId=${ctx.A(account)}&partnerId=${both.id}&asOf=${isoToday()}`, null, ctx.preparerToken, ctx.company)
  const fx = await post('/fx/payments', { date: isoToday(), cashAccountId: ctx.A('BANKUSD'), paymentRate: '25200', description: `Thu USD ${both.code}`, items: [{ journalLineId: (await items('AR'))[0].journalLineId, foreignAmount: '40', applyDiscount: false }] })
  await postVoucher((await post('/vouchers', { voucherType: 'GJ', voucherDate: isoToday(), postingDate: isoToday(), description: 'Phải thu, phải trả thử', lines: [
    { accountId: ctx.A('AR'), side: 'D', amount: '500000', partnerId: both.id }, { accountId: ctx.A('AP'), side: 'C', amount: '500000', partnerId: both.id }] })).id)
  const pick = async account => [{ journalLineId: (await items(account)).find(i => !i.foreignCurrency).journalLineId, amount: '500000' }]
  const offset = await post('/settlement/offset', { date: isoToday(), partnerId: both.id, receivables: await pick('AR'), payables: await pick('AP'), evidence: 'BB 01' })
  const page = await open('ketoan')
  await goScreen(page, 'fx')
  const paid = table(page, 'Chứng từ thu, chi ngoại tệ đã lập')
  await paid.locator('tbody tr', { hasText: fx.number }).waitFor(); assert.equal(await paid.locator('tbody tr', { hasText: offset.number }).count(), 0)
  await paid.scrollIntoViewIfNeeded(); await shot(page, 'phieu-cu-ngoai-te')
  await goScreen(page, 'arap')
  await page.click('button:has-text("Chứng từ bù trừ đã lập")')
  const cleared = table(page, 'Chứng từ bù trừ công nợ đã lập')
  await cleared.locator('tbody tr', { hasText: offset.number }).waitFor(); assert.equal(await cleared.locator('tbody tr', { hasText: fx.number }).count(), 0)
  await cleared.locator('tbody tr', { hasText: offset.number }).click()
  await cleared.getByRole('button', { name: `Mở ${offset.number} ở màn Chứng từ` }).click()
  await visible(page, `.panel strong:has-text("${offset.number}")`)
  await goScreen(page, 'paydiscount', 'Sales'); await table(page, 'Chứng từ chiết khấu thanh toán đã lập').waitFor()
  await page.close()
})

test('Kiểm kê kho: thấy phiếu của các lần kiểm kê trước, không lẫn phiếu kho thường', { timeout: 120_000 }, async () => {
  const wh = await warehouse('K-AVG')
  const itemId = (await call('GET', '/items', null, ctx.preparerToken, ctx.company)).find(i => !i.isService && !i.tracksDryness).id
  const normal = await stockIn(itemId, '5', '500000')
  const book = (await call('GET', `/stock/quantities?asOf=${isoToday()}&warehouseId=${wh}`, null, ctx.preparerToken, ctx.company)).find(q => q.itemId === itemId).closingQty
  const sheet = await post('/inventory-counts', { warehouseId: wh, countDate: isoToday(), members: [{ name: 'Nguyễn Văn A' }, { name: 'Trần Thị B' }], lines: [{ itemId, countedQuantity: String(Number(book) + 1), damagedQuantity: '0', surplusValue: '100000' }] })
  const frozen = await call('POST', `/inventory-counts/${sheet.id}/confirm?rowVersion=${sheet.rowVersion}`, {}, await ctx.login('ktt'), ctx.company)
  const [count] = await post(`/inventory-counts/${sheet.id}/adjust?rowVersion=${frozen.rowVersion}`, { surplusAccountId: ctx.A('EXP') })
  const page = await open('ketoan'); await goScreen(page, 'stock'); await page.locator('.toolbar button', { hasText: /^Kiểm kê$/ }).click()
  const past = table(page, 'Phiếu kiểm kê đã lập')
  await past.locator('tbody tr', { hasText: count.number }).click()
  await past.locator('.panel strong', { hasText: count.number }).waitFor()
  assert.equal(await past.locator('tbody tr', { hasText: normal.number }).count(), 0)
  await shot(page, 'phieu-cu-kiem-ke')
  await page.close()
})
