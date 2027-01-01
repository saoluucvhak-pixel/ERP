// ERP 25 (01/01/2027), phát hiện 3: hợp đồng mua có dòng hai chỉ nhập thuế 10%, chiết khấu 5% mà chưa chọn vật tư thì không lưu thiếu dòng:
// báo đúng dòng, đánh dấu ô vật tư, không gửi máy chủ, bản nháp giữ nguyên; chọn vật tư xong thì gửi đủ hai dòng.
import test from 'node:test'
import assert from 'node:assert/strict'
import { chooseItem, ctx, goScreen, open, pick, visible } from './lib.mjs'

const cell = (page, name) => page.locator(`[aria-label="${name}"]`).first()

test('ERP 25 hợp đồng mua: dòng chỉ có thuế, chiết khấu thì chặn lưu và chỉ đúng dòng; chọn vật tư thì lưu đủ dòng', { timeout: 120_000 }, async () => {
  const name = `HĐ ERP25 ${Date.now().toString(36)}`, y = new Date().getFullYear()
  const page = await open('ketoan')
  await goScreen(page, 'contracts', 'Purchase')
  await page.getByRole('button', { name: '+ Lập hợp đồng' }).click()
  const form = page.locator('section[aria-label="Soạn hợp đồng"]')
  await form.getByLabel('Tên hợp đồng').fill(name)
  await pick(form.locator('label', { hasText: /^Nhà cung cấp/ }), ctx.P('NCC01'))
  await form.getByLabel('Ngày hết hạn').fill(`${y + 1}-12-31`)
  await chooseItem(page, cell(page, 'Vật tư HĐ 1'), 'GOKEO')
  await cell(page, 'Số lượng HĐ 1').fill('100'); await cell(page, 'Đơn giá HĐ 1').fill('1000')
  await form.getByRole('button', { name: '+ Thêm dòng' }).click()
  await cell(page, 'Chiết khấu HĐ 2').fill('5'); await cell(page, 'Thuế suất HĐ 2').fill('10')
  let posts = 0
  page.on('request', r => { if (r.method() === 'POST' && /\/api\/contracts$/.test(r.url())) posts++ })
  await form.getByRole('button', { name: 'Lập hợp đồng' }).click()
  await visible(page, 'text=Dòng 2: chưa chọn vật tư (dòng đã có chiết khấu 5%, thuế 10%)')
  assert.equal(posts, 0, 'không gửi hợp đồng thiếu dòng')
  assert.equal(await form.locator('tbody tr').nth(1).locator('td[data-invalid]').count(), 1, 'ô vật tư dòng 2 được đánh dấu')
  assert.equal(await cell(page, 'Thuế suất HĐ 2').inputValue(), '10')                                   // bản nháp giữ nguyên

  await chooseItem(page, cell(page, 'Vật tư HĐ 2'), 'DAMSX')
  await cell(page, 'Số lượng HĐ 2').fill('50'); await cell(page, 'Đơn giá HĐ 2').fill('2000')
  assert.equal(await form.locator('td[data-invalid]').count(), 0)
  const sent = page.waitForRequest(r => r.method() === 'POST' && /\/api\/contracts$/.test(r.url()))
  await form.getByRole('button', { name: 'Lập hợp đồng' }).click()
  const body = (await sent).postDataJSON()
  assert.deepEqual(body.lines.map(l => [l.itemId, l.discountRate, l.taxRate]), [[ctx.item('GOKEO'), '0', '0'], [ctx.item('DAMSX'), '5', '10']])
  await visible(page, 'text=Đã lập hợp đồng nháp')
})
