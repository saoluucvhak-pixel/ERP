// TSCĐ, công cụ dụng cụ, chi phí trả trước là ba tab riêng, không trộn thẻ của nhau; lập thẻ chi phí trả trước từ bút toán đã ghi, phần mềm tính đúng số mỗi tháng.
import assert from 'node:assert/strict'
import { mkdirSync } from 'node:fs'
import path from 'node:path'
import { test } from 'node:test'
import { call, ctx, isoToday, open, openTab, pick, postedJournal, visible } from './lib.mjs'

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
  await form.locator('label', { hasText: /^Mã/ }).locator('input').fill(code)
  await form.locator('label', { hasText: /^Tên/ }).locator('input').fill('Bảo hiểm cháy nổ nhà kho')
  await form.getByLabel('Hợp đồng trả trước').fill('BH-2026/15')
  await pick(form.getByRole('combobox', { name: 'TK chi phí trả trước' }), ctx.A('PREPAID'))
  await pick(form.getByRole('combobox', { name: 'TK chi phí', exact: true }), ctx.A('EXP'))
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
  // Thẻ đã ghi tăng: sửa thông tin phải có lý do, giá trị cũ còn trong lịch sử.
  await row.first().getByRole('button', { name: 'Loại, thông tin' }).click()
  await boss.getByLabel('Hợp đồng trả trước').fill('BH-2026/16')
  await boss.getByLabel('Lý do sửa thông tin thẻ').fill('Đổi số đơn bảo hiểm')
  await boss.locator('.modal').getByRole('button', { name: 'Lưu' }).click()
  await visible(boss, `text=Đã lưu loại và thông tin của ${code}`)
  await row.first().getByRole('button', { name: 'Loại, thông tin' }).click()
  await visible(boss, 'text=Giá trị trước lần sửa đầu tiên')
  await shot(boss, 'lich-su-thong-tin-the')
  await boss.locator('.modal').getByRole('button', { name: 'Đóng' }).first().click()
  await openTab(boss, 'Khấu hao, phân bổ')
  await boss.getByRole('button', { name: 'Đối chiếu', exact: true }).click()
  await boss.getByRole('button', { name: /^Từng thẻ TK/ }).first().click()
  await boss.getByRole('table', { name: 'Số theo từng thẻ' }).waitFor()
  await boss.getByRole('button', { name: 'Lập cầu nối đầu kỳ – cuối kỳ' }).click()
  await boss.getByRole('table', { name: 'Cầu nối số dư theo thẻ' }).waitFor()
  await boss.getByRole('button', { name: 'Chi tiết theo thẻ' }).click()
  await boss.getByRole('table', { name: 'Chi phí chi tiết theo thẻ' }).waitFor()
  await shot(boss, 'doi-chieu-theo-the')
})

test('Ba tab riêng: mỗi thẻ chỉ ở tab của nó; đổi loại thì chuyển tab; việc chờ ghi tăng đếm đúng tab', { timeout: 120_000 }, async () => {
  const tag = Date.now(), body = { proration: 'FullMonth', residualValue: '0', usefulLifeMonths: 12, inServiceDate: isoToday() }
  const card = async (code, account, more) => {
    const buy = await postedJournal(`Mua ${code}`, [{ accountId: ctx.A(account), side: 'D', amount: '6000000' }, { accountId: ctx.A('RETAINED'), side: 'C', amount: '6000000' }])
    const line = (await api(`/assets/cost-candidates?accountId=${ctx.A(account)}`)).find(c => c.voucherNumber === buy.number)
    return call('POST', '/assets', { ...body, code, name: `Thẻ ${code}`, assetAccountId: ctx.A(account), costSources: [{ journalLineId: line.journalLineId, amount: '6000000' }], ...more }, ctx.preparerToken, ctx.company)
  }
  const [ts, cc, tt] = [`TS${tag}`, `CC${tag}`, `TT${tag}`]
  await card(ts, 'FA', { class: 'FixedAsset', accumulatedAccountId: ctx.A('FA_ACC'), expenseAccountId: ctx.A('DEP_EXP') })
  await card(cc, 'PREPAID', { class: 'Tool', expenseAccountId: ctx.A('EXP'), allocation: { kind: 'Tool', quantity: '2', quantityUnit: 'cái' } })
  await card(tt, 'PREPAID', { class: 'Tool', expenseAccountId: ctx.A('EXP'), allocation: { kind: 'Prepaid' } })
  const queue = Object.fromEntries((await api('/cycles/home/work-queue')).map(w => [w.screen, w.count]))
  for (const s of ['assets', 'tools', 'prepaid']) assert.ok(queue[s] >= 1, s)
  const page = await open('ktt')
  await page.setViewportSize({ width: 1366, height: 768 })
  await page.locator('.sidebar > button', { hasText: 'Tài sản, CCDC' }).click()
  await shot(page, 'so-do-tai-san')
  const here = async (tab, mine) => {
    await openTab(page, tab)
    await page.locator('main tr', { hasText: mine }).first().waitFor()
    for (const other of [ts, cc, tt].filter(c => c !== mine)) assert.equal(await page.locator('main table').first().locator('tr', { hasText: other }).count(), 0, `${other} không được hiện ở ${tab}`)
    await shot(page, `tab-${tab.replaceAll(' ', '-')}`)
  }
  await here('Tài sản cố định', ts); await here('Chi phí trả trước', tt); await here('Công cụ dụng cụ', cc)
  // Xếp nhầm loại: sửa loại thì thẻ rời tab này sang tab kia.
  await page.locator('main tr', { hasText: cc }).first().getByRole('button', { name: 'Loại, thông tin' }).click()
  await page.getByLabel('Loại phân bổ').selectOption('Prepaid')
  await page.locator('.modal').getByRole('button', { name: 'Lưu' }).click()
  await visible(page, 'text=Thẻ đã chuyển sang tab Chi phí trả trước')
  await page.locator('main table').first().locator('tr', { hasText: cc }).waitFor({ state: 'detached' })
  await openTab(page, 'Chi phí trả trước'); await page.locator('main tr', { hasText: cc }).first().waitFor()
  await openTab(page, 'Khấu hao, phân bổ'); await visible(page, 'text=Chạy theo kỳ')
  await shot(page, 'tab-khau-hao')
})
