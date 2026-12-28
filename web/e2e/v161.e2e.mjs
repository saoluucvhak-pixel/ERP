// Đợt 27/12/2026: kiểm soát tiền, kho, dự phòng. Góp vốn ngoại tệ và tài sản, đối chiếu ngân hàng USD ghép nhóm, xóa nợ ngoại tệ rồi thu lại, trích dự phòng từ công ty chưa khai gì.
import test from 'node:test'
import assert from 'node:assert/strict'
import { WEB, addUser, answerConfirms, browser, call, ctx, goScreen, isoToday, labelled, newPartner, open, opened, pick, postVoucher, postedJournal, visible } from './lib.mjs'

const day = isoToday(), YEAR = day.slice(0, 4)
const shot = async (page, name) => { if (process.env.E2E_OUT) await page.screenshot({ path: `${process.env.E2E_OUT}/${name}.png`, fullPage: true }) }
const mine = (m, p, b) => call(m, p, b, ctx.preparerToken, ctx.company)
const chief = async (m, p, b) => call(m, p, b, await ctx.login('ktt'), ctx.company)
/** Tài khoản và vai trò riêng của đợt này; gọi nhiều lần thì chỉ tạo một lần. */
async function role(code, roleCode, extra = {}) {
  const hit = (await mine('GET', '/accounts')).find(a => a.code === code) ?? await chief('POST', '/accounts', { parentCode: null, code, name: `${code} (thử)`, ...extra })
  if (roleCode) await chief('POST', '/rules/role-mappings', { roleCode, accountCode: code })
  return hit.id
}

test('Góp vốn bằng USD và bằng tài sản: tỷ giá, biên bản định giá hiện ở danh sách', { timeout: 120_000 }, async () => {
  await role('VONGOP', 'CAPITAL_CONTRIBUTED')
  const p = await newPartner('Other')
  await chief('POST', '/equity/shareholders', { partnerId: p.id, committedCapital: '1000000000', isIndividual: true })
  const page = await open('ketoan'); await goScreen(page, 'equity', undefined, { tab: 'moves' })
  const holder = labelled(page, 'Chủ sở hữu').locator('select'), cell = page.locator('tbody tr', { hasText: p.code })
  await holder.locator('option', { hasText: p.code }).waitFor({ state: 'attached' })
  await holder.selectOption(await holder.locator('option', { hasText: p.code }).first().getAttribute('value'))
  await labelled(page, 'Loại tiền').locator('select').selectOption('USD')
  await page.locator('label', { hasText: /^Số USD/ }).locator('input').fill('1.000,50'); await page.locator('label', { hasText: /^Tỷ giá ghi vốn/ }).locator('input').fill('25400')
  await pick(page.locator('label', { hasText: /^Tài khoản tiền/ }).getByRole('combobox'), ctx.A('BANKUSD'))
  await visible(page, 'text=Ghi vốn: 25.412.700 VND'); await shot(page, 'gop-von-usd')
  await page.click('button:text-is("Lập chứng từ")'); await visible(page, 'text=Đã lập chứng từ')
  await cell.filter({ hasText: '1.000,5 USD × 25.400' }).waitFor()

  await labelled(page, 'Hình thức').locator('select').selectOption('account')
  await page.locator('label', { hasText: /^Giá trị ghi nhận/ }).locator('input').fill('300.000.000')
  await pick(page.locator('label', { hasText: /^Tài khoản đối ứng/ }).getByRole('combobox'), ctx.A('FA'))
  await page.click('button:text-is("Lập chứng từ")'); await visible(page, 'text=biên bản định giá')
  await labelled(page, 'Biên bản định giá').locator('input').fill('BB định giá 05')
  await page.click('button:text-is("Lập chứng từ")')
  await cell.filter({ hasText: 'Đối ứng FA · BB định giá 05' }).waitFor()
})

