// Màn Đối chiếu dữ liệu: chạy toàn bộ, lọc mục lệch, mở chi tiết, nhảy tới đúng chứng từ, quay lại thì chạy lại; nút mở từ Kỳ kế toán và Tổng quan; xuất biên bản.
import assert from 'node:assert/strict'
import { mkdirSync } from 'node:fs'
import { test } from 'node:test'
import { call, ctx, goScreen, isoToday, newPartner, open, openTab, postedJournal, stockDoc, stockIn, warehouse } from './lib.mjs'

const outDir = process.env.E2E_OUT
if (outDir) mkdirSync(outDir, { recursive: true })
async function newItem() {
  const code = `DC${Date.now().toString(36).slice(-6)}`.toUpperCase(), chief = await ctx.login('ktt')
  await call('POST', '/items', { code, name: `Hàng thử ${code}`, unit: 'kg', inventoryAccountCode: 'INV', tracksDryness: false }, chief, ctx.company)
  return (await call('GET', '/items', null, chief, ctx.company)).find(i => i.code === code)
}
const money = s => s.replace(/\s/g, '')
const runAll = async page => { await page.getByRole('button', { name: 'Chạy đối chiếu toàn bộ' }).click(); await page.locator('[aria-label="Tóm tắt đối chiếu"]').waitFor() }
const itemRow = (page, title) => page.locator('main .scroll > table.grid').first().locator('> tbody > tr').filter({ has: page.getByRole('button', { name: title }) }).first()

test('Chạy đối chiếu, lọc mục lệch, mở chi tiết và nhảy tới đúng chứng từ gây lệch', { timeout: 150_000 }, async () => {
  // Cố ý ghi thẳng vào tài khoản tồn kho: sổ kho không có, sổ cái có 1.234.000.
  const stray = await postedJournal('Ghi thẳng tồn kho', [{ accountId: ctx.A('INV'), side: 'D', amount: '1234000' }, { accountId: ctx.A('RETAINED'), side: 'C', amount: '1234000' }])
  const page = await open('ktt')
  await openTab(page, 'Đối chiếu dữ liệu').catch(() => goScreen(page, 'reconciliation'))
  await runAll(page)
  const main = page.locator('main')
  assert.match(await main.locator('[aria-label="Tóm tắt đối chiếu"]').innerText(), /mục khớp[\s\S]*mục chênh lệch[\s\S]*mục cảnh báo[\s\S]*chuyển kỳ/)
  await main.getByRole('button', { name: /^Tất cả \(14\)/ }).waitFor()
  await main.getByRole('button', { name: /^Chỉ xem mục lệch/ }).click()
  assert.equal(await main.locator('td', { hasText: /^Khớp$/ }).count(), 0)
  const stock = itemRow(page, 'Kho và sổ cái')
  assert.match(await stock.innerText(), /Chênh lệch/)
  await stock.getByRole('button').click()
  const detail = main.getByRole('table', { name: 'Chi tiết Kho và sổ cái' })
  const row = detail.locator('tbody tr', { hasText: stray.number })
  assert.match(money(await row.innerText()), /1\.234\.000/)
  assert.ok(Number(await stock.locator('td').nth(2).innerText()) >= 1, 'cột Chứng từ lệch')
  if (outDir) await page.screenshot({ path: `${outDir}/doi-chieu.png`, fullPage: false })
  await row.getByRole('button', { name: 'Đi tới xử lý' }).click()
  await page.locator('.module-tabs [aria-selected=true]', { hasText: 'Chứng từ kế toán' }).waitFor()
  await page.locator('main', { hasText: 'Ghi thẳng tồn kho' }).waitFor()

  // Xử lý xong quay lại: bộ lọc và mục đang mở còn nguyên, số được chạy lại.
  const chief = await ctx.login('ktt'), now = await call('GET', `/vouchers/${stray.id}`, null, chief, ctx.company)
  await call('POST', `/vouchers/${stray.id}/reverse?rowVersion=${now.rowVersion}`, { reversalDate: isoToday(), reason: 'Ghi nhầm' }, chief, ctx.company)
  await goScreen(page, 'reconciliation')
  await main.locator('[aria-label="Tóm tắt đối chiếu"]').waitFor()
  assert.equal(await main.getByRole('button', { name: /^Chỉ xem mục lệch/ }).getAttribute('aria-pressed'), 'true')
  assert.equal(await main.locator('tr', { hasText: stray.number }).count(), 0)
})

