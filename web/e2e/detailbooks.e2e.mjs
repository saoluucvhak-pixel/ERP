// Đợt 27/12/2026: sổ chi tiết theo mẫu S35, S36, S37, S51, S52, S61, S62, S63.
import test from 'node:test'
import assert from 'node:assert/strict'
import { call, capture, chooseItem, ctx, goScreen, isoToday, labelled, newPartner, open, pick as pickAccount, postedInvoice, postedJournal, printed, saveDownload, stockDoc, stockIn, visible, warehouse } from './lib.mjs'

const D = (accountId, side, amount) => ({ accountId, side, amount }), day = isoToday(), tag = Date.now().toString(36).slice(-5).toUpperCase()
const cells = row => row.locator('td').allTextContents()
const pick = (page, label, value) => page.locator('.toolbar label').filter({ hasText: new RegExp(`^${label}`) }).locator('select').selectOption(value)
const print = async (page, name) => { await page.getByRole('button', { name: 'In', exact: true }).click(); return printed(page, name) }
const total = (page, text) => page.locator('table.book tfoot tr', { hasText: text })
const shot = async (page, name) => { if (process.env.E2E_OUT) await page.screenshot({ path: `${process.env.E2E_OUT}/${name}.png` }) }
async function account(code, name) {
  const found = (await call('GET', '/accounts', null, ctx.preparerToken, ctx.company)).find(a => a.code === code)
  return found?.id ?? (await call('POST', '/accounts', { code, name, parentCode: null, isPostable: true, requiresPartner: false, balanceDisplay: 'Net', openItemNature: 'None', cashKind: 'None', negativeBalancePolicy: 'None' }, await ctx.login('ktt'), ctx.company)).id
}

test('S35, S36, S51, S61: số khớp chứng từ, in đúng mẫu, xuất Excel, bấm dòng mở chứng từ', { timeout: 150_000 }, async () => {
  const kh = await newPartner('Customer'), dam = ctx.item('GOKEO'), capital = await account('4111', 'Vốn góp của chủ sở hữu (thử)')
  await stockIn(dam, '100', '50000000')
  const issue = await stockDoc({ type: 'Issue', warehouseId: await warehouse('K-AVG'), lines: [{ itemId: dam, quantity: '10', counterAccountId: ctx.A('COGS') }] })
  const sale = await postedInvoice({ kind: 'Sales', partnerId: kh.id, invoiceSeries: 'E2E', invoiceNo: tag, invoiceDate: day, postingDate: day, description: `Bán gỗ ${tag}`, lines: [{ stockDocumentId: issue.id, stockLineNo: 1, unitPrice: '900000', vatRate: '10' }] })
  assert.ok(sale.id)
  await postedJournal(`Góp vốn ${tag}`, [D(ctx.A('BANK'), 'D', '7000000'), D(capital, 'C', '7000000')])
  const cost = await postedJournal(`Chi phí ${tag}`, [D(ctx.A('EXP'), 'D', '300000'), D(ctx.A('BANK'), 'C', '300000')])
  await postedJournal(`Nộp thuế ${tag}`, [D(ctx.A('VATOUT'), 'D', '120000'), D(ctx.A('BANK'), 'C', '120000')])

  const page = await open('ktt'); await capture(page); await goScreen(page, 'detailforms')
  await visible(page, 'text=Chọn vật tư, hàng hóa hoặc dịch vụ để xem sổ.')
  await chooseItem(page, labelled(page, 'Vật tư, dịch vụ').locator('input'), 'GOKEO')
  const sold = page.locator('table.book tbody tr', { hasText: tag }); await sold.waitFor(); const line = await cells(sold); assert.deepEqual(line.slice(5), ['10', '900.000', '9.000.000', '', ''])
  assert.match((await cells(total(page, 'Lãi gộp')))[7], /^\d[\d.]*$/); await shot(page, 's35')
  const s35 = await print(page, 's35'); for (const t of ['Mẫu số S35-DN', 'SỔ CHI TIẾT BÁN HÀNG', 'Doanh thu thuần', 'Giá vốn hàng bán', 'Ngày mở sổ']) assert.ok(s35.text.includes(t), t)
  await saveDownload(page, page.getByRole('button', { name: 'Xuất Excel' }), 's35')

  await pick(page, 'Sổ', 'S36-DN'); await visible(page, 'text=Chọn tài khoản chi phí để xem sổ.')
  await pickAccount(page.locator('.toolbar label').filter({ hasText: /^Tài khoản/ }), ctx.A('EXP')); await page.locator('table.book tr', { hasText: cost.number }).waitFor()
  await visible(page, 'text=Các cột chia theo tài khoản đối ứng'); await shot(page, 's36')
  const s36 = await print(page, 's36'); for (const t of ['Mẫu số S36-DN', 'Ghi Nợ Tài khoản EXP', 'Chia ra', 'Ghi Có TK EXP']) assert.ok(s36.text.includes(t), t)

  await pick(page, 'Sổ', 'S51-DN'); await page.locator('table.book tr', { hasText: `Góp vốn ${tag}` }).waitFor(); await shot(page, 's51')
  const s51 = await print(page, 's51'); for (const t of ['Mẫu số S51-DN', 'Thặng dư vốn', 'Có (tăng)']) assert.ok(s51.text.includes(t), t)

  await pick(page, 'Sổ', 'S61-DN'); const paid = page.locator('table.book tr', { hasText: `Nộp thuế ${tag}` }); await paid.waitFor()
  assert.deepEqual((await cells(paid)).slice(3), ['120.000', '']); assert.deepEqual((await cells(page.locator('table.book tbody tr', { hasText: '900.000' }).first())).slice(3), ['', '900.000'])
  const s61 = await print(page, 's61'); assert.ok(s61.text.includes('Mẫu số S61-DN') && s61.text.includes('phương pháp trực tiếp'))
  await paid.click(); await page.locator('h2', { hasText: 'Sổ chi tiết theo mẫu' }).waitFor({ state: 'detached' }); await visible(page, `text=Nộp thuế ${tag}`)
})