test('Đối chiếu USD: hai dòng sao kê ghép với một bút toán, hủy khớp hủy cả nhóm', { timeout: 120_000 }, async () => {
  const bank = await role('NHUSD2', null, { cashKind: 'Bank' })
  await postedJournal('E2E thu USD', [{ accountId: bank, side: 'D', amount: '25400000', foreignCurrency: 'USD', foreignAmount: '1000', exchangeRate: '25400' }, { accountId: ctx.A('REV'), side: 'C', amount: '25400000' }])
  const page = await open('ktt'); await goScreen(page, 'bank', undefined, { tab: 'recon' })
  await pick(page.locator('label', { hasText: /^Tài khoản ngân hàng/ }).getByRole('combobox'), bank, 'NHUSD2')
  await page.locator('summary', { hasText: 'Nhập sao kê' }).click()
  const box = page.locator('details', { hasText: 'Nhập sao kê' })
  await box.locator('label', { hasText: /^Từ ngày/ }).locator('input').fill(day); await box.locator('label', { hasText: /^Đến ngày/ }).locator('input').fill(day)
  await box.getByLabel('Loại tiền của sao kê').selectOption('USD')
  await box.locator('label', { hasText: /^Số dư đầu/ }).locator('input').fill('0'); await box.locator('label', { hasText: /^Số dư cuối/ }).locator('input').fill('1.000')
  await page.getByLabel('Nội dung sao kê').fill(`${day};400;U1;dot 1\n${day};600;U2;dot 2`)
  await page.click('button:has-text("Nhập & tự khớp")'); await visible(page, 'text=Đã nhập 2 giao dịch')
  await page.getByLabel(/^Chọn dòng sao kê U1/).check(); await page.getByLabel(/^Chọn dòng sao kê U2/).check()
  await page.getByLabel(/^Chọn bút toán/).first().check()
  await shot(page, 'ghep-nhom-usd')
  await page.click('button:has-text("Ghép các dòng đã chọn")')
  await page.getByText('Theo USD ·').waitFor(); await page.getByRole('button', { name: 'Hủy cả nhóm' }).first().waitFor()
  assert.equal(await page.getByLabel(/^Chọn dòng sao kê/).count(), 0)
  const matches = await mine('GET', `/bank-reconciliation/matches?bankAccountId=${bank}`)
  assert.equal(new Set(matches.map(m => m.matchGroupId)).size, 1)
})

test('Xóa nợ USD, theo dõi 10 năm, thu lại một phần: sổ nợ đã xử lý khớp', { timeout: 120_000 }, async () => {
  await role('CPDP', 'BAD_DEBT_EXPENSE'); await role('TNK', 'BAD_DEBT_RECOVERY')
  const p = await newPartner('Customer')
  await postedJournal('E2E bán USD', [{ accountId: ctx.A('AR'), side: 'D', amount: '12700000', partnerId: p.id, foreignCurrency: 'USD', foreignAmount: '500', exchangeRate: '25400' }, { accountId: ctx.A('REV'), side: 'C', amount: '12700000' }])
  let page = await open('ketoan'); await goScreen(page, 'salesapproval', 'Sales', { tab: 'wo' })
  if (!await page.locator('.modal').count()) await page.click('button:has-text("Lập phiếu xóa nợ")')
  await pick(page.locator('.modal').getByRole('combobox').first(), p.id, p.code)
  await page.locator('.modal tbody tr', { hasText: '500 USD' }).waitFor()
  await page.locator('.modal tbody tr', { hasText: '500 USD' }).locator('input').first().fill('200')
  await page.locator('.modal label', { hasText: /^Lý do xóa nợ/ }).locator('input').fill('Khách phá sản'); await page.locator('.modal label', { hasText: /^Căn cứ/ }).locator('input').fill('QĐ 05')
  await page.locator('.modal label', { hasText: /^Theo dõi sau khi xóa/ }).locator('input').fill('10')
  await shot(page, 'xoa-no-usd')
  await page.locator('.modal button.primary').click(); await visible(page, 'text=Đã lập phiếu xóa nợ')
  const w = (await mine('GET', '/sales-approvals/write-offs')).find(x => x.partnerId === p.id)
  assert.equal(w.total, '5080000')
  await page.close()

  page = await open('ktt'); await goScreen(page, 'salesapproval', 'Sales', { tab: 'wo' })
  await page.locator('tbody tr', { hasText: w.number }).getByRole('button', { name: /^Duyệt/ }).click()
  await visible(page, 'text=Đã duyệt xóa nợ.')
  await postVoucher((await mine('POST', `/sales-approvals/write-offs/${w.id}/voucher`, { date: day })).id)
  await page.click('button:text-is("Nợ khó đòi đã xử lý")')
  const row = page.getByRole('table', { name: 'Sổ theo dõi nợ khó đòi đã xử lý' }).locator('tbody tr', { hasText: w.number })
  await row.filter({ hasText: '200 USD' }).filter({ hasText: `${day.slice(8)}/${day.slice(5, 7)}/${Number(YEAR) + 10}` }).waitFor()
  await row.getByRole('button', { name: 'Thu lại nợ' }).click()
  const m = page.locator('.modal')
  await m.locator('label', { hasText: /^Số thu/ }).locator('input').fill('50'); await m.locator('label', { hasText: /^Tỷ giá/ }).locator('input').fill('26000')
  await pick(m.locator('label', { hasText: /^Tài khoản tiền/ }).getByRole('combobox'), ctx.A('BANKUSD'))
  await m.getByText('Quy đổi: 1.300.000 VND').waitFor(); await shot(page, 'thu-lai-no')
  await m.getByRole('button', { name: 'Lập chứng từ thu' }).click(); await visible(page, 'text=Đã lập chứng từ thu lại nợ')
  await row.getByText('(chờ ghi sổ)').waitFor(); await row.getByText('200 USD').last().waitFor()
  await shot(page, 'so-no-da-xu-ly')
})

