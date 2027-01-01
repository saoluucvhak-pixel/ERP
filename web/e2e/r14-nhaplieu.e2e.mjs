// Rà soát đợt 14 (01/01/2027), nhóm nhập liệu: đề nghị mua không mất dòng thiếu mã; kiểm kê hàng thừa 12 → 14 → 10 cùng quy tắc gõ tay và dán Excel.
import test from 'node:test'
import assert from 'node:assert/strict'
import { call, chooseItem, ctx, goScreen, open, visible } from './lib.mjs'

const api = path => call('GET', path, null, ctx.preparerToken, ctx.company)
const cell = (page, name) => page.locator(`[aria-label="${name}"]`).first()
const sent = (page, pattern) => page.waitForRequest(r => ['POST', 'PUT'].includes(r.method()) && pattern.test(r.url())).then(r => r.postDataJSON())

test('R14 P1 đề nghị mua: dòng hai thiếu mã nhưng có lượng, giá, ghi chú thì không lưu và chỉ đúng ô; dòng trống hoàn toàn thì bỏ', { timeout: 120_000 }, async () => {
  const reason = `R14 đề nghị ${Date.now()}`
  const page = await open('ketoan')
  await goScreen(page, 'procurement', undefined, { section: 'requests' })
  await page.getByRole('button', { name: 'Lập đề nghị mua hàng', exact: true }).click()
  await chooseItem(page, cell(page, 'Vật tư dòng 1'), 'DAMSX')
  await cell(page, 'Số lượng dòng 1').fill('10'); await cell(page, 'Đơn giá dự kiến dòng 1').fill('100')
  await page.getByRole('button', { name: 'Thêm dòng' }).click()
  await cell(page, 'Số lượng dòng 2').fill('15'); await cell(page, 'Đơn giá dự kiến dòng 2').fill('200'); await cell(page, 'Ghi chú dòng 2').fill('Thiếu mã')
  await page.getByRole('button', { name: 'Thêm dòng' }).click()   // dòng 3 để trống hoàn toàn
  await cell(page, 'Lý do đề nghị').fill(reason)
  let posts = 0
  page.on('request', r => { if (r.method() === 'POST' && /\/api\/cycles\/procurement\/requests$/.test(r.url())) posts++ })
  await page.getByRole('button', { name: 'Lưu nháp' }).click()
  await visible(page, 'text=Dòng 2: chưa chọn vật tư (dòng đã có số lượng 15, đơn giá 200, ghi chú)')
  assert.equal(posts, 0, 'không gửi yêu cầu thiếu dòng')
  assert.equal(await page.locator('[data-section=request-form] td[data-invalid]').count(), 1)
  assert.equal(await page.locator('[data-section=request-form] tbody tr').nth(1).locator('td[data-invalid]').count(), 1, 'ô đánh dấu nằm ở dòng 2')
  assert.equal((await api('/cycles/procurement/requests')).filter(r => r.reason === reason).length, 0)
  // Chọn vật tư cho dòng 2 thì lưu đủ hai dòng; dòng 3 trống không gửi.
  await chooseItem(page, cell(page, 'Vật tư dòng 2'), 'GOKEO')
  assert.equal(await page.locator('[data-section=request-form] td[data-invalid]').count(), 0)
  const body = sent(page, /\/api\/cycles\/procurement\/requests$/)
  await page.getByRole('button', { name: 'Lưu nháp' }).click()
  const b = await body
  assert.deepEqual(b.lines.map(l => [l.itemId, l.quantity, l.estimatedPrice, l.note]), [[ctx.item('DAMSX'), '10', '100', null], [ctx.item('GOKEO'), '15', '200', 'Thiếu mã']])
  await visible(page, 'text=(nháp)')
  assert.equal((await api('/cycles/procurement/requests')).find(r => r.reason === reason).lines.length, 2)
})

