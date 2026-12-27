// Hóa đơn ngoại tệ mà khách đã ứng trước: lúc ghi sổ phần mềm hỏi khoản ứng nào thuộc hóa đơn, điền sẵn khoản cũ nhất; phần đã ứng ghi theo tỷ giá ngày ứng.
import assert from 'node:assert/strict'
import { mkdirSync } from 'node:fs'
import path from 'node:path'
import { test } from 'node:test'
import { call, ctx, goScreen, isoToday, newPartner, open, postedJournal } from './lib.mjs'

const get = url => call('GET', url, null, ctx.preparerToken, ctx.company)

test('Ghi sổ hóa đơn USD có ứng trước: chọn khoản ứng rồi doanh thu theo hai tỷ giá', { timeout: 120_000 }, async () => {
  const kh = await newPartner('Customer')
  await postedJournal('Khách ứng trước USD', [
    { accountId: ctx.A('BANKUSD'), side: 'D', amount: '10000000', foreignCurrency: 'USD', foreignAmount: '400', exchangeRate: '25000' },
    { accountId: ctx.A('AR'), side: 'C', amount: '10000000', partnerId: kh.id, foreignCurrency: 'USD', foreignAmount: '400', exchangeRate: '25000' }])
  const inv = await call('POST', '/invoices', { kind: 'Sales', partnerId: kh.id, invoiceNo: kh.code, invoiceSeries: 'E2E', invoiceDate: isoToday(), postingDate: isoToday(), dueDate: isoToday(), description: 'Bán USD có ứng trước',
    currency: 'USD', exchangeRate: '25500', lines: [{ quantity: '1', unitPrice: '1000', accountId: ctx.A('REV'), description: 'Dịch vụ thử', vatRate: '0' }] }, ctx.preparerToken, ctx.company)

  const page = await open('ktt'); await goScreen(page, 'trade', 'Sales')
  const row = page.locator('[data-section="invoices"] tbody tr', { hasText: kh.code }).first(); await row.waitFor()
  const post = row.getByRole('button', { name: 'Ghi sổ', exact: true })
  await post.click()
  const dialog = page.getByRole('dialog', { name: /Khoản ứng trước bằng USD/ }); await dialog.waitFor()
  const box = dialog.locator('input').first()
  assert.equal(await box.inputValue(), '400')
  if (process.env.E2E_OUT) { mkdirSync(process.env.E2E_OUT, { recursive: true }); await page.screenshot({ path: path.join(process.env.E2E_OUT, 'chon-khoan-ung-truoc.png') }) }
  await box.fill('400,01'); await box.blur()
  await dialog.locator('text=Không quá 400 USD còn mở').waitFor()
  assert.equal(await dialog.getByRole('button', { name: 'Tiếp tục ghi sổ' }).isDisabled(), true)
  await dialog.getByRole('button', { name: 'Bỏ qua' }).click()                                  // bỏ qua thì chưa ghi gì
  assert.equal((await get(`/invoices/${inv.id}`)).status, 'Draft')

  await post.click(); await dialog.waitFor()
  await dialog.getByRole('button', { name: 'Tiếp tục ghi sổ' }).click()
  await page.locator('text=/Đã ghi sổ /').first().waitFor()
  const posted = await get(`/invoices/${inv.id}`); assert.equal(posted.status, 'Posted')
  const items = (await get(`/settlement/open-items?accountId=${ctx.A('AR')}&partnerId=${kh.id}&asOf=${isoToday()}`)).filter(i => i.foreignCurrency === 'USD')
  assert.deepEqual(items.map(i => [Number(i.openForeign), Number(i.open)]), [[600, 15_300_000]])
  await page.close()
})