test('Hàng giao chưa lập hóa đơn: nằm ở nhóm chờ xử lý, mở đúng phiếu xuất; xuất biên bản Excel', { timeout: 150_000 }, async () => {
  const item = await newItem(), customer = await newPartner('Customer')
  await stockIn(item.id, '10', '1000000')
  const out = await stockDoc({ type: 'Issue', warehouseId: await warehouse('K-AVG'), partnerId: customer.id, lines: [{ itemId: item.id, quantity: '4', amount: null, counterAccountId: ctx.A('COGS') }] })
  const page = await open('ktt'), main = page.locator('main')
  await goScreen(page, 'reconciliation')
  await runAll(page)
  await main.getByRole('button', { name: /^Chờ xử lý, chuyển kỳ/ }).click()
  await itemRow(page, 'Bán hàng, xuất kho và hóa đơn bán').getByRole('button').click()
  const row = main.getByRole('table', { name: /^Chi tiết Bán hàng/ }).locator('tbody tr', { hasText: out.number })
  assert.match(await row.innerText(), /4/)
  const download = page.waitForEvent('download')
  await main.getByRole('button', { name: 'Xuất Excel' }).click()
  assert.match((await download).suggestedFilename(), /Bien_ban_doi_chieu.*\.xlsx$/)
  await row.getByRole('button', { name: 'Đi tới xử lý' }).click()
  await page.locator('.module-tabs [aria-selected=true]', { hasText: 'Kho' }).waitFor()
  await page.locator('main', { hasText: out.number }).waitFor()
})

test('Mở từ Tổng quan và từ bảng kiểm đóng kỳ: đúng kỳ, tự chạy', { timeout: 120_000 }, async () => {
  const page = await open('ktt'), main = page.locator('main')
  // Danh sách kỳ về chậm: bấm ngay khi vừa mở Tổng quan vẫn phải mang đúng kỳ sang và tự chạy.
  await page.route(/\/periods$/, async r => { await new Promise(ok => setTimeout(ok, 1500)); await r.continue() })
  await goScreen(page, 'home')
  await main.getByRole('button', { name: 'Đối chiếu dữ liệu' }).click()
  await main.locator('[aria-label="Tóm tắt đối chiếu"]').waitFor()
  await page.unrouteAll({ behavior: 'wait' })   // còn yêu cầu đang bị giữ chậm thì đợi nó đi xong, nếu không nó được trả lời hai lần
  await goScreen(page, 'periods')
  await main.getByRole('button', { name: 'Bảng kiểm và khóa sổ' }).first().click()
  const jump = main.getByRole('button', { name: /^Đối chiếu dữ liệu kỳ \d+$/ })
  const no = (await jump.innerText()).match(/\d+/)[0]
  await jump.click()
  assert.match(await main.locator('[aria-label="Tóm tắt đối chiếu"]').innerText(), new RegExp(`Kỳ ${no}:`))
})

test('Ô tìm chức năng mở màn đối chiếu và hộp đổi mật khẩu', { timeout: 90_000 }, async () => {
  const page = await open('ktt'), field = page.getByRole('combobox', { name: 'Tìm chức năng' })
  const find = async (text, id) => { await page.keyboard.press('Control+k'); await field.fill(text); await page.locator(`.search-list [role=option][aria-selected=true][data-id="${id}"]`).waitFor(); await page.keyboard.press('Enter'); await field.waitFor({ state: 'detached' }) }
  for (const text of ['doi chieu', 'ra soat', 'dcdl']) { await goScreen(page, 'vouchers'); await find(text, 'dc-lien-ph'); await page.getByRole('button', { name: 'Chạy đối chiếu toàn bộ' }).waitFor() }
  await find('mat khau', 'mat-khau'); await page.getByRole('dialog', { name: /mật khẩu/i }).waitFor()
  assert.equal(await page.getByRole('button', { name: 'Chạy đối chiếu toàn bộ' }).count(), 1, 'hộp mở đè lên màn đang đứng')
  await page.close()
})

test('Đối chiếu tại một ngày: chứng từ ghi sau ngày đó không vào kết quả', { timeout: 120_000 }, async () => {
  const day = isoToday(), first = `${day.slice(0, 8)}01`
  const stray = await postedJournal('Ghi thẳng tồn kho sau ngày xem', [{ accountId: ctx.A('INV'), side: 'D', amount: '777000' }, { accountId: ctx.A('RETAINED'), side: 'C', amount: '777000' }])
  const page = await open('ktt'), main = page.locator('main')
  await goScreen(page, 'reconciliation')
  await main.locator('label', { hasText: /^Kỳ kế toán/ }).locator('select').selectOption('day')
  const at = main.getByLabel('Tại ngày')
  await at.fill(day); await runAll(page)
  const stock = itemRow(page, 'Kho và sổ cái'); await stock.getByRole('button').click()
  await main.locator('tr', { hasText: stray.number }).last().waitFor()
  if (outDir) await page.screenshot({ path: `${outDir}/doi-chieu-tai-ngay.png` })
  if (day !== first) {
    await at.fill(first); await runAll(page)
    assert.equal(await main.locator('tr', { hasText: stray.number }).count(), 0)
  }
  await page.close()
})
