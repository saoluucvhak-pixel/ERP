// Chi phí trả trước: thấy ngay ở Thêm nhanh, sơ đồ và màn Tài sản; lập thẻ từ bút toán đã ghi, phần mềm tính đúng số mỗi tháng.
import assert from 'node:assert/strict'
import { mkdirSync } from 'node:fs'
import path from 'node:path'
import { test } from 'node:test'
import { call, ctx, isoToday, open, postedJournal, visible } from './lib.mjs'

const api = path => call('GET', path, null, ctx.preparerToken, ctx.company)
const shot = async (page, name) => { if (process.env.E2E_OUT) { mkdirSync(process.env.E2E_OUT, { recursive: true }); await page.screenshot({ path: path.join(process.env.E2E_OUT, `${name}.png`) }) } }
const panel = page => page.locator('section.panel', { has: page.locator('h3', { hasText: 'Chi phí trả trước mới' }) })

test('Thêm nhanh → Chi phí trả trước: lập thẻ, ghi tăng, xem trước đúng số mỗi tháng', { timeout: 120_000 }, async () => {
  const code = `BH${Date.now()}`
  const buy = await postedJournal(`Bảo hiểm kho ${code}`, [{ accountId: ctx.A('PREPAID'), side: 'D', amount: '12000000' }, { accountId: ctx.A('AP'), side: 'C', amount: '12000000', partnerId: ctx.P('NCC01') }])
  const page = await open('ketoan')
  await page.click('.quick-add-btn')
  await page.locator('.quick-group [role=menuitem]', { hasText: 'Chi phí trả trước' }).click()
  const form = panel(page); await form.waitFor()
  assert.equal(await form.locator('label', { hasText: /^Loại/ }).locator('select').inputValue(), 'Prepaid')
  await form.locator('label', { hasText: /^Mã/ }).locator('input').fill(code)
  await form.locator('label', { hasText: /^Tên/ }).locator('input').fill('Bảo hiểm cháy nổ nhà kho')
  await form.getByLabel('Hợp đồng trả trước').fill('BH-2026/15')
  await form.getByLabel('TK chi phí trả trước').selectOption(ctx.A('PREPAID'))
  await form.getByLabel('TK chi phí', { exact: true }).selectOption(ctx.A('EXP'))
  assert.equal(await form.getByLabel('Số tháng phân bổ').inputValue(), '', 'không điền sẵn thời hạn của TSCĐ')
  await form.getByLabel('Số tháng phân bổ').fill('12')
  await form.locator(`[aria-label="Chọn ${buy.number}"]`).check()
  await shot(page, 'chi-phi-tra-truoc-form')
  await form.getByRole('button', { name: 'Lưu nháp' }).click()
  await visible(page, `text=Đã lập thẻ ${code}`)
  // Người khác ghi tăng (người lập không tự duyệt thẻ của mình).
  const boss = await open('ktt'); await boss.locator('.sidebar > button', { hasText: 'Tài sản, CCDC' }).click(); await boss.locator('.flow-node', { hasText: 'Chi phí trả trước' }).click()
  const row = boss.locator('tr', { hasText: code }); await row.first().waitFor()
  await row.first().getByRole('button', { name: 'Ghi tăng' }).click()
  await visible(boss, `text=Đã ghi tăng ${code}`)
  await shot(boss, 'chi-phi-tra-truoc-danh-sach')
  const card = (await api(`/assets?asOf=${isoToday()}`)).find(a => a.code === code)
  assert.deepEqual([card.kind, card.contractRef, card.status], ['Prepaid', 'BH-2026/15', 'Active'])
  const month = isoToday().slice(0, 7), period = (await api('/periods')).find(p => p.startDate.startsWith(month))
  const line = (await api(`/assets/depreciation-preview?periodId=${period.id}`)).rows.find(r => r.code === code)
  assert.equal(Number(line.amount), 1000000)
})

test('Sơ đồ Tài sản, CCDC → Chi phí trả trước: danh sách lọc sẵn, có nút thêm; đổi loại đổi đúng ô nhập', { timeout: 120_000 }, async () => {
  const page = await open('ktt')
  await page.setViewportSize({ width: 1366, height: 768 })
  await page.locator('.sidebar > button', { hasText: 'Tài sản, CCDC' }).click()
  await shot(page, 'so-do-tai-san')
  await page.locator('.flow-node', { hasText: 'Chi phí trả trước' }).click()
  await page.waitForFunction(() => [...document.querySelectorAll('main select')].some(s => s.value === 'Prepaid'))
  await page.getByRole('button', { name: 'Thêm chi phí trả trước' }).click()
  await panel(page).waitFor()
  await panel(page).locator('label', { hasText: /^Loại/ }).locator('select').selectOption('FixedAsset')
  const card = page.locator('section.panel', { has: page.locator('h3', { hasText: 'Thẻ tài sản mới' }) })
  await card.getByLabel('TK hao mòn').waitFor()
  assert.equal(await card.getByLabel('Hợp đồng trả trước').count(), 0)
  await card.locator('label', { hasText: /^Loại/ }).locator('select').selectOption('Tool')
  await card.getByLabel('Số lượng CCDC').waitFor()
  await card.locator('label', { hasText: /^Loại/ }).locator('select').selectOption('Prepaid')
})
