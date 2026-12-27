// Đợt 26/12/2026: công ty mới chưa khai vai trò tài khoản và định khoản thu, chi. Từ câu báo lỗi đi tới chỗ khai, khai xong lập được phiếu thu.
import test from 'node:test'
import assert from 'node:assert/strict'
import { WEB, addUser, answerConfirms, browser, call, confirmedOrder, ctx, goScreen, newPartner, open, opened, stockIn, visible, pick } from './lib.mjs'

const shot = async (page, name) => { if (process.env.E2E_OUT) await page.screenshot({ path: `${process.env.E2E_OUT}/${name}.png` }) }

/** Công ty mới tinh, chỉ có năm tài chính, vài tài khoản và một khách hàng; đăng nhập bằng người có quyền thiết lập. */
async function newCompany(name) {
  const code = `DK${Date.now().toString(36).slice(-5)}`.toUpperCase(), PW = 'E2e-Dinh-Khoan-1', user = `u${code}`.toLowerCase()
  const admin = await ctx.login('admin')
  const regimeVersionId = (await call('POST', '/admin/regime-versions', { regimeCode: 'TT99', regimeName: 'Chế độ kế toán doanh nghiệp', versionCode: code, effectiveFrom: '2025-01-01', effectiveTo: null, sources: [{ ruleGroup: 'TK', documentNo: 'TT99', issuedDate: null, article: null, url: null }] }, admin)).id
  const company = (await call('POST', '/admin/companies', { code, name, taxCode: null, functionalCurrency: 'VND', regimeVersionId }, admin)).id
  const userId = await addUser(admin, user, user, PW)
  for (const roleCode of ['ADMIN', 'CHIEF_ACCOUNTANT', 'GL_ACCOUNTANT']) await call('POST', '/admin/grants', { userId, companyId: company, roleCode }, admin)
  const token = (await call('POST', '/auth/login', { userName: user, password: PW })).token, one = (m, p, b) => call(m, p, b, token, company)
  await one('POST', '/fiscal-years', { code: '2026', startDate: '2026-01-01', endDate: '2026-12-31' })
  for (const a of [{ code: '1111', name: 'Tiền Việt Nam', cashKind: 'Cash' }, { code: '1121', name: 'Tiền gửi', cashKind: 'Bank' }, { code: '131', name: 'Phải thu của khách hàng', requiresPartner: true, balanceDisplay: 'GrossByPartner', openItemNature: 'Receivable' },
    { code: '331', name: 'Phải trả cho người bán', requiresPartner: true, balanceDisplay: 'GrossByPartner', openItemNature: 'Payable' }, { code: '6427', name: 'Chi phí dịch vụ mua ngoài' }]) await one('POST', '/accounts', { parentCode: null, ...a })
  const partner = await one('POST', '/partners', { code: 'KH01', name: 'Khách hàng A', roles: 'Customer', taxCode: null })

  const page = await browser.newPage(), log = []
  opened.push({ page, log }); page.on('console', m => log.push(m.text())); page.on('pageerror', e => log.push(e.message)); await answerConfirms(page)
  await page.goto(WEB + '/'); await page.getByLabel('Tên đăng nhập').fill(user); await page.getByLabel('Mật khẩu').fill(PW); await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
  await page.locator(`button:has-text("${code}"), .quick-add-btn`).first().waitFor()
  if (!await page.locator('.quick-add-btn').count()) await page.locator('button', { hasText: code }).first().click()
  await visible(page, '.quick-add-btn')
  return { page, one, partner }
}

test('Công ty mới: lỗi thiếu thiết lập dẫn tới chỗ khai, gợi ý tài khoản, khai định khoản rồi lập phiếu thu', { timeout: 120_000 }, async () => {
  const { page, one, partner } = await newCompany('Công ty thử định khoản')

  await goScreen(page, 'revenue', 'Sales')
  await page.getByText('AR_TRADE là tài khoản "Phải thu khách hàng').first().waitFor()
  await shot(page, 'thieu-vai-tro')
  await page.getByRole('button', { name: 'Mở chỗ khai' }).first().click()
  await page.getByRole('button', { name: 'Gợi ý theo số hiệu tài khoản' }).click()
  await page.getByText('chưa lưu. Xem lại từng tài khoản').waitFor()
  assert.equal((await one('GET', '/rules/account-roles')).find(r => r.code === 'AR_TRADE').account, null, 'gợi ý không được tự lưu')
  await shot(page, 'goi-y-vai-tro')
  await page.getByRole('button', { name: /^Lưu \d+ vai trò đã chọn/ }).click()
  await page.getByText(/^Đã lưu \d+ vai trò/).waitFor()
  assert.match((await one('GET', '/rules/account-roles')).find(r => r.code === 'AR_TRADE').account, /^131 /)

  await goScreen(page, 'cash')
  await pick(page.getByRole('combobox', { name: 'Đối tượng' }).first(), partner.id, 'KH01')
  await page.getByText('Công ty chưa khai định khoản cho nghiệp vụ "Phiếu thu, thu tiền khách hàng"').first().waitFor()
  await page.getByRole('button', { name: 'Mở chỗ khai' }).first().click()
  await page.getByRole('button', { name: /^Khai định khoản cho \d nghiệp vụ/ }).waitFor()
  await shot(page, 'khai-dinh-khoan')
  await page.getByRole('button', { name: /^Khai định khoản cho \d nghiệp vụ/ }).click()
  await page.getByText('Đã khai định khoản. Lập phiếu thu, chi được ngay.').waitFor()
  // Chi, nộp lại tạm ứng còn chờ vai trò ADVANCE (công ty mới chưa khai): chỉ các nghiệp vụ đã đủ vai trò được bật.
  assert.ok((await one('GET', '/rules/cash-defaults')).every(r => r.state === 'Active' || r.state === 'Blocked' && /^ADVANCE_/.test(r.businessEvent)))
  const accounts = await one('GET', '/accounts'), v = await one('POST', '/documents', { documentType: 'CR', businessEvent: 'CUSTOMER_RECEIPT', voucherDate: '2026-12-26', postingDate: '2026-12-26', description: 'Thu tiền', partnerId: partner.id, mainAccountId: accounts.find(a => a.code === '1111').id, lines: [{ amount: '1500000' }] })
  assert.ok(v.number)
  await goScreen(page, 'cash')
  await pick(page.getByRole('combobox', { name: 'Đối tượng' }).first(), partner.id, 'KH01')
  await page.waitForLoadState('networkidle')
  assert.equal(await page.getByText('chưa khai định khoản').count(), 0)
})

