import test from 'node:test'
import assert from 'node:assert/strict'
import { call, ctx, stockIn, open, goScreen } from './lib.mjs'

test('ERP34: không ghép nhãn lọc mới với phiếu cũ và nhật ký xuất không đổi phiên bản', async () => {
  const d = await stockIn(ctx.item('GOKEO'), '100', '50000000')
  const p = await open('ktt')
  await goScreen(p, 'stock', undefined, { stockTab: 'docs' })
  const row = p.getByText(d.number, { exact: true }).first()
  await row.waitFor()
  const q = p.getByLabel('Tìm trong phiếu kho', { exact: true })
  const excel = p.getByRole('button', { name: 'Xuất Excel', exact: true }).first()
  const print = p.getByRole('button', { name: 'In', exact: true }).first()
  await q.fill('ZZZNOHIT33')
  assert.ok(await excel.isDisabled())
  assert.ok(await print.isDisabled())
  await row.waitFor({ state: 'hidden' })
  await q.fill('')
  await row.waitFor()
  const token = await ctx.login('ktt')
  const version = async () => (await call('GET', '/exports/version', null, ctx.preparerToken, ctx.company)).version
  const before = await version()
  await call('POST', '/exports', { fileName: 'test', sheet: 'test', rows: 1, sensitive: false }, token, ctx.company)
  assert.equal(await version(), before)
  await p.evaluate(() => { window.print = () => { window.captured = document.querySelector('.print-sheet')?.textContent } })
  let resume
  const pending = new Promise(resolve => { resume = resolve })
  await p.route('**/exports/version*', async route => { await pending; await route.continue() }, { times: 1 })
  await print.click()
  try {
    await q.fill('ZZZNOHIT33')
    await row.waitFor({ state: 'hidden' })
  } finally { resume() }
  await p.waitForFunction(() => !!window.captured)
  const content = await p.evaluate(() => window.captured)
  assert.ok(content.includes(d.number))
  assert.ok(!content.includes('ZZZNOHIT33'))
})

test('ERP34: đổi kỳ ẩn kết quả và nút xuất báo cáo dịch vụ cũ', async () => {
  const p = await open('ktt')
  await goScreen(p, 'services', 'Sales')
  const panel = p.locator('section.panel').filter({ hasText: 'Báo cáo doanh thu dịch vụ' })
  await panel.getByRole('button', { name: 'Xem', exact: true }).click()
  const result = panel.getByText('Theo dịch vụ', { exact: true })
  await result.waitFor()
  await p.getByText('Dịch vụ đã nghiệm thu còn có thể lập hóa đơn', { exact: true }).waitFor()
  await panel.getByLabel('Từ ngày').fill('2020-01-01')
  await result.waitFor({ state: 'hidden' })
  assert.equal(await panel.getByRole('button', { name: 'Xuất Excel' }).count(), 0)
})
