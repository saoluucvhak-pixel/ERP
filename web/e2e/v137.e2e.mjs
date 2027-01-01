// Prompt V13.7 (25/12/2026): đánh giá lại ngoại tệ theo từng ngân hàng, phần nợ đã dự phòng, quy tắc kết chuyển hai đích, sổ tài sản tại ngày.
import test from 'node:test'
import assert from 'node:assert/strict'
import { mkdirSync } from 'node:fs'
import path from 'node:path'
import { ctx, goScreen, isoToday, newPartner, open, postedInvoice, visible, pick } from './lib.mjs'

const shot = async (target, name) => { if (process.env.E2E_OUT) { mkdirSync(process.env.E2E_OUT, { recursive: true }); await target.screenshot({ path: path.join(process.env.E2E_OUT, `${name}.png`) }) } }

test('FX-A, FX-B: tỷ giá riêng của ngân hàng và phần nợ đã dự phòng vào đúng bản xem trước; thiếu nguồn thì chưa ghi được', async () => {
  const kh = await newPartner('Customer')
  await postedInvoice({ kind: 'Sales', partnerId: kh.id, invoiceSeries: 'E2E', invoiceNo: 'FX137', invoiceDate: isoToday(), postingDate: isoToday(), dueDate: null, currency: 'USD', exchangeRate: '25000', description: 'USD', lines: [{ quantity: '1', unitPrice: '10000', accountId: ctx.A('SALESREV'), vatRate: null }] })
  const page = await open('ktt')
  await goScreen(page, 'fx')
  const panel = page.locator('section.panel', { hasText: 'Dùng chung tỷ giá này' })
  await panel.locator('label:has-text("số dư Nợ") input').first().fill('25300')
  await panel.locator('label:has-text("Nguồn tỷ giá") input').first().fill('Ngân hàng thử')
  const banks = panel.locator('fieldset', { hasText: 'Tỷ giá riêng của từng tài khoản ngân hàng' })
  await banks.locator('label', { hasText: 'BANKUSD' }).locator('input').first().fill('25250')
  const debts = panel.locator('fieldset', { hasText: 'Nợ phải thu đã trích lập dự phòng' })
  const option = debts.locator('option', { hasText: kh.code })
  await debts.locator('select').selectOption(await option.getAttribute('value'))
  await debts.getByLabel(/phần đã dự phòng/).fill('4000')
  await panel.getByRole('button', { name: 'Xem trước đánh giá lại' }).click()
  const row = panel.locator('table.grid tr', { hasText: kh.code })
  await row.waitFor()
  assert.match(await row.textContent(), /250\.000\.000.*251\.800\.000.*1\.800\.000/)
  assert.match(await panel.locator('table.grid tr', { hasText: 'BANKUSD' }).textContent(), /25\.250/)
  const post = panel.getByRole('button', { name: 'Đánh giá lại và ghi sổ' })
  assert.ok(await post.isDisabled(), 'chưa ghi căn cứ và nguồn')
  await debts.getByLabel(/Căn cứ trích lập/).fill('Quyết định trích lập 01')
  await banks.getByLabel(/Nguồn tỷ giá của BANKUSD/).fill('Ngân hàng B 16:00')
  if (await post.isDisabled()) { await panel.getByRole('button', { name: 'Xem trước đánh giá lại' }).click(); await row.waitFor() }     // nguồn tỷ giá đổi thì xem lại
  await page.waitForFunction(() => [...document.querySelectorAll('button')].some(b => b.textContent === 'Đánh giá lại và ghi sổ' && !b.disabled))
  await shot(panel, 'danh-gia-lai')

  // ERP 27: ghi sổ xong, phần đã dự phòng tự mang sang; xem trước lại không sinh thêm chênh lệch dù không chọn lại.
  await post.click()
  await visible(page, 'text=Đã đánh giá lại số dư ngoại tệ')
  await visible(page, 'text=/đang giữ nguyên 4\\.000 USD = 100\\.000\\.000/')
  await panel.getByRole('button', { name: 'Xem trước đánh giá lại' }).click()
  await row.waitFor()
  assert.match(await row.textContent(), /251\.800\.000.*25\.300.*251\.800\.000(?!.*1\.)/)
  // Đổi tỷ giá cùng ngày: nói ngay thao tác phải làm, không cho ghi.
  await panel.locator('label:has-text("số dư Nợ") input').first().fill('25400')
  await panel.getByRole('button', { name: 'Xem trước đánh giá lại' }).click()
  await visible(page, 'text=/Hủy lần đánh giá lại ngày .* rồi chạy lại một lần/')
  assert.ok(await post.isDisabled(), 'khác tỷ giá lần trước thì không ghi được')
  await panel.locator('label:has-text("số dư Nợ") input').first().fill('25300')
  // Bảng giải trình: phần giữ nguyên, phần được đánh giá, lũy kế.
  const explain = page.locator('section.panel', { hasText: 'Bảng giải trình chênh lệch tỷ giá' })
  await explain.getByRole('button', { name: 'Lập bảng' }).click()
  const line = explain.locator('table', { hasText: 'Chi tiết từng khoản' }).locator('tbody tr', { hasText: kh.code })
  await line.waitFor()
  assert.match(await line.textContent(), /4\.000 USD = 100\.000\.000150\.000\.000.*1\.800\.0001\.800\.000/)
  await shot(explain, 'giai-trinh-ty-gia')
  // Đổi phần giữ nguyên theo quyết định mới: còn 2.000 USD = 50.000.000, 8.000 USD theo 25.300.
  await debts.getByRole('button', { name: 'Đổi phần giữ nguyên' }).click()
  await debts.getByLabel(/Phần giữ nguyên mới/).fill('2000')
  await debts.getByLabel(/Quyết định, căn cứ/).fill('Quyết định 02')
  await panel.getByRole('button', { name: 'Xem trước đánh giá lại' }).click()
  await row.waitFor()
  assert.match(await row.textContent(), /252\.400\.000.*600\.000/)
  await shot(panel, 'doi-phan-giu-nguyen')
  await debts.getByRole('button', { name: 'Bỏ', exact: true }).click()
  await page.locator('section.panel', { hasText: 'Các lần đánh giá lại' }).getByRole('button', { name: 'Hủy' }).click()
  const ask = page.getByRole('dialog')
  await ask.getByRole('textbox').fill('Trả sổ về như trước ca thử'); await ask.getByRole('textbox').press('Enter')
  await visible(page, 'text=Đã hủy lần đánh giá lại.')
})

