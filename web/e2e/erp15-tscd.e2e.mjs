// ERP 15 (rà soát 01/01/2027), phát hiện 1: phương án sửa chữa TSCĐ không được lặng lẽ bỏ dòng vật tư đã có số lượng, đơn giá mà chưa chọn mã.
import test from 'node:test'
import assert from 'node:assert/strict'
import { call, chooseItem, ctx, goScreen, isoToday, open, postedJournal, visible } from './lib.mjs'

test('ERP 15-1: dòng vật tư thiếu mã mà có 2 × 150.000 thì chặn lưu, giữ số đã nhập; chỉ bỏ dòng trống hoàn toàn', { timeout: 90_000 }, async () => {
  const chief = await ctx.login('ktt'), today = isoToday(), code = `E15-${Date.now()}`
  await postedJournal('Mua máy để thử phương án sửa chữa', [{ accountId: ctx.A('FA'), side: 'D', amount: '2000000' }, { accountId: ctx.A('RETAINED'), side: 'C', amount: '2000000' }])
  const line = (await call('GET', `/assets/cost-candidates?accountId=${ctx.A('FA')}`, null, ctx.preparerToken, ctx.company)).find(l => Number(l.lineAmount) - Number(l.assigned) >= 2000000)
  const asset = await call('POST', '/assets', { code, name: 'Máy thử ERP 15', class: 'FixedAsset', assetAccountId: ctx.A('FA'), accumulatedAccountId: ctx.A('FA_ACC'), expenseAccountId: ctx.A('DEP_EXP'), proration: 'FullMonth', residualValue: '0', usefulLifeMonths: 60, inServiceDate: today, costSources: [{ journalLineId: line.journalLineId, amount: '2000000' }] }, ctx.preparerToken, ctx.company)
  await call('POST', `/assets/${asset.id}/activate`, {}, chief, ctx.company)

  const page = await open('ktt')
  const sent = []
  page.on('request', r => { if (r.method() === 'POST' && r.url().endsWith('/api/assets/repairs')) sent.push(r.postDataJSON()) })
  await goScreen(page, 'assetcycle')
  await page.getByRole('button', { name: 'Lập phiếu thi công', exact: true }).click()
  await page.getByLabel('Tài sản thi công').selectOption(asset.id)
  await page.getByLabel('Nội dung thi công').fill('Thay bạc đạn máy thử')
  const add = page.getByRole('button', { name: '+ Thêm vật tư' })
  await add.click(); await add.click(); await add.click()
  await chooseItem(page, page.getByRole('combobox', { name: 'Vật tư 1', exact: true }), 'GOKEO')
  await page.getByLabel('Số lượng vật tư 1').fill('1'); await page.getByLabel('Đơn giá vật tư 1').fill('50000')
  await page.getByLabel('Số lượng vật tư 2').fill('2'); await page.getByLabel('Đơn giá vật tư 2').fill('150000')
  const save = page.getByRole('button', { name: 'Lập phiếu', exact: true })
  await save.click()
  await visible(page, 'text=Vật tư dòng 2: chưa chọn mã vật tư')
  assert.equal(sent.length, 0, 'không được gửi phương án thiếu dòng 300.000 đồng')
  assert.equal(await page.getByLabel('Số lượng vật tư 2').inputValue(), '2', 'số lượng đã nhập phải giữ nguyên')
  assert.match(await page.getByLabel('Đơn giá vật tư 2').inputValue(), /^150[.,]?000$/)

  await chooseItem(page, page.getByRole('combobox', { name: 'Vật tư 2', exact: true }), 'Dăm gỗ (thử)')
  const answered = page.waitForResponse(r => r.request().method() === 'POST' && r.url().endsWith('/api/assets/repairs'))
  await save.click(); assert.ok((await answered).ok())
  await visible(page, 'text=Đã lập phiếu thi công.')
  assert.equal(sent.length, 1)
  assert.deepEqual(sent[0].materials.map(m => [m.itemId, m.quantity, m.unitPrice]), [[ctx.item('GOKEO'), '1', '50000'], [ctx.item('DAM'), '2', '150000']], 'dòng ba trống hoàn toàn thì bỏ')
  const made = (await call('GET', '/assets/repairs', null, chief, ctx.company)).filter(r => r.assetId === asset.id)
  assert.equal(made.length, 1)
  assert.equal(made[0].materials.length, 2)
})