test('S37: thẻ của lần tính giá thành, chọn cách chia dở dang', { timeout: 120_000 }, async () => {
  const chief = await ctx.login('ktt'), one = (m, p, b) => call(m, p, b, chief, ctx.company)
  const month = day.slice(0, 7), item = await one('POST', '/items', { code: `TP${tag}`, name: 'Thành phẩm thử', unit: 'MT', inventoryAccountCode: 'INV' }), wip = await account(`WIP${tag}`, 'Dở dang thử')
  const obj = await one('POST', '/production/cost-objects', { code: `SX${tag}`, name: 'Sản xuất thử', itemId: item.id, wipAccountId: wip, plannedUnitCost: '500000' })
  await stockIn(ctx.item('GOKEO'), '100', '50000000')
  await stockDoc({ type: 'Issue', warehouseId: await warehouse('K-AVG'), lines: [{ itemId: ctx.item('GOKEO'), quantity: '10', counterAccountId: wip }] })
  await postedJournal('Lương sản xuất', [D(wip, 'D', '2000000'), D(ctx.A('SAL_GEN'), 'C', '2000000')])
  await stockDoc({ type: 'Receipt', warehouseId: await warehouse('K-AVG'), lines: [{ itemId: item.id, quantity: '10', amount: '5000000', counterAccountId: wip }] })
  const period = (await one('GET', '/periods')).find(p => p.startDate.startsWith(month)), body = { costObjectId: obj.id, periodId: period.id, closingWip: '700000', note: 'Kiểm kê' }
  const seen = await one('POST', '/production/cost-runs/preview', body)
  await one('POST', '/production/cost-runs', { ...body, expectedFingerprint: seen.fingerprint, fingerprint: seen.fingerprint })

  const page = await open('ktt'); await capture(page); await goScreen(page, 'detailforms', undefined, { tab: 'S37-DN' })
  await page.locator('.toolbar label').filter({ hasText: /^Lần tính/ }).locator('select').selectOption({ label: await page.locator('option', { hasText: `SX${tag}` }).first().textContent() })
  const row = n => page.locator('table.book tbody tr').nth(n); await row(3).filter({ hasText: '700.000' }).waitFor()
  assert.equal((await cells(row(3)))[2], ''); await visible(page, 'text=Dở dang chưa chia theo khoản mục')
  await pick(page, 'Chia dở dang', 'Material'); await page.waitForFunction(() => document.querySelectorAll('table.book tbody tr')[3]?.children[2].textContent === '700.000')
  const made = await cells(row(2)), sum = made.slice(2).reduce((a, x) => a + Number(x.replaceAll('.', '').replace(',', '.') || 0), 0); assert.equal(sum, Number(made[1].replaceAll('.', '').replace(',', '.')))
  await shot(page, 's37'); const s37 = await print(page, 's37')
  assert.ok(s37.text.includes('Mẫu số S37-DN') && s37.text.includes('THẺ TÍNH GIÁ THÀNH') && s37.text.includes('Giá thành đơn vị') && !s37.text.includes('Ngày mở sổ'))
})