test('Công ty mới bán dăm: chưa khai cách quy đổi MT sang BDMT thì được báo và khai ngay trên màn Kho, vật tư', { timeout: 120_000 }, async () => {
  const { page, one } = await newCompany('Công ty thử dăm gỗ')
  await one('POST', '/accounts', { parentCode: null, code: '1521', name: 'Dăm gỗ' })
  await one('POST', '/items', { tracksDryness: true, code: 'DAM', name: 'Dăm keo', unit: 'MT', inventoryAccountCode: '1521' })
  await goScreen(page, 'setup')
  await page.getByRole('button', { name: 'Hạch toán tự động & Kết chuyển', exact: true }).click()
  const row = page.locator('tr', { hasText: 'Quy đổi MT sang BDMT' })
  await row.getByText('Chưa đủ').waitFor()
  await row.getByRole('button').click()
  const panel = page.locator('section.panel', { hasText: 'Quy đổi MT sang BDMT' })
  await panel.getByText('Chưa khai. Hàng có đo độ khô chưa ghi được kết quả đo.').waitFor()
  await panel.getByLabel('Hiệu lực từ').fill('2026-01-01')
  await panel.getByLabel('Căn cứ, quyết định').fill('Quyết định 01/2026')
  await shot(page, 'quy-doi-bdmt')
  await panel.getByRole('button', { name: 'Khai cách quy đổi' }).click()
  await page.getByText('Đã khai cách quy đổi MT sang BDMT.').waitFor()
  const [m] = await one('GET', '/dryness-methods')
  assert.deepEqual([m.code, m.drynessDecimals, m.bdmtDecimals, m.effectiveFrom], ['DO-KHO', 2, 3, '2026-01-01'])
  await panel.getByText('Quyết định 01/2026').waitFor()
})

test('Đơn bán xác nhận lúc thiếu hàng: hàng về thì bấm giữ thêm, phần còn thiếu báo rõ', async () => {
  const as = (m, p, b) => call(m, p, b, ctx.preparerToken, ctx.company), code = `GH${Date.now().toString(36).slice(-5)}`.toUpperCase()
  const account = (await as('GET', '/accounts')).find(a => a.id === ctx.A('INV')).code
  const item = await call('POST', '/items', { tracksDryness: false, code, name: `Hàng về sau ${code}`, unit: 'cái', inventoryAccountCode: account }, await ctx.login('ktt'), ctx.company)
  const kh = await newPartner('Customer'), order = await confirmedOrder({ kind: 'Sales', partnerId: kh.id, lines: [{ itemId: item.id, quantity: '10', unitPrice: '1000' }] })
  assert.equal((await as('GET', `/reservations?orderId=${order.id}`)).length, 0)
  const page = await open('ketoan'); await goScreen(page, 'orders', 'Sales')
  const press = () => page.locator('tr', { hasText: order.number }).getByRole('button', { name: 'Giữ thêm hàng' }).click()
  await press(); await page.getByText('chưa giữ thêm được, kho chưa có hàng khả dụng').waitFor()
  await stockIn(item.id, '6', '6000')
  await press(); await page.getByText(`${order.number}: giữ thêm ${code} 6; còn chờ hàng ${code} 4.`).waitFor()
  await shot(page, 'giu-them-hang')
  assert.deepEqual((await as('GET', `/reservations?orderId=${order.id}`)).map(r => r.remaining), ['6'])
  await press(); await page.getByText('chưa giữ thêm được').waitFor()
  assert.equal((await as('GET', `/reservations?orderId=${order.id}`)).length, 1, 'bấm lại không giữ hai lần')
})
