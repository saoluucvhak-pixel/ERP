// Đợt 27/12/2026: sổ nhật ký thu tiền, chi tiền, mua hàng, bán hàng theo mẫu S03a1 đến S03a4.
import test from 'node:test'
import assert from 'node:assert/strict'
import { capture, ctx, goScreen, isoToday, labelled, newPartner, open, pick as pickItem, postedInvoice, postedJournal, printed, saveDownload, visible } from './lib.mjs'

const D = (account, side, amount, partnerId) => ({ accountId: ctx.A(account), side, amount, partnerId })
const cells = row => row.locator('td').allTextContents()
const pick = async (page, label, value) => (label === 'Sổ' ? labelled(page, label).locator('select').selectOption(value) : pickItem(labelled(page, label), value))
const print = async (page, name) => { await page.getByRole('button', { name: 'In', exact: true }).click(); return printed(page, name) }

test('Bốn sổ nhật ký đặc biệt: đúng cột của mẫu, chọn cột tài khoản, in, xuất, bấm dòng mở chứng từ', { timeout: 120_000 }, async () => {
  const kh = await newPartner('Customer'), day = isoToday()
  const thu = await postedJournal('Khách trả nợ, trừ phí', [D('CASH', 'D', '9000000'), D('EXP', 'D', '100000'), D('AR', 'C', '9100000', kh.id)])
  const chi = await postedJournal('Chi tiền điện', [D('EXP', 'D', '700000'), D('CASH', 'C', '700000')])
  await postedInvoice({ kind: 'Sales', partnerId: kh.id, invoiceSeries: 'E2E', invoiceNo: kh.code, invoiceDate: day, postingDate: day, description: `Bán hàng ${kh.code}`, lines: [{ quantity: '1', unitPrice: '3000000', vatRate: '10', accountId: ctx.A('SALESREV'), basis: 'Quantity' }] })
  const page = await open('ktt'); await capture(page)
  await goScreen(page, 'specialjournals')
  await visible(page, `text=${thu.number}`)
  const line = await cells(page.locator('tr', { hasText: thu.number }))
  assert.equal(line.length, 11); assert.equal(line[4], '9.000.000'); assert.ok(line.slice(5).includes('9.000.000') && !line.includes('9.100.000') && !line.join().includes('-100.000'))
  if (process.env.E2E_OUT) await page.screenshot({ path: `${process.env.E2E_OUT}/s03a1.png` })
  const s1 = await print(page, 's03a1')
  for (const t of ['Mẫu số S03a1-DN', 'SỔ NHẬT KÝ THU TIỀN', 'Ghi Có các TK', 'Tài khoản khác', 'Số trang trước chuyển sang', 'Cộng chuyển sang trang sau', 'Ngày mở sổ', 'Người ghi sổ', 'Phần không phải tiền thu']) assert.ok(s1.text.includes(t), t)
  await saveDownload(page, page.getByRole('button', { name: 'Xuất Excel' }), 's03a1')
  await page.getByRole('button', { name: 'Chọn cột tài khoản' }).click()
  await pick(page, 'Cột tài khoản 1', ctx.A('LOAN')); await visible(page, 'text=Chọn tự động')
  await page.waitForFunction(() => document.querySelectorAll('table.book thead tr')[1].children[2].textContent === 'LOAN')

  await pick(page, 'Sổ', 'CashPayments'); await pick(page, 'Tài khoản tiền', ctx.A('CASH'))
  await visible(page, `text=${chi.number}`)
  const s2 = await print(page, 's03a2'); assert.ok(s2.text.includes('Mẫu số S03a2-DN') && s2.text.includes('Ghi Có TK CASH') && s2.text.includes('Ghi Nợ các TK'))
  await pick(page, 'Sổ', 'Purchases'); await visible(page, 'text=Phải trả người bán (ghi Có)')
  const s3 = await print(page, 's03a3'); assert.ok(s3.text.includes('Mẫu số S03a3-DN') && s3.text.includes('Tài khoản ghi Nợ'))
  await pick(page, 'Sổ', 'Sales')
  const sale = page.locator('table.book tbody tr', { hasText: kh.code }); await sale.waitFor()
  const sold = await cells(sale); assert.equal(sold[4], '3.000.000'); assert.ok(sold.slice(5).includes('3.000.000'))
  const s4 = await print(page, 's03a4'); assert.ok(s4.text.includes('Mẫu số S03a4-DN') && s4.text.includes('Ghi Có tài khoản doanh thu') && s4.text.includes('không gồm thuế GTGT'))

  await page.getByRole('button', { name: 'Đối chiếu bút toán trùng' }).click()
  await page.getByRole('button', { name: 'Xem', exact: true }).click(); await visible(page, 'text=Khớp')
  await page.getByRole('button', { name: 'Sổ theo mẫu' }).click(); await sale.waitFor()   // giữ sổ đang xem
  await sale.click(); await visible(page, 'text=/Bán hàng/')
  assert.equal(await page.locator('h2', { hasText: 'Sổ nhật ký đặc biệt' }).count(), 0)
})

test('Ô tìm chức năng mở đúng sổ theo mẫu, kể cả khi đang nhớ sổ khác', { timeout: 60_000 }, async () => {
  const page = await open('ktt'), field = page.getByRole('combobox', { name: 'Tìm chức năng' })
  const find = async (text, top) => { await page.keyboard.press('Control+k'); await field.fill(text); await page.locator('.search-list [role=option]').first().filter({ hasText: top }).waitFor(); await page.keyboard.press('Enter'); await field.waitFor({ state: 'detached' }) }
  const book = title => page.waitForFunction(t => document.querySelector('table.book') && [...document.querySelectorAll('label')].some(l => l.firstChild?.textContent === 'Sổ' && l.querySelector('select')?.selectedOptions[0].textContent.includes(t)), title)
  await find('s03a2', 'Nhật ký chi tiền'); await book('chi tiền')
  await find('nkbh', 'Nhật ký bán hàng'); await book('bán hàng')
  await goScreen(page, 'vouchers'); await goScreen(page, 'specialjournals'); await book('bán hàng')   // mở từ menu: giữ sổ đang xem
  await find('s03a1', 'Nhật ký thu tiền'); await book('thu tiền')
})