test('S52: thêm công trình, phân loại chi phí rồi lên sổ', { timeout: 120_000 }, async () => {
  const cip = await account('2412', 'Xây dựng cơ bản (thử)'), v = await postedJournal(`Xây móng ${tag}`, [D(cip, 'D', '5000000'), D(ctx.A('BANK'), 'C', '5000000')])
  const page = await open('ketoan'); await capture(page); await goScreen(page, 'detailforms', undefined, { tab: 'S52-DN' })
  await page.getByRole('button', { name: 'Thêm công trình' }).click(); const box = page.locator('.modal')
  await labelled(box, 'Mã công trình').locator('input').fill(`NX${tag}`); await labelled(box, 'Tên dự án').locator('input').fill('Nhà xưởng thử'); await labelled(box, 'Tổng dự toán').locator('input').fill('9000000')
  await box.getByRole('button', { name: 'Lưu' }).click(); await visible(page, `text=Đã lưu công trình NX${tag}.`)
  await page.getByRole('button', { name: 'Thêm công trình' }).waitFor(); await pick(page, 'Công trình', await page.locator('.toolbar option', { hasText: `NX${tag}` }).first().getAttribute('value'))
  await page.locator('tr', { hasText: v.number }).getByRole('button', { name: 'Phân loại' }).click()
  await box.getByLabel('Công trình 1').selectOption({ label: `NX${tag} – Nhà xưởng thử` }); await box.getByLabel('Số tiền 1').fill('4000000')
  assert.ok(await box.getByRole('button', { name: 'Lưu' }).isDisabled())                       // chưa chia hết số tiền của dòng
  await box.getByRole('button', { name: 'Thêm phần' }).click(); await box.getByLabel('Nội dung 2').selectOption('EquipmentToInstall')
  assert.equal(await box.getByLabel('Số tiền 2').inputValue(), '1.000.000'); await shot(page, 's52-split')
  await box.getByRole('button', { name: 'Lưu' }).click(); await visible(page, `text=Đã phân loại chứng từ ${v.number}.`)
  const line = page.locator('table.book tbody tr', { hasText: v.number }); await line.waitFor()
  assert.deepEqual((await cells(line)).slice(5), ['5.000.000', '4.000.000', '1.000.000', '1.000.000', '', '', '', '']); await shot(page, 's52')
  const s52 = await print(page, 's52'); for (const t of ['Mẫu số S52-DN', 'TB cần lắp', 'Tổng dự toán: 9.000.000', 'từ khởi công']) assert.ok(s52.text.includes(t), t)
})

test('S62, S63: ghi quyết định, số đã hoàn, chặn hoàn quá số được hoàn, hủy dòng; ô tìm mở đúng sổ', { timeout: 120_000 }, async () => {
  const page = await open('ketoan'); await capture(page); await goScreen(page, 'detailforms', undefined, { tab: 'S62-DN' })
  const add = async (button, amount) => { await page.getByRole('button', { name: button }).click(); const box = page.locator('.modal'); await labelled(box, 'Số văn bản').locator('input').fill(`QĐ-${tag}`); await labelled(box, 'Số tiền thuế').locator('input').fill(amount); await box.getByRole('button', { name: 'Lưu' }).click() }
  await add('Ghi số đã hoàn', '500000'); await visible(page, 'text=/lớn hơn số được hoàn/')
  await add('Ghi số được hoàn', '800000'); await visible(page, 'text=Đã ghi số thuế được hoàn 800.000.')
  await add('Ghi số đã hoàn', '500000'); await visible(page, 'text=Đã ghi số thuế đã hoàn 500.000.')
  await total(page, 'Số dư cuối kỳ').filter({ hasText: '300.000' }).waitFor(); await visible(page, 'text=/Tiền hoàn thuế trên sổ cái/'); await shot(page, 's62')
  const s62 = await print(page, 's62'); assert.ok(s62.text.includes('Mẫu số S62-DN') && s62.text.includes('Số thuế GTGT đã hoàn lại') && !s62.text.includes('Hủy dòng'))
  await page.locator('table.book tr', { hasText: 'Nhận tiền hoàn' }).getByRole('button', { name: 'Hủy dòng' }).click(); await page.locator('.modal input').fill('Ghi nhầm'); await page.locator('.modal footer button.primary').click()
  await visible(page, `text=Đã hủy dòng QĐ-${tag}.`); await total(page, 'Số dư cuối kỳ').filter({ hasText: '800.000' }).waitFor()

  const field = page.getByRole('combobox', { name: 'Tìm chức năng' })
  await page.keyboard.press('Control+k'); await field.fill('s63'); await page.locator('.search-list [role=option]').first().filter({ hasText: 'miễn giảm' }).waitFor(); await page.keyboard.press('Enter')
  await page.locator('table.book th', { hasText: 'được miễn giảm' }).waitFor()
})
