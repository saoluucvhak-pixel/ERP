// Đợt 24/12/2026: ô số hai cách hiểu, kiểm tra nhập liệu mất hiệu lực khi đổi điều kiện, phím tắt form chứng từ, hộp hỏi của ứng dụng, tiêu đề bảng bám dính.
import test from 'node:test'
import assert from 'node:assert/strict'
import { addDays, answerConfirms, call, ctx, goScreen, isoToday, labelled, open, thisYear, visible, pick } from './lib.mjs'

const box = page => page.locator('.modal').last()

test('Nhập số dư đầu kỳ: đổi ngày hoặc diễn giải sau bước Kiểm tra thì phải kiểm tra lại mới nhập được', async () => {
  const page = await open('ktt')
  await goScreen(page, 'opening'); await page.getByRole('button', { name: /Số dư tài khoản, công nợ/ }).click()
  await page.locator('input[type=file]').setInputFiles({ name: 'so-du.csv', mimeType: 'text/csv', buffer: Buffer.from('Mã TK;Dư Nợ;Dư Có\nCASH;1000000;\nRETAINED;;1000000\n') })
  const check = page.getByRole('button', { name: 'Kiểm tra', exact: true }), commit = page.getByRole('button', { name: 'Tạo chứng từ số dư (Nháp)' })
  const balanceDay = labelled(page, 'Ngày số dư').locator('input')
  for (const change of [async () => balanceDay.fill(addDays(await balanceDay.inputValue() || isoToday(), -1)), () => labelled(page, 'Diễn giải chứng từ').locator('input').fill('Đổi diễn giải')]) {
    await check.click()
    await page.waitForFunction(() => [...document.querySelectorAll('button')].some(b => b.textContent === 'Tạo chứng từ số dư (Nháp)' && !b.disabled))
    await change()
    await page.locator('text=Hợp lệ:').waitFor({ state: 'detached' })
    assert.equal(await commit.isDisabled(), true)
  }
})

test('Form chứng từ: phím tắt dùng nội dung mới nhất; Esc hỏi bằng hộp của ứng dụng, Enter ở hộp hỏi là thôi', async () => {
  const page = await open('ketoan'); await answerConfirms(page, null)
  await goScreen(page, 'vouchers'); await page.getByRole('button', { name: 'Thêm chứng từ', exact: true }).click()
  await page.locator('h2', { hasText: 'Chứng từ mới' }).waitFor()
  const text = `Phím tắt ${Date.now()}`
  await labelled(page, 'Diễn giải').locator('input').fill(text)
  await page.keyboard.press('Insert'); await page.keyboard.press('Insert')
  assert.equal(await page.getByLabel('Số tiền').count(), 4, 'mỗi lần Insert thêm đúng một dòng')
  await page.locator('h2').first().click(); await page.evaluate(() => document.activeElement?.blur())
  await page.keyboard.press('Escape')
  await box(page).getByText('chưa lưu').waitFor()
  await page.keyboard.press('Enter')
  await page.locator('.modal').waitFor({ state: 'detached' })
  assert.equal(await labelled(page, 'Diễn giải').locator('input').inputValue(), text)
  for (const i of [3, 2]) await page.getByLabel('Xóa dòng').nth(i).click()
  await pick(page.getByRole('combobox', { name: 'Tài khoản', exact: true }).nth(0), ctx.A('EXP')); await pick(page.getByRole('combobox', { name: 'Tài khoản', exact: true }).nth(1), ctx.A('CASH'))
  await page.getByLabel('Số tiền').nth(0).fill('123.000'); await page.getByLabel('Số tiền').nth(1).fill('123.000')
  const sent = page.waitForRequest(r => r.method() === 'POST' && r.url().endsWith('/api/vouchers'))
  await page.keyboard.press('Control+s')
  const body = (await sent).postDataJSON()
  assert.equal(body.description, text); assert.deepEqual(body.lines.map(l => l.amount), ['123000', '123000'])
})

test('Phụ lục hợp đồng: bớt "-1.500" phải chọn cách hiểu rồi mới gửi, gửi đúng số đã chọn', async () => {
  const chief = await ctx.login('ktt'), y = thisYear(), name = `Hợp đồng thử ${Date.now().toString(36)}`
  const { id } = await call('POST', '/contracts', { kind: 'Sales', name, category: 'Quantity', partnerId: ctx.P('KH01'), effectiveDate: `${y}-01-01`, expirationDate: `${y + 1}-12-31`, paymentTerms: null, totalAmount: null, milestones: [],
    lines: [{ itemId: ctx.item('GOKEO'), committedQty: '5000', unitPrice: '1000', discountRate: '0', taxRate: '8' }] }, ctx.preparerToken, ctx.company)
  const version = async () => { const v = await call('GET', `/contracts/${id}`, null, chief, ctx.company); return v.header.version }
  await call('POST', `/contracts/${id}/submit?version=${await version()}`, {}, ctx.preparerToken, ctx.company)
  await call('POST', `/contracts/${id}/decide?version=${await version()}`, { approve: true, note: null }, chief, ctx.company)
  const page = await open('ketoan')
  await goScreen(page, 'contracts', 'Sales')
  await page.locator('tr', { hasText: name }).locator('button.link').click()
  await page.getByRole('button', { name: 'Lập phụ lục' }).click()
  const qty = page.getByLabel('Thay đổi số lượng GOKEO')
  await qty.fill('-1.500'); await page.getByLabel('Nội dung phụ lục').fill('Bớt lượng')
  await page.getByRole('button', { name: '-1 500 (âm một nghìn năm trăm)' }).waitFor()
  await page.getByRole('button', { name: /^-1,5 \(/ }).click()
  assert.equal(await qty.inputValue(), '-1,5')
  const sent = page.waitForRequest(r => r.url().includes('/amend'))
  await page.getByRole('button', { name: 'Lưu phụ lục' }).click()
  assert.equal((await sent).postDataJSON().lineChanges[0].qtyDelta, '-1.5')
})

for (const [width, height] of [[1280, 700], [390, 800]]) test(`Bảng rộng cuộn trong khung và giữ hàng tiêu đề (${width} px)`, async () => {
  const page = await open('ktt'); await page.setViewportSize({ width, height })
  await goScreen(page, 'items')
  const area = page.locator('.scroll', { has: page.locator('th', { hasText: 'Tồn tối thiểu' }) }).last()
  await area.locator('tbody tr').nth(1).waitFor()   // khung hiện trước khi các dòng tải xong; chưa có dòng thì không có gì để cuộn
  const r = await area.evaluate(el => {
    el.style.maxHeight = '90px'; el.scrollTop = 60
    const h = el.querySelector('th').getBoundingClientRect(), a = el.getBoundingClientRect()
    return { scrolled: el.scrollTop, gap: Math.round(h.top - a.top) }
  })
  assert.ok(r.scrolled > 0); assert.ok(Math.abs(r.gap) <= 2, `tiêu đề cách mép khung ${r.gap}px`)
  await visible(page, 'text=Tồn tối thiểu')
})
