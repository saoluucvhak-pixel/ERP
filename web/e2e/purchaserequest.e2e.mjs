// Đề nghị mua vật tư, hàng hóa (29/12/2026): lập trên giao diện → gửi duyệt → người khác duyệt → lập đơn mua nháp từng phần bằng nút trên dòng đề nghị.
import test from 'node:test'
import assert from 'node:assert/strict'
import { call, capture, chooseItem, ctx, goScreen, labelled, newPartner, open, pick, printed, visible } from './lib.mjs'

const api = path => call('GET', path, null, ctx.preparerToken, ctx.company)
const cell = (page, name) => page.locator(`[aria-label="${name}"]`).first()
const sent = (page, pattern) => page.waitForRequest(r => r.method() === 'POST' && pattern.test(r.url())).then(r => r.postDataJSON())

test('Đề nghị mua hàng: lập, gửi duyệt, duyệt, lập đơn mua nháp 30 trên 50 rồi còn 20', async () => {
  const ncc = await newPartner('Supplier')
  let page = await open('ketoan')
  await goScreen(page, 'procurement', undefined, { section: 'requests' })
  await page.getByRole('button', { name: 'Lập đề nghị mua hàng', exact: true }).click()
  await chooseItem(page, cell(page, 'Vật tư dòng 1'), 'DAMSX')
  await cell(page, 'Số lượng dòng 1').fill('50')
  await cell(page, 'Lý do đề nghị').fill('Bổ sung dăm thử')
  let body = sent(page, /\/api\/cycles\/procurement\/requests$/)
  await page.getByRole('button', { name: 'Lưu nháp' }).click()
  body = await body
  assert.deepEqual([body.lines.length, body.lines[0].itemId, body.lines[0].quantity, body.reason], [1, ctx.item('DAMSX'), '50', 'Bổ sung dăm thử'])
  await visible(page, 'text=(nháp)')
  const req = (await api('/cycles/procurement/requests')).find(r => r.reason === 'Bổ sung dăm thử')
  assert.equal(req.status, 'Draft')

  // In phiếu đọc lại đề nghị từ máy chủ: sửa lý do sau khi danh sách đã tải, bản in vẫn ra lý do mới.
  const full = await api(`/cycles/procurement/requests/${req.id}`)
  await call('PUT', `/cycles/procurement/requests/${req.id}?rowVersion=${full.rowVersion}`, { requestDate: full.requestDate, neededDate: full.neededDate, reason: 'Bổ sung dăm thử, sửa sau',
    department: full.department, costCenterId: full.costCenterId, lines: full.lines.map(l => ({ itemId: l.itemId, quantity: l.quantity, estimatedPrice: l.estimatedPrice, suggestedPartnerId: l.suggestedPartnerId, note: l.note })) }, ctx.preparerToken, ctx.company)
  const reread = page.waitForRequest(r => r.method() === 'GET' && r.url().endsWith(`/api/cycles/procurement/requests/${req.id}`))
  await capture(page)
  const toggle = page.locator('tr', { hasText: req.number }).first().getByRole('button', { name: req.number, exact: true })
  if (await toggle.getAttribute('aria-expanded') !== 'true') await toggle.click()   // mở chi tiết dòng (danh sách vẫn giữ lý do cũ)
  await page.getByRole('button', { name: 'In phiếu đề nghị' }).click()
  await reread
  assert.match((await printed(page, 'de-nghi-mua')).text, /Bổ sung dăm thử, sửa sau/)
  page = await open('ketoan')   // danh sách cũ giữ phiên bản trước lần sửa: mở lại trước khi gửi duyệt
  await goScreen(page, 'procurement', undefined, { section: 'requests' })

  await page.locator('tr', { hasText: req.number }).first().getByRole('button', { name: 'Gửi duyệt' }).click()
  await visible(page, `text=Đã gửi duyệt ${req.number}`)
  const waiting = await api(`/cycles/procurement/requests/${req.id}`)
  assert.equal(waiting.status, 'Submitted')
  await call('POST', `/cycles/procurement/requests/${req.id}/approve?rowVersion=${waiting.rowVersion}`, { note: null }, await ctx.login('ktt'), ctx.company)

  page = await open('ketoan')
  await goScreen(page, 'procurement', undefined, { section: 'requests', open: { type: 'purchaseRequest', id: req.id } })
  await page.locator('tr', { hasText: req.number }).first().getByRole('button', { name: 'Lập đơn mua', exact: true }).click()
  await pick(labelled(page, 'Nhà cung cấp (đã duyệt)'), ncc.id, ncc.code)
  assert.equal(await cell(page, 'SL đặt dòng 1').inputValue(), '50')
  await cell(page, 'SL đặt dòng 1').fill('30')
  await cell(page, 'Đơn giá dòng 1').fill('1000000')
  body = sent(page, /\/create-order$/)
  await page.getByRole('button', { name: 'Lập đơn mua nháp' }).click()
  body = await body
  assert.deepEqual([body.partnerId, body.lines[0].lineNo, body.lines[0].quantity, body.lines[0].unitPrice], [ncc.id, 1, '30', '1000000'])
  await visible(page, 'text=Đã lập đơn mua nháp')
  const after = await api(`/cycles/procurement/requests/${req.id}`)
  assert.deepEqual([after.progress, after.lines[0].ordered, after.lines[0].remaining, after.orders.length], ['Partial', '30', '20', 1])
})