test('R14 P1 kiểm kê: tồn 10, đếm 12 nhập thừa 200.000; đổi 14 phải xác nhận lại; đổi 10 thì không gửi giá trị thừa; phiếu ghi sổ đúng giá trị', { timeout: 180_000 }, async () => {
  const as = (m, p, b, t = ctx.preparerToken) => call(m, p, b, t, ctx.company)
  const chief = await ctx.login('ktt')
  const wh = (await as('GET', '/warehouses')).find(w => w.code === 'K-AVG').id
  const code = `R14K${Date.now().toString(36).toUpperCase()}`
  const item = await as('POST', '/items', { code, name: `Vật tư R14 ${code}`, unit: 'cái', inventoryAccountCode: 'INV' }, chief)
  const d = await as('POST', '/stock-documents', { type: 'Receipt', warehouseId: wh, documentDate: '2026-12-10', postingDate: '2026-12-10', description: 'R14 kiểm kê', partnerId: ctx.P('NCC01'),
    lines: [{ itemId: item.id, quantity: '10', amount: '1000000', counterAccountId: ctx.A('GRNI') }] })
  await as('POST', `/stock-documents/${d.id}/post?rowVersion=${d.rowVersion}`, {}, chief)

  let page = await open('ketoan')
  await page.click('.quick-add-btn'); await page.click('.quick-add-pop >> text="Kiểm kê"'); await visible(page, 'button.primary:has-text("Kiểm kê")')
  const form = page.getByRole('group', { name: 'Nhập biên bản kiểm kê kho' })
  await form.locator('select').first().selectOption(wh)
  await page.locator('label:has-text("Ngày kiểm kê") input').fill('2026-12-20'); await page.click('button:has-text("Lấy tồn sổ sách")')
  await visible(page, 'button:has-text("Lưu biên bản")')
  // Chỉ lưu dòng của vật tư này: để trống các dòng khác (không vào biên bản).
  const actual = page.getByLabel(`Thực tế ${code}`), value = page.getByLabel(`Giá trị ${code}`)
  await actual.fill('12'); await value.fill('200000')
  await actual.fill('14'); await actual.blur()
  await form.locator('[role=status]', { hasText: 'Nhập cho lượng thừa 2, nay thừa 4' }).waitFor()
  await page.getByLabel('Thành viên 1').fill('Nguyễn Văn A'); await page.getByLabel('Thành viên 2').fill('Trần Thị B')
  let posts = 0
  page.on('request', r => { if (r.method() === 'POST' && /\/api\/inventory-counts$/.test(r.url())) posts++ })
  await page.click('button:has-text("Lưu biên bản")')
  await visible(page, 'text=nay lượng thừa là 4')
  assert.equal(posts, 0, 'lượng thừa đổi thì chưa gửi')
  await actual.fill('12,000'); await actual.blur()   // cùng số lượng, khác cách viết: giá trị vẫn dùng được
  await form.locator('[role=status]', { hasText: 'Nhập cho lượng thừa' }).waitFor({ state: 'detached' })
  await actual.fill('10'); await actual.blur()
  assert.equal(await value.count(), 0, 'không thừa thì ẩn ô giá trị')
  const body = sent(page, /\/api\/inventory-counts$/)
  await page.click('button:has-text("Lưu biên bản")')
  const line = (await body).lines.find(l => l.itemId === item.id)
  assert.deepEqual([line.countedQuantity, line.surplusValue], ['10', null], 'tồn 10, đếm 10: không gửi 200.000')
  await visible(page, 'text=Đã lưu biên bản')
  const number = (await page.locator('.msg.ok').first().innerText()).match(/KKVT\S+/)[0]
  const saved = (await as('GET', '/inventory-counts?from=2026-12-01&to=2026-12-31')).find(r => r.number === number)
  const view = await as('GET', `/inventory-counts/${saved.id}`)
  assert.deepEqual(view.lines.filter(l => l.itemId === item.id).map(l => [l.difference, l.surplusValue]), [['0', null]])
  await as('POST', `/inventory-counts/${saved.id}/cancel?rowVersion=${saved.rowVersion}`, { reason: 'R14 đếm lại' })

  // Lập lại: đếm 14, xác nhận giữ 200.000 rồi sửa thành 400.000 cho lượng thừa 4; phiếu nhập hàng thừa ghi sổ đúng 400.000.
  await page.close(); page = await open('ketoan')
  await page.click('.quick-add-btn'); await page.click('.quick-add-pop >> text="Kiểm kê"'); await visible(page, 'button.primary:has-text("Kiểm kê")')
  const form2 = page.getByRole('group', { name: 'Nhập biên bản kiểm kê kho' })
  await form2.locator('select').first().selectOption(wh)
  await page.locator('label:has-text("Ngày kiểm kê") input').fill('2026-12-20'); await page.click('button:has-text("Lấy tồn sổ sách")')
  await visible(page, 'button:has-text("Lưu biên bản")')
  await page.getByLabel(`Thực tế ${code}`).fill('12'); await page.getByLabel(`Giá trị ${code}`).fill('200000')
  await page.getByLabel(`Thực tế ${code}`).fill('14'); await page.getByLabel(`Thực tế ${code}`).blur()
  await form2.getByRole('button', { name: 'Giữ giá trị' }).click()
  await page.getByLabel(`Giá trị ${code}`).fill('400000')
  await page.getByLabel('Thành viên 1').fill('Nguyễn Văn A'); await page.getByLabel('Thành viên 2').fill('Trần Thị B')
  const body2 = sent(page, /\/api\/inventory-counts$/)
  await page.click('button:has-text("Lưu biên bản")')
  const line2 = (await body2).lines.find(l => l.itemId === item.id)
  assert.deepEqual([line2.countedQuantity, line2.surplusValue], ['14', '400000'])
  await visible(page, 'text=Đã lưu biên bản')
  const number2 = (await page.locator('.msg.ok').first().innerText()).match(/KKVT\S+/)[0]
  await page.close()
  const c2 = (await as('GET', '/inventory-counts?from=2026-12-01&to=2026-12-31')).find(r => r.number === number2)
  const confirmed = await as('POST', `/inventory-counts/${c2.id}/confirm?rowVersion=${c2.rowVersion}`, {}, chief)
  await as('POST', `/inventory-counts/${c2.id}/adjust?rowVersion=${confirmed.rowVersion}`, { date: '2026-12-20', surplusAccountId: ctx.A('EXP'), shortageAccountId: ctx.A('EXP'), lines: [] })
  const docs = (await as('GET', '/stock-documents/page?status=Draft&take=500')).items.filter(x => x.inventoryCountId === c2.id)
  const receipt = docs.find(x => x.type === 'Receipt')
  const mine = receipt.lines.find(l => l.itemId === item.id)
  assert.deepEqual([mine.quantity, mine.amount], ['4', '400000'])
  for (const x of docs) await as('POST', `/stock-documents/${x.id}/post?rowVersion=${x.rowVersion}`, {}, chief)
  const stock = (await as('GET', `/stock/quantities?asOf=2026-12-20&warehouseId=${wh}`)).find(r => r.itemId === item.id)
  assert.equal(stock.closingQty, '14')
})