/** Công ty mới tinh, một người vừa thiết lập vừa lập chứng từ. */
async function newCompany() {
  const code = `DP${Date.now().toString(36).slice(-5)}`.toUpperCase(), PW = 'E2e-Du-Phong-1', user = `u${code}`.toLowerCase(), admin = await ctx.login('admin')
  const regimeVersionId = (await call('POST', '/admin/regime-versions', { regimeCode: 'TT99', regimeName: 'Chế độ kế toán doanh nghiệp', versionCode: code, effectiveFrom: '2025-01-01', effectiveTo: null, sources: [{ ruleGroup: 'CHUNG', documentNo: 'E2E' }] }, admin)).id
  const company = (await call('POST', '/admin/companies', { code, name: 'Công ty thử dự phòng', taxCode: null, functionalCurrency: 'VND', regimeVersionId }, admin)).id
  const userId = await addUser(admin, user, user, PW)
  for (const roleCode of ['ADMIN', 'CHIEF_ACCOUNTANT', 'GL_ACCOUNTANT']) await call('POST', '/admin/grants', { userId, companyId: company, roleCode }, admin)
  const token = (await call('POST', '/auth/login', { userName: user, password: PW })).token, one = (m, p, b) => call(m, p, b, token, company)
  await one('POST', '/fiscal-years', { code: YEAR, startDate: `${YEAR}-01-01`, endDate: `${YEAR}-12-31` })
  for (const a of [{ code: '131', name: 'Phải thu của khách hàng', requiresPartner: true, balanceDisplay: 'GrossByPartner', openItemNature: 'Receivable' }, { code: '511', name: 'Doanh thu' }, { code: '2293', name: 'Dự phòng phải thu khó đòi' }, { code: '6426', name: 'Chi phí dự phòng' }]) await one('POST', '/accounts', { parentCode: null, ...a })
  await one('PUT', '/settings/approval', { requireDistinctApprover: false })
  const page = await browser.newPage(), log = []
  opened.push({ page, log }); page.on('console', m => log.push(m.text())); page.on('pageerror', e => log.push(e.message)); await answerConfirms(page)
  await page.goto(WEB + '/'); await page.getByLabel('Tên đăng nhập').fill(user); await page.getByLabel('Mật khẩu').fill(PW); await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
  await page.locator(`button:has-text("${code}"), .quick-add-btn`).first().waitFor()
  if (!await page.locator('.quick-add-btn').count()) await page.locator('button', { hasText: code }).first().click()
  await visible(page, '.quick-add-btn')
  return { page, one }
}