test('KC-A: mẫu 413 điền sẵn hai tài khoản đích; lưu quy tắc thì hiện chiều lỗ', async () => {
  const page = await open('ktt')
  await goScreen(page, 'setup', undefined, { setupTab: 'auto' })
  const panel = page.locator('section.panel', { hasText: 'Bút toán kết chuyển cuối kỳ' })
  await panel.locator('label', { hasText: 'Mã bộ quy tắc' }).locator('input').fill('KC137')
  await panel.locator('label', { hasText: 'Điền từ mẫu gợi ý' }).locator('select').selectOption('fx')
  assert.equal(await panel.getByLabel('TK nguồn').inputValue(), '413')
  // Hệ thống tài khoản thử không có 413, 515, 635: chọn tay.
  await panel.getByLabel('TK nguồn').fill('FXDIFF')
  await pick(panel.getByLabel('TK đích', { exact: true }), ctx.A('FXGAIN'))
  await pick(panel.getByLabel('TK đích khi dư Nợ'), ctx.A('FXLOSS'))
  await panel.getByRole('button', { name: 'Lưu bộ quy tắc (Nháp)' }).click()
  await visible(page, 'text=FXDIFF → FXGAIN (dư Nợ thuần → FXLOSS)')
  await shot(panel, 'quy-tac-413')
})

test('KH-F: sổ tài sản tại ngày mở được', async () => {
  const page = await open('ktt')
  await goScreen(page, 'assets')
  await page.locator('label', { hasText: 'Xem' }).locator('select').first().selectOption('book')
  await visible(page, 'text=Đang xem sổ đúng như ngày đã chọn')
  await shot(page, 'so-tai-san')
})
