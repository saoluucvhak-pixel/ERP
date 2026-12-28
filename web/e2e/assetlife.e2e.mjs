// Đợt TSCĐ 27/12/2026, luồng xuyên phân hệ trên một công ty riêng (khấu hao, kết chuyển, giá thành không lẫn với test khác):
// mua TSCĐ → mua bảo hiểm gắn thẻ 242 → hỏng hóc, phiếu sửa chữa xuất vật tư và gắn hóa đơn sửa chữa → danh sách TSCĐ hiện đúng số lần sửa, chi phí sửa khớp sổ, trạng thái bảo hiểm
// → chạy khấu hao → phân bổ 627 cho hai sản phẩm → tính giá thành.
import assert from 'node:assert/strict'
import { test } from 'node:test'
import { WEB, addUser, answerConfirms, browser, call, chooseItem, ctx, goScreen, isoToday, opened, visible } from './lib.mjs'

const PW = 'E2e-Tai-San-1'
const addDays = (iso, n) => { const d = new Date(`${iso}T00:00:00Z`); d.setUTCDate(d.getUTCDate() + n); return d.toISOString().slice(0, 10) }
const button = (scope, name) => scope.getByRole('button', { name, exact: true })

test('Mua TSCĐ, bảo hiểm 242, sửa chữa gắn hóa đơn, hồ sơ 360 độ, khấu hao, phân bổ 627 cho hai sản phẩm, giá thành', { timeout: 300_000 }, async () => {
  const today = isoToday(), year = today.slice(0, 4), tag = Date.now().toString(36).slice(-5).toUpperCase(), code = `TS${tag}`
  const [lap, duyet] = [`lap${tag}`.toLowerCase(), `duyet${tag}`.toLowerCase()]
  const admin = await ctx.login('admin')
  const regimeVersionId = (await call('POST', '/admin/regime-versions', { regimeCode: 'TT99', regimeName: 'Chế độ kế toán doanh nghiệp', versionCode: `TS${tag}`, effectiveFrom: '2020-01-01', effectiveTo: null, sources: [{ ruleGroup: 'BCTC', documentNo: 'TT99', issuedDate: null, article: null, url: null }] }, admin)).id
  const company = (await call('POST', '/admin/companies', { code, name: 'Công ty thử tài sản', taxCode: null, functionalCurrency: 'VND', regimeVersionId }, admin)).id
  for (const userName of [lap, duyet]) {
    const userId = await addUser(admin, userName, userName, PW)
    for (const roleCode of ['ADMIN', 'CHIEF_ACCOUNTANT']) await call('POST', '/admin/grants', { userId, companyId: company, roleCode }, admin)
  }
  const token = async userName => (await call('POST', '/auth/login', { userName, password: PW })).token
  const [t1, t2] = [await token(lap), await token(duyet)], one = (m, p, b) => call(m, p, b, t1, company), two = (m, p, b) => call(m, p, b, t2, company)
  await one('POST', '/fiscal-years', { code: year, startDate: `${year}-01-01`, endDate: `${year}-12-31` })
  const A = {}
  for (const [accountCode, name, extra] of [['211', 'TSCĐ hữu hình'], ['2141', 'Hao mòn TSCĐ'], ['242', 'Chi phí trả trước'], ['152', 'Vật liệu'], ['155', 'Thành phẩm'], ['1541', 'Dở dang A'], ['1542', 'Dở dang B'],
    ['6274', 'Khấu hao TSCĐ sản xuất'], ['6277', 'Dịch vụ mua ngoài sản xuất'], ['6427', 'Sửa chữa văn phòng'], ['331', 'Phải trả người bán', { requiresPartner: true, balanceDisplay: 'GrossByPartner', openItemNature: 'Payable' }]])
    A[accountCode] = (await one('POST', '/accounts', { code: accountCode, name, parentCode: null, isPostable: true, requiresPartner: false, balanceDisplay: 'Net', openItemNature: 'None', cashKind: 'None', negativeBalancePolicy: 'None', ...extra })).id
  const supplier = (await one('POST', '/partners', { code: `NCC${tag}`, name: 'Nhà cung cấp thử', taxCode: null, roles: 'Supplier' })).id
  const posted = async (description, debit, amount) => {
    let v = await one('POST', '/vouchers', { voucherType: 'GJ', voucherDate: today, postingDate: today, description, lines: [{ accountId: A[debit], side: 'D', amount: String(amount) }, { accountId: A['331'], side: 'C', amount: String(amount), partnerId: supplier }] })
    v = await one('GET', `/vouchers/${v.id}`)
    for (const [step, by] of [['submit', one], ['approve', two], ['post', two]]) { await by('POST', `/vouchers/${v.id}/${step}?rowVersion=${v.rowVersion}`, {}); v = await one('GET', `/vouchers/${v.id}`) }
    return v
  }
  const lineOf = async (v, account) => (await one('GET', `/assets/cost-candidates?accountId=${A[account]}`)).find(c => c.voucherNumber === v.number).journalLineId
  const card = async body => { const a = await one('POST', '/assets', { proration: 'FullMonth', residualValue: '0', inServiceDate: today, ...body }); await two('POST', `/assets/${a.id}/activate`, {}); return a }

  // Mua máy dùng chung cho hai sản phẩm, khấu hao vào 6274; phí bảo hiểm phân bổ qua 242.
  const buy = await posted('Mua máy ép', '211', 600_000_000)
  const machine = await card({ code: `MAY${tag}`, name: 'Máy ép dùng chung', class: 'FixedAsset', assetAccountId: A['211'], accumulatedAccountId: A['2141'], expenseAccountId: A['6274'], usefulLifeMonths: 60, costSources: [{ journalLineId: await lineOf(buy, '211'), amount: '600000000' }] })
  const premium = await posted('Phí bảo hiểm máy ép', '242', 12_000_000)
  const prepaid = await card({ code: `BH${tag}`, name: 'Phí bảo hiểm máy ép', class: 'Tool', assetAccountId: A['242'], expenseAccountId: A['6277'], usefulLifeMonths: 12, allocation: { kind: 'Prepaid' }, costSources: [{ journalLineId: await lineOf(premium, '242'), amount: '12000000' }] })

  // Kho, vật liệu, hai sản phẩm, hai đối tượng tính giá thành, bộ quy tắc chuyển 627 về dở dang.
  const wh = (await one('POST', '/warehouses', { code: `K${tag}`, name: 'Kho thử' })).id
  await one('POST', '/warehouses/costing-policy', { warehouseId: wh, method: 'MovingAverage', effectiveFrom: `${year}-01-01`, note: 'Thử' })
  const item = async (itemCode, unit, account) => (await one('POST', '/items', { code: itemCode, name: itemCode, unit, inventoryAccountCode: account })).id
  const [raw, prodA, prodB] = [await item(`VL${tag}`, 'kg', '152'), await item(`SPA${tag}`, 'cái', '155'), await item(`SPB${tag}`, 'cái', '155')]
  const stock = async (type, itemId, quantity, amount, counter, partnerId = null) => {
    const d = await one('POST', '/stock-documents', { type, warehouseId: wh, documentDate: today, postingDate: today, description: 'Phiếu thử', partnerId, lines: [{ itemId, quantity: String(quantity), amount: amount == null ? null : String(amount), counterAccountId: A[counter] }] })
    await two('POST', `/stock-documents/${d.id}/post?rowVersion=${d.rowVersion}`, {})
  }
  await stock('Receipt', raw, 10, 10_000_000, '331', supplier)
  const objA = (await one('POST', '/production/cost-objects', { code: `A${tag}`, name: 'Sản phẩm A', itemId: prodA, wipAccountId: A['1541'], plannedUnitCost: '0' })).id
  const objB = (await one('POST', '/production/cost-objects', { code: `B${tag}`, name: 'Sản phẩm B', itemId: prodB, wipAccountId: A['1542'], plannedUnitCost: '0' })).id
  const set = await one('POST', '/closing/rule-sets', { code: 'KC', effectiveFrom: `${year}-01-01`, effectiveTo: null, description: 'Thử', steps: [{ description: 'Chi phí sản xuất chung', sourcePrefixes: '627', targetAccountCode: '1541' }] })
  await one('POST', `/closing/rule-sets/${set.id}/activate`)

  // Hỏng hóc: phiếu sửa chữa xuất 2 kg vật liệu (2 triệu theo giá bình quân), hóa đơn sửa chữa thuê ngoài 4 triệu.
  let wo = await one('POST', '/assets/repairs', { assetId: machine.id, type: 'Emergency', reportedDate: today, description: 'Kẹt trục ép', solutionPlan: 'Thay bạc, căn chỉnh trục', estimatedLaborCost: '1000000', materials: [{ itemId: raw, quantity: '2', unitPrice: '900000' }] })
  wo = await one('POST', `/assets/repairs/${wo.id}/submit?rowVersion=${wo.rowVersion}`, {})
  wo = await two('POST', `/assets/repairs/${wo.id}/decide?rowVersion=${wo.rowVersion}`, { approve: true, note: null })
  await one('POST', `/assets/repairs/${wo.id}/start`, {})
  const issue = await one('POST', `/assets/repairs/${wo.id}/issue`, { warehouseId: wh, counterAccountId: A['6427'], date: today })
  await two('POST', `/stock-documents/${issue.id}/post?rowVersion=${issue.rowVersion}`, {})
  await one('POST', `/assets/repairs/${wo.id}/test`, { actualLaborCost: '0', note: null })
  await one('POST', `/assets/repairs/${wo.id}/accept`, { passed: true, note: null })
  const bill = await posted('Hóa đơn sửa chữa máy ép', '6427', 4_000_000)

  const page = await browser.newPage(), log = []
  opened.push({ page, log }); page.on('console', m => log.push(m.text())); page.on('pageerror', e => log.push(e.message)); await answerConfirms(page)
  await page.setViewportSize({ width: 1366, height: 900 })
  await page.goto(WEB + '/'); await page.getByLabel('Tên đăng nhập').fill(lap); await page.getByLabel('Mật khẩu').fill(PW); await button(page, 'Đăng nhập').click()
  await page.locator(`button:has-text("${code}"), .quick-add-btn`).first().waitFor()
  if (!await page.locator('.quick-add-btn').count()) await page.locator('button', { hasText: code }).first().click()
  await visible(page, '.quick-add-btn')

  // Bảo hiểm: đơn còn 20 ngày, phí phân bổ qua thẻ 242.
  await goScreen(page, 'assetcare')
  await button(page, 'Thêm đơn bảo hiểm').click()
  const policy = page.locator('.modal', { hasText: 'Đơn bảo hiểm mới' }); await policy.waitFor()
  await policy.getByLabel('Số đơn bảo hiểm').fill(`BH-${tag}`)
  await policy.getByLabel('Tên doanh nghiệp bảo hiểm').fill('Bảo hiểm thử')
  await policy.locator('label', { hasText: 'Đến hết ngày' }).locator('input').fill(addDays(today, 20))
  await policy.locator('label', { hasText: /^Số tiền bảo hiểm/ }).first().locator('input').fill('600.000.000')
  await policy.locator('label', { hasText: /^Tổng phí/ }).locator('input').fill('12.000.000')
  await chooseItem(page, policy.getByRole('combobox', { name: 'Thẻ phân bổ phí bảo hiểm' }), `BH${tag}`)
  await chooseItem(page, policy.getByRole('combobox', { name: 'Thêm tài sản được bảo hiểm' }), `MAY${tag}`)
  await button(policy, 'Lưu đơn bảo hiểm').click()
  await visible(page, `text=Đã lưu đơn bảo hiểm BH-${tag}.`)
  const saved = (await one('GET', `/assets/insurance?assetId=${machine.id}`)).find(p => p.policyNo === `BH-${tag}`)
  assert.equal(saved.prepaidAssetId, prepaid.id)
  assert.ok((await one('GET', '/assets/due')).some(d => d.reference === `BH-${tag}`), 'đơn còn 20 ngày nằm trong nhắc hạn 30 ngày')

  // Chi phí sửa chữa: gắn hóa đơn đã ghi sổ vào phiếu rồi đóng phiếu là chi phí trong kỳ.
  await goScreen(page, 'assetcycle', undefined, { open: { type: 'assetRepair', id: wo.id } })
  const costs = page.locator('.modal', { hasText: 'Chi phí và hướng xử lý' }); await costs.waitFor()
  await button(costs, 'Tìm chứng từ chi phí').click()
  await costs.locator(`[aria-label="Chọn ${bill.number}"]`).check()
  await button(costs, 'Lưu chứng từ gắn kèm').click()
  await visible(page, 'text=Đã lưu chứng từ chi phí của phiếu.')
  await costs.getByText(`${bill.number}`).first().waitFor()
  await costs.locator('p', { hasText: 'Chi phí thực tế' }).filter({ hasText: '6.000.000' }).waitFor()
  await button(costs, 'Đóng phiếu').click()
  await visible(page, `text=Đã đóng ${wo.number}.`)
  await button(costs, 'Đóng').click().catch(() => {})
  const closed = (await one('GET', `/assets/repairs?assetId=${machine.id}`)).find(r => r.id === wo.id)
  assert.deepEqual([closed.status, closed.nature, Number(closed.bookedCost), Number(closed.actualTotal)], ['Closed', 'Expense', 6_000_000, 6_000_000])

  // Danh sách TSCĐ: 1 lần sửa, chi phí sửa 6 triệu (vật tư 2 theo sổ kho + hóa đơn 4), bảo hiểm sắp hết hạn; lọc "Chưa mua bảo hiểm" thì máy này ẩn.
  await goScreen(page, 'assets')
  const row = page.locator('main tr', { hasText: `MAY${tag}` }).first(); await row.waitFor()
  await row.locator('td', { hasText: '6.000.000' }).first().waitFor()
  await row.getByText('Sắp hết hạn').first().waitFor()
  assert.equal((await one('GET', `/assets/care?assetId=${machine.id}`))[0].repairCount, 1)
  await page.locator('.sf-chip', { hasText: 'Chưa mua bảo hiểm' }).click()
  await page.locator('main tr', { hasText: `MAY${tag}` }).waitFor({ state: 'detached' })
  await page.locator('.sf-chip', { hasText: 'Chưa mua bảo hiểm' }).click()

  // Sản xuất trong kỳ: vật liệu riêng của từng sản phẩm, thành phẩm nhập kho giá tạm.
  await stock('Issue', raw, 3, null, '1541'); await stock('Issue', raw, 5, null, '1542')
  await stock('Receipt', prodA, 3, 3_000_000, '1541'); await stock('Receipt', prodB, 7, 7_000_000, '1542')
  await posted('Dịch vụ điện nước sản xuất', '6277', 1_000_001)
  const period = (await one('GET', '/periods')).find(p => p.startDate.startsWith(today.slice(0, 7)))

  // Quên chạy khấu hao thì không tính giá thành được.
  const blocked = await one('POST', '/production/cost-runs', { costObjectId: objA, periodId: period.id, closingWip: '0', note: 'Quên khấu hao', fingerprint: (await one('POST', '/production/cost-runs/preview', { costObjectId: objA, periodId: period.id, closingWip: '0' })).fingerprint }).then(() => null, e => e.message)
  assert.match(blocked ?? '', /DEPRECIATION_PENDING|Chưa chạy khấu hao/)
  const dep = await two('GET', `/assets/depreciation-preview?periodId=${period.id}`)
  await two('POST', `/assets/depreciation-runs?periodId=${period.id}&fingerprint=${dep.fingerprint}`, {})

  // Phân bổ 627 (khấu hao 10 triệu, phí bảo hiểm 1 triệu, dịch vụ 1.000.001) cho A và B theo sản lượng 3 : 7 trên màn Giá thành.
  await goScreen(page, 'production', undefined, { tab: 'period', section: 'overhead' })
  const panel = page.locator('section[aria-label="Phân bổ chi phí sản xuất chung"]'); await panel.waitFor()
  await panel.getByLabel('Kỳ phân bổ chi phí chung').selectOption(period.id)
  for (const accountCode of ['6274', '6277']) await panel.locator('label', { hasText: new RegExp(`^\\s*${accountCode} `) }).locator('input[type=checkbox]').check()
  for (const objectCode of [`A${tag}`, `B${tag}`]) await panel.locator('label', { hasText: objectCode }).locator('input[type=checkbox]').check()
  await button(panel, 'Xem trước phân bổ').click()
  const table = panel.locator('[aria-label="Xem trước phân bổ chi phí chung"]'); await table.waitFor()
  await table.locator('td', { hasText: '12.000.001' }).first().waitFor()
  await button(panel, 'Lập chứng từ phân bổ').click()
  await visible(page, 'text=/Đã lập chứng từ chuyển chi phí sản xuất/')
  const options = await one('GET', `/closing/overhead?periodId=${period.id}`)
  let transfer = await one('GET', `/vouchers/${options.voucherId}`)
  for (const [step, by] of [['submit', one], ['approve', two], ['post', two]]) { await by('POST', `/vouchers/${transfer.id}/${step}?rowVersion=${transfer.rowVersion}`, {}); transfer = await one('GET', `/vouchers/${transfer.id}`) }
  const lines = (await one('GET', `/vouchers/${transfer.id}`)).lines
  const into = account => lines.filter(l => l.accountId === A[account] && l.side === 'D').reduce((s, l) => s + Number(l.amount), 0)
  assert.deepEqual([into('1541'), into('1542'), into('1541') + into('1542')], [3_600_000, 8_400_001, 12_000_001], 'chia 3 : 7 theo phần dư lớn nhất, không lệch đồng nào')

  // Giá thành: A = 3 triệu vật liệu + 3,6 triệu chi phí chung cho 3 cái; B = 5 triệu + 8.400.001 cho 7 cái.
  const cost = async (obj, expected) => {
    const seen = await one('POST', '/production/cost-runs/preview', { costObjectId: obj, periodId: period.id, closingWip: '0' })
    const run = await two('POST', '/production/cost-runs', { costObjectId: obj, periodId: period.id, closingWip: '0', note: 'Giá thành kỳ', fingerprint: seen.fingerprint })
    assert.equal(Number(run.actualCost), expected)
    return run
  }
  await cost(objA, 6_600_000); await cost(objB, 13_400_001)
  // Còn giá thành hiệu lực thì không đảo được chứng từ phân bổ.
  const refused = await two('POST', `/vouchers/${transfer.id}/reverse`, { reversalDate: today, reason: 'Đổi tiêu thức' }).then(() => null, e => e.message)
  assert.match(refused ?? '', /PERIOD_COSTED|giá thành/)
})
