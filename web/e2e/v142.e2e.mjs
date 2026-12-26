// Đợt 26/12/2026: ô số lượng tách hàng nghìn khi rời ô, sửa tiếp được mà con trỏ không nhảy, số gửi đi không đổi.
import test from 'node:test'
import assert from 'node:assert/strict'
import { call, ctx, goScreen, newPartner, open } from './lib.mjs'

test('Lệnh sản xuất: số lượng kế hoạch tách hàng nghìn, sửa tiếp không bị hỏi lại', async () => {
  const page = await open('ketoan')
  await goScreen(page, 'production')
  const tab = page.getByRole('button', { name: 'Lệnh sản xuất', exact: true })
  if (await tab.count()) await tab.first().click()
  const qty = page.getByLabel('Số lượng kế hoạch').first()
  await qty.click(); await page.keyboard.press('Control+a'); await page.keyboard.type('1000000000')
  assert.equal(await qty.inputValue(), '1000000000', 'đang gõ thì giữ nguyên')
  await qty.blur()
  assert.equal(await qty.inputValue(), '1.000.000.000')
  if (process.env.E2E_OUT) await page.screenshot({ path: `${process.env.E2E_OUT}/so-luong.png` })
  // Chèn số 5 ngay sau số 1 đầu tiên: con trỏ phải ở lại chỗ đang sửa.
  await qty.focus(); await page.keyboard.press('Home'); await page.keyboard.press('ArrowRight'); await page.keyboard.type('56')
  assert.equal(await qty.inputValue(), '156000000000')
  await page.keyboard.press('Control+a'); await page.keyboard.type('1500'); await qty.blur()
  assert.equal(await qty.inputValue(), '1.500')
  await qty.focus(); await page.keyboard.press('End'); await page.keyboard.press('Backspace'); await page.keyboard.type('5'); await qty.blur()
  assert.equal(await qty.inputValue(), '1.505')
  assert.equal(await page.locator('.ambiguous').count(), 0, 'số phần mềm tự tách nhóm thì không hỏi lại')
  await page.keyboard.press('Control+a'); await qty.fill('2.500'); await qty.blur()
  await page.locator('.ambiguous').waitFor()   // tự gõ cả cụm "2.500" thì vẫn phải chọn cách hiểu
  await page.locator('.ambiguous button').last().click()
  assert.equal(await qty.inputValue(), '2.500')
})

test('Cần đặt hàng: đề xuất 1,125 tấn vào ô là 1,125, đơn mua lưu đúng 1,125 chứ không phải 1125', async () => {
  const code = `LE${Date.now().toString(36).slice(-5)}`.toUpperCase(), chief = await ctx.login('ktt')
  const as = (m, p, b, t = chief) => call(m, p, b, t, ctx.company)
  const item = await as('POST', '/items', { code, name: 'Vật tư đề xuất số lẻ', unit: 'tấn', inventoryAccountCode: 'INV' })
  await as('PUT', `/items/${item.id}/commercial`, { salePrice: null, defaultVatRate: null, minStock: '5', reorderQty: '1.125' })
  const supplier = await newPartner('Supplier')
  const page = await open('ktt')
  await goScreen(page, 'procurement', 'Purchase')
  const tab = page.getByRole('button', { name: /Cần đặt hàng|Danh mục cần đặt/ })
  if (await tab.count()) await tab.first().click()
  await page.getByLabel(`Chọn ${code}`).check()
  assert.equal(await page.getByLabel(`Số lượng ${code}`).inputValue(), '1,125')
  await page.getByLabel(`Đơn giá ${code}`).fill('1000')
  await page.getByLabel('Nhà cung cấp đặt hàng').selectOption(supplier.id)
  const [made] = await Promise.all([page.waitForResponse(r => r.request().method() === 'POST' && r.url().includes('/create-order')), page.getByRole('button', { name: 'Tạo đơn mua nháp từ các dòng đã chọn' }).click()])
  assert.ok(made.ok(), await made.text())
  assert.equal((await as('GET', `/orders/${(await made.json()).id}`)).lines[0].quantity, '1.125')
})

test('Dung sai đối chiếu: giá lệch 1.500 là một nghìn năm trăm đồng', async () => {
  const page = await open('ktt')
  await goScreen(page, 'procurement', 'Purchase')
  const tab = page.getByRole('button', { name: /[Dd]ung sai|Đối chiếu/ })
  if (!await page.getByText('Dung sai đối chiếu hóa đơn mua').count() && await tab.count()) await tab.first().click()
  const box = page.getByLabel('Giá lệch tuyệt đối')
  await box.click(); await page.keyboard.press('Control+a'); await page.keyboard.type('1500'); await box.blur()
  assert.equal(await box.inputValue(), '1.500')
  const [sent] = await Promise.all([page.waitForRequest(r => r.method() === 'POST' && r.url().includes('/match-policies')), page.getByRole('button', { name: 'Lưu chính sách' }).click()])
  assert.equal(sent.postDataJSON().priceAbsolute, '1500')
})

test('Hộp hỏi nhanh: ô số tiền tách hàng nghìn, ô số lượng vẫn hỏi 1.500 là số nào', async () => {
  const page = await open('ktt')
  const ask = type => page.evaluate(async t => { const { askText } = await import('/src/ask.ts'); window.answer = null; void askText(`Thử ${t}`, '', { type: t }).then(v => { window.answer = v }) }, type)
  const box = page.getByRole('dialog').locator('input')
  await ask('money'); await box.click(); await page.keyboard.type('2500000'); await box.blur()
  assert.equal(await box.inputValue(), '2.500.000')
  await page.getByRole('button', { name: 'Đồng ý' }).click()
  await page.waitForFunction(() => window.answer === '2.500.000')
  await ask('quantity'); await box.fill('1.500'); await box.blur()
  await page.locator('.ambiguous button').first().click()
  assert.equal(await box.inputValue(), '1,5')
  await page.getByRole('button', { name: 'Bỏ qua' }).click()
})
