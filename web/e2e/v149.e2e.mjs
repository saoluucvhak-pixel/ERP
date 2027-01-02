// Đợt 26/12/2026: các màn bảng dữ liệu báo cáo có bộ lọc thông minh; báo cáo không còn chữ Công báo.
import test from 'node:test'
import assert from 'node:assert/strict'
import { call, capture, ctx, goScreen, isoToday, newPartner, open, postedInvoice, postedJournal, printed, saveDownload, stockIn, visible } from './lib.mjs'

const D = (account, side, amount, partnerId) => ({ accountId: ctx.A(account), side, amount, partnerId })
const cells = row => row.locator('td').allTextContents()
const search = (page, text) => page.locator('.smart-filter input[type=search]').fill(text)
const pick = (page, label, value) => page.getByLabel(`Lọc theo ${label}`).selectOption(value)
const shot = async (page, name) => { if (process.env.E2E_OUT) await page.screenshot({ path: `${process.env.E2E_OUT}/${name}.png` }) }

test('Dữ liệu bút toán: tự tải, tìm không dấu, chọn tài khoản, sắp xếp, cộng theo nhóm, in và xuất đúng phần đã lọc, bấm dòng mở chứng từ', { timeout: 120_000 }, async () => {
  const kh = await newPartner('Customer'), tag = `Dữ liệu bảng ${Date.now()}`
  const v = await postedJournal(tag, [D('AR', 'D', '1500000', kh.id), D('REV', 'C', '1500000')])
  await postedJournal(tag, [D('AR', 'D', '2500000', kh.id), D('REV', 'C', '2500000')])
  const page = await open('ktt'); await capture(page)
  await goScreen(page, 'dataentries')
  // Bảng chỉ hiện 200 dòng đầu; các ca chạy song song cũng ghi bút toán cùng ngày nên dòng của ca này có thể nằm sau dòng 200. Lọc trước rồi mới tìm dòng.
  await search(page, tag.replace('Dữ liệu bảng', 'du lieu bang'))
  await page.waitForFunction(() => /^4\//.test(document.querySelector('.sf-count').textContent))
  await visible(page, `text=${tag}`)
  await pick(page, 'tài khoản', 'AR')
  const body = page.locator('table.grid tbody tr')
  assert.equal(await body.count(), 2)
  assert.equal((await cells(page.locator('tfoot tr')))[7], '4.000.000')
  const heading = page.getByRole('button', { name: /^Nợ/ }); await heading.click(); await heading.click()
  assert.deepEqual([(await cells(body.first()))[7], (await cells(body.last()))[7]], ['2.500.000', '1.500.000'])
  await shot(page, 'bang-but-toan')
  await page.getByRole('button', { name: 'In', exact: true }).click()
  const paper = await printed(page, 'bang-but-toan')
  assert.ok(paper.text.includes('Chỉ gồm 2 trên') && paper.text.includes('4.000.000') && !paper.text.includes('Mẫu số S'))
  await saveDownload(page, page.getByRole('button', { name: 'Xuất Excel' }), 'bang-but-toan')
  await pick(page, 'tài khoản', ''); await pick(page, 'cộng theo', 'accountCode')
  assert.deepEqual((await body.allTextContents()).length, 2)
  assert.deepEqual(await cells(body.filter({ hasText: 'REV' })), ['REV', '2', '', '4.000.000'])
  await pick(page, 'cộng theo', '')
  await body.filter({ hasText: v.number }).first().click()
  await visible(page, `text=${v.number}`)
  assert.equal(await page.locator('h2', { hasText: 'Dữ liệu bút toán' }).count(), 0)

  await goScreen(page, 'datapartners')
  await search(page, kh.code)
  await page.waitForFunction(() => /^1\//.test(document.querySelector('.sf-count').textContent))
  const partner = await cells(body.first()); assert.deepEqual([partner[3], partner[6], partner[8]], ['Phải thu', '4.000.000', '4.000.000'])
  await goScreen(page, 'dataaging'); await search(page, kh.code)
  await page.waitForFunction(() => /^1\//.test(document.querySelector('.sf-count').textContent))
  assert.equal((await cells(body.first())).at(-1), '4.000.000')
})

test('Các màn bảng dữ liệu còn lại mở được, số tổng khớp báo cáo gốc', { timeout: 120_000 }, async () => {
  const chief = await ctx.login('ktt'), day = isoToday(), kh = await newPartner('Customer'), one = `TS${kh.code}`
  await stockIn(ctx.item('DAMSX'), '5', '7500000')
  await postedInvoice({ kind: 'Sales', partnerId: kh.id, invoiceSeries: 'E2E', invoiceNo: kh.code, invoiceDate: day, postingDate: day, description: 'Hóa đơn bảng dữ liệu', lines: [{ quantity: '1', unitPrice: '3000000', vatRate: '10', accountId: ctx.A('SALESREV'), basis: 'Quantity' }] })
  const line = (await call('GET', `/assets/cost-candidates?accountId=${ctx.A('FA')}`, null, ctx.preparerToken, ctx.company))[0]
  const asset = await call('POST', '/assets', { code: one, name: 'Máy bảng dữ liệu', class: 'FixedAsset', assetAccountId: ctx.A('FA'), accumulatedAccountId: ctx.A('FA_ACC'), expenseAccountId: ctx.A('DEP_EXP'), proration: 'FullMonth', residualValue: '0', usefulLifeMonths: 60, inServiceDate: day, costSources: [{ journalLineId: line.journalLineId, amount: '1000000' }] }, ctx.preparerToken, ctx.company)
  await call('POST', `/assets/${asset.id}/activate`, {}, chief, ctx.company)
  await call('POST', '/report-definitions', { code: 'B02-THU', name: 'Kết quả thử', category: 'Kiểm thử', legalReference: null, lines: [{ code: '01', name: 'Doanh thu thử', formula: 'MOV_C(SALESREV)', indent: 0, bold: false, note: null }], checks: [] }, chief, ctx.company)
  const page = await open('ktt'), row = {}
  for (const [s, find] of [['dataaccounts', 'SALESREV'], ['datastock', 'DAMSX'], ['datainvoices', kh.code], ['dataassets', one], ['dataforms', 'Doanh thu thử']]) {
    await goScreen(page, s)
    // Hóa đơn, tài sản của mọi ca dồn vào một bảng, có thể quá 200 dòng đang hiện: lọc theo mã của ca này trước.
    if (s === 'datainvoices' || s === 'dataassets') await search(page, find)
    const r = page.locator('table.grid tbody tr', { hasText: find }).first(); await r.waitFor()
    row[s] = await cells(r); assert.equal(await page.locator('.msg.error').count(), 0, s); await shot(page, s)
  }
  assert.deepEqual([row.datainvoices[2], row.datainvoices[7], row.datainvoices[8], row.datainvoices[9]], ['Bán ra', '10', '3.000.000', '300.000'])
  assert.deepEqual([row.dataassets[2], row.dataassets[3], row.dataassets[6], row.dataassets[7], row.dataassets[9]], ['TSCĐ', 'Đang dùng', '60', '1.000.000', '1.000.000'])
  // Các ca khác trong cùng lần chạy cũng nhập vật tư này: so với báo cáo gốc, không so số cố định.
  const read = path => call('GET', `${path}?from=${day.slice(0, 8)}01&to=${day}`, null, ctx.preparerToken, ctx.company), vn = v => { const [a, b] = v.split('.'); return a.replace(/\B(?=(\d{3})+(?!\d))/g, '.') + (b ? `,${b}` : '') }
  const stock = (await read('/reports/inventory-summary')).find(x => x.itemCode === 'DAMSX' && x.warehouseCode === row.datastock[0]), sales = (await read('/reports/trial-balance')).rows.find(x => x.accountCode === 'SALESREV')
  assert.ok(Number(stock.inQty) >= 5 && Number(sales.periodCredit) >= 3000000)
  assert.deepEqual([row.datastock[7], row.datastock[8], row.datastock[11], row.datastock[12]], [stock.inQty, stock.inValue, stock.closingQty, stock.closingValue].map(vn))
  assert.deepEqual([row.dataforms[0], row.dataforms[1], row.dataforms[3], row.dataforms[5]], ['B02-THU', '01', vn(sales.periodCredit), 'Chưa xác minh'])
  await goScreen(page, 'dataaccounts'); await page.locator('tfoot').waitFor()
  const t = isoToday(), tb = await call('GET', `/reports/trial-balance?from=${t.slice(0, 8)}01&to=${t}`, null, ctx.preparerToken, ctx.company)
  const foot = await cells(page.locator('tfoot tr'))
  assert.deepEqual([foot[5], foot[6]].map(x => x.replaceAll('.', '')), [tb.totals.totalPeriodDebit, tb.totals.totalPeriodCredit])
  await page.getByRole('button', { name: 'Tất cả ngày' }).click(); await page.locator('tfoot').waitFor()
  assert.equal(await page.locator('.msg.error').count(), 0)
})

test('Mẫu báo cáo tài chính: màn hình không còn chữ Công báo', { timeout: 120_000 }, async () => {
  const chief = await ctx.login('ktt')
  const def = await call('POST', '/report-definitions', { code: 'E2ECB', name: 'Mẫu có căn cứ', category: 'Kiểm thử', legalReference: 'Phụ lục IV TT 99/2025/TT-BTC (Công báo 1579+1580)', lines: [{ code: '10', name: 'Tiền', formula: 'BAL_D(CASH)', indent: 0, bold: false, note: 'Lấy số (Công báo 1581+1582)' }], checks: [] }, chief, ctx.company)
  const page = await open('ktt'); await capture(page)
  await goScreen(page, 'reports')
  await page.locator('label:has-text("Mẫu") select').first().selectOption(def.id)
  await page.getByRole('button', { name: 'Chạy', exact: true }).click()
  await visible(page, 'text=Phụ lục IV TT 99/2025/TT-BTC')
  assert.ok(!/công báo/i.test(await page.locator('body').innerText()))
  await page.getByRole('button', { name: 'In', exact: true }).first().click()
  assert.ok(!/công báo/i.test((await printed(page, 'khong-cong-bao')).text))
})