test('Công ty mới: thiếu vai trò tài khoản, thiếu bậc trích đều được dẫn tới chỗ khai, rồi trích và hoàn nhập dự phòng', { timeout: 120_000 }, async () => {
  const { page, one } = await newCompany()
  const partner = await one('POST', '/partners', { code: 'KH01', name: 'Khách hàng A', roles: 'Customer', taxCode: null }), acc = Object.fromEntries((await one('GET', '/accounts')).map(a => [a.code, a.id]))
  const post = async id => { for (const step of ['submit', 'approve', 'post']) { const v = await one('GET', `/vouchers/${id}`); await one('POST', `/vouchers/${id}/${step}?rowVersion=${v.rowVersion}`, {}) } }
  await one('POST', '/rules/role-mappings', { roleCode: 'AR_TRADE', accountCode: '131' })
  const sale = await one('POST', '/invoices', { kind: 'Sales', partnerId: partner.id, invoiceSeries: 'E2E', invoiceNo: '1', invoiceDate: `${YEAR}-01-05`, postingDate: `${YEAR}-01-05`, dueDate: `${YEAR}-01-31`, description: 'Bán hàng', lines: [{ quantity: '1', unitPrice: '100000000', accountId: acc['511'], basis: 'Quantity' }] })
  await one('POST', `/invoices/${sale.id}/post?rowVersion=${sale.rowVersion}`, {})

  await goScreen(page, 'allowances')
  const at = page.locator('label', { hasText: /^Tính đến ngày/ }).locator('input'), calc = () => page.click('button:has-text("Tính dự phòng")')
  await at.fill(`${YEAR}-12-31`); await calc()
  await page.getByRole('button', { name: 'Mở chỗ khai' }).first().click()
  await page.getByRole('button', { name: 'Gợi ý theo số hiệu tài khoản' }).click(); await page.getByRole('button', { name: /^Lưu \d+ vai trò đã chọn/ }).click(); await page.getByText(/^Đã lưu \d+ vai trò/).waitFor()

  await goScreen(page, 'allowances', undefined, { tab: 'Receivable' })
  await at.fill(`${YEAR}-12-31`); await calc(); await page.getByText('Chưa khai bậc trích').first().waitFor()
  assert.ok(await page.locator('button:has-text("Lập chứng từ dự phòng")').isDisabled())
  await page.click('button:has-text("Bậc trích theo tuổi nợ")')
  await page.locator('label', { hasText: /^Căn cứ/ }).locator('input').fill('Quy chế công ty 01')
  await page.getByLabel('Số tháng bậc 1').fill('6'); await page.getByLabel('Tỷ lệ bậc 1').fill('30')
  await page.click('button:has-text("Thêm bậc")'); await page.getByLabel('Số tháng bậc 2').fill('12'); await page.getByLabel('Tỷ lệ bậc 2').fill('50')
  await page.click('button:has-text("Lưu bậc trích")'); await visible(page, 'text=Đã lưu bậc trích dự phòng.'); await shot(page, 'bac-trich')

  await page.click('button:has-text("Nợ phải thu khó đòi")'); await at.fill(`${YEAR}-12-31`); await calc()
  await page.getByText('Trích thêm 30.000.000').first().waitFor()
  await page.locator('label', { hasText: /^Ghi chú/ }).locator('input').fill('Cuối năm')
  assert.ok(await page.locator('button:has-text("Lập chứng từ dự phòng")').isDisabled(), 'đổi ô nhập thì phải tính lại')
  await calc(); await page.getByText('Trích thêm 30.000.000').first().waitFor(); await shot(page, 'trich-du-phong')
  await page.click('button:has-text("Lập chứng từ dự phòng")'); await visible(page, 'text=Đã lập chứng từ dự phòng')
  const [run] = await one('GET', '/allowances/runs?kind=Receivable'); await post(run.voucherId)

  // Khai tỷ lệ riêng thấp hơn: phần chênh được hoàn nhập, không trích lại từ đầu.
  await at.fill(`${YEAR}-12-31`); await calc(); await page.getByText('Không thay đổi').first().waitFor()
  await page.getByRole('button', { name: 'Tỷ lệ riêng' }).click()
  await page.getByLabel('Tỷ lệ trích (%)').fill('10'); await page.getByLabel('Lý do, căn cứ').fill('Có bảo lãnh ngân hàng'); await page.locator('.modal button.primary').click()
  await calc(); await page.getByText('Hoàn nhập 20.000.000').first().waitFor(); await shot(page, 'hoan-nhap')
})
