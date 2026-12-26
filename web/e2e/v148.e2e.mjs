// Đợt 26/12/2026: Sổ Nhật ký chung (S03a) và Sổ Cái (S03b) theo Phụ lục III Thông tư 99/2025.
import test from 'node:test'
import assert from 'node:assert/strict'
import { call, capture, ctx, goScreen, isoToday, labelled, open, postedJournal, printed, saveDownload, visible } from './lib.mjs'

const D = (account, side, amount) => ({ accountId: ctx.A(account), side, amount })
const cells = async row => (await row.locator('td').allTextContents())
const show = page => page.getByRole('button', { name: 'Xem', exact: true }).click()

test('Nhật ký chung và Sổ Cái: Sổ Cái dẫn đúng số dòng của Nhật ký chung, số dư khớp sổ chi tiết, in và xuất theo mẫu', { timeout: 120_000 }, async () => {
  const v = await postedJournal('Bán hàng thu tiền mặt', [D('REV', 'C', '3300000'), D('CASH', 'D', '3300000')])
  const page = await open('ktt'); await capture(page)
  await goScreen(page, 'journal'); await show(page)
  await visible(page, 'text=Cộng chuyển sang trang sau')
  const rows = page.locator('tr', { hasText: v.number })
  assert.equal(await rows.count(), 2)
  const debit = await cells(rows.first()), credit = await cells(rows.last())
  assert.deepEqual([debit[4], debit[6], debit[7], debit[8]], ['✓', 'CASH', '3.300.000', ''])
  assert.deepEqual([credit[6], credit[7], credit[8]], ['REV', '', '3.300.000'])
  assert.equal(Number(credit[5]), Number(debit[5]) + 1)
  await page.getByRole('button', { name: 'In', exact: true }).click()
  const s03a = await printed(page, 's03a')
  for (const t of ['Mẫu số S03a-DN', 'SỔ NHẬT KÝ CHUNG', 'Số trang trước chuyển sang', 'Đã ghi Sổ Cái', 'Ngày mở sổ', 'Người ghi sổ']) assert.ok(s03a.text.includes(t), t)
  assert.ok(!s03a.text.includes('Loại chứng từ'))

  await goScreen(page, 'mainledger')
  await labelled(page, 'Tài khoản').locator('select').selectOption(ctx.A('CASH')); await show(page)
  await visible(page, 'text=Cộng lũy kế từ đầu quý')
  const line = await cells(page.locator('tr', { hasText: v.number }))
  assert.deepEqual([line[5], line[6], line[7]], [debit[5], 'REV', '3.300.000'])
  const closing = (await cells(page.locator('tr', { hasText: 'Số dư cuối tháng' })))[7]
  await page.getByRole('button', { name: 'In', exact: true }).click()
  const s03b = await printed(page, 's03b')
  for (const t of ['Mẫu số S03b-DN', 'SỔ CÁI', 'Dùng cho hình thức kế toán Nhật ký chung', 'Trang số', 'Cộng lũy kế từ đầu quý']) assert.ok(s03b.text.includes(t), t)
  await saveDownload(page, page.getByRole('button', { name: 'Xuất Excel' }), 's03b')

  const today = isoToday(), detail = await call('GET', `/reports/account-ledger?accountId=${ctx.A('CASH')}&from=${today.slice(0, 8)}01&to=${today}`, null, ctx.preparerToken, ctx.company)
  assert.equal(closing.replaceAll('.', ''), detail.closingBalance)
})
