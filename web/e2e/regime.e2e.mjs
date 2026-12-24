// V13 mục 12: công ty theo TT133 nhập danh mục đề xuất, nạp bộ mẫu DNN, rồi chuyển sang TT99 từ đầu năm sau bằng hai người khác nhau.
import test from 'node:test'
import assert from 'node:assert/strict'
import { browser, call, creds, goScreen, labelled, opened, visible, WEB } from './lib.mjs'

const PW = 'E2e-Regime-Pass-1'

/** Đăng nhập bằng người chỉ có quyền ở một công ty. */
async function openAs(user, companyCode) {
  const page = await browser.newPage(); const log = []
  page.on('console', m => log.push(`[${m.type()}] ${m.text()}`)); page.on('pageerror', e => log.push(`[pageerror] ${e.message}`))
  opened.push({ page, log }); page.on('dialog', d => d.accept())
  await page.goto(WEB + '/')
  await page.fill('input[type=text], input:not([type])', user); await page.fill('input[type=password]', PW)
  await page.click('button:has-text("Đăng nhập")')
  await page.locator(`button:has-text("${companyCode}"), .quick-add-btn`).first().waitFor()
  if (!await page.locator('.quick-add-btn').count()) await page.locator('button', { hasText: companyCode }).first().click()
  await page.waitForSelector('.quick-add-btn')
  return page
}

test('Công ty TT133: danh mục đề xuất, bộ mẫu DNN, chuyển sang TT99 từ đầu năm', async () => {
  const code = `NHO${Date.now().toString(36).slice(-4)}`.toUpperCase(), lap = `lap${code}`.toLowerCase(), duyet = `duyet${code}`.toLowerCase()
  const admin = (await call('POST', '/auth/login', { userName: 'admin', password: creds.users.admin })).token
  const version = async (regimeCode, regimeName, versionCode, effectiveFrom) => (await call('POST', '/admin/regime-versions', { regimeCode, regimeName, versionCode, effectiveFrom, effectiveTo: null, sources: [{ ruleGroup: 'BCTC', documentNo: regimeCode, issuedDate: null, article: null, url: null }] }, admin)).id
  const tt133 = await version('TT133', 'Chế độ doanh nghiệp nhỏ và vừa', '2016', '2017-01-01'); await version('TT99', 'Chế độ kế toán doanh nghiệp', '2025', '2026-01-01')
  const company = (await call('POST', '/admin/companies', { code, name: 'Công ty nhỏ', taxCode: null, functionalCurrency: 'VND', regimeVersionId: tt133 }, admin)).id
  for (const userName of [lap, duyet]) {
    const userId = (await call('POST', '/admin/users', { userName, fullName: userName, password: PW }, admin)).id
    for (const roleCode of ['ADMIN', 'CHIEF_ACCOUNTANT']) await call('POST', '/admin/grants', { userId, companyId: company, roleCode }, admin)
  }
  const token = async u => (await call('POST', '/auth/login', { userName: u, password: PW })).token
  const [t1, t2] = [await token(lap), await token(duyet)]
  await call('POST', '/fiscal-years', { code: '2025', startDate: '2025-01-01', endDate: '2025-12-31' }, t1, company)

  // Danh mục tài khoản đề xuất: chỉ điền bảng, người dùng kiểm tra rồi mới nhập.
  const page = await openAs(lap, code)
  await goScreen(page, 'setup', undefined, { setupTab: 'import' })
  await page.getByRole('button', { name: 'Lấy danh mục đề xuất của chế độ' }).click()
  await visible(page, 'text=Danh mục đề xuất theo TT133')
  assert.equal((await call('GET', '/accounts', null, t1, company)).length, 0, 'chưa bấm Nhập thì chưa ghi gì')
  await page.getByRole('button', { name: /^Kiểm tra/ }).click()
  await page.getByRole('button', { name: 'Nhập', exact: true }).click()
  await visible(page, 'text=/Đã nhập/')
  const accounts = await call('GET', '/accounts', null, t1, company)
  const A = c => accounts.find(a => a.code === c).id

  // Bộ mẫu theo chế độ của năm: chỉ có mẫu DNN, nạp thành bản nháp.
  await goScreen(page, 'reports')
  await page.getByRole('button', { name: 'Mẫu báo cáo', exact: true }).click()
  await page.getByRole('button', { name: 'Nạp bộ mẫu đi kèm…' }).click()
  await labelled(page, 'Bộ mẫu cho năm có ngày').locator('input').fill('2025-12-31')
  await page.getByLabel('Chọn mẫu B01B-DNN').check(); await page.getByLabel('Chọn mẫu B02-DNN').check()
  assert.equal(await page.getByLabel('Chọn mẫu B01-DN', { exact: true }).count(), 0)
  await page.getByRole('button', { name: 'Nạp 2 mẫu' }).click()
  await visible(page, 'text=Đã nạp 2 mẫu ở trạng thái nháp')

  // Nghiệp vụ năm 2025, gồm một tài khoản đổi số hiệu và một khoản vốn sẽ tách; khóa sổ rồi mở năm 2026.
  const v = await call('POST', '/vouchers', { voucherType: 'GJ', voucherDate: '2025-05-05', postingDate: '2025-05-05', description: 'Góp vốn', lines: [
    { accountId: A('1121'), side: 'D', amount: '700' }, { accountId: A('1386'), side: 'D', amount: '300' }, { accountId: A('4111'), side: 'C', amount: '1000' }] }, t1, company)
  let row = v
  for (const [step, t] of [['submit', t1], ['approve', t2], ['post', t2]]) row = await call('POST', `/vouchers/${v.id}/${step}?rowVersion=${row.rowVersion ?? 0}`, {}, t, company) ?? await call('GET', `/vouchers/${v.id}`, null, t1, company)
  for (const p of await call('GET', '/periods', null, t2, company)) {
    const list = await call('GET', `/periods/${p.id}/close-checklist`, null, t2, company)
    await call('POST', `/periods/${p.id}/lock`, { confirmations: list.items.filter(i => i.severity === 'Confirm').map(i => ({ code: i.code, reason: 'Dữ liệu thử' })), fingerprint: list.fingerprint }, t2, company)
  }
  await call('POST', '/fiscal-years', { code: '2026', startDate: '2026-01-01', endDate: '2026-12-31' }, t1, company)

  await goScreen(page, 'setup', undefined, { setupTab: 'regime' })
  await page.getByRole('button', { name: 'Lập hồ sơ chuyển chế độ' }).click()
  await labelled(page, 'Năm tài chính').locator('select').selectOption({ label: '2026 (từ 01/01/2026, đang theo TT133)' })
  const to = labelled(page, 'Chuyển sang').locator('select')
  await to.selectOption(await to.locator('option', { hasText: 'TT99' }).first().getAttribute('value'))
  await labelled(page, 'Căn cứ áp dụng').locator('input').fill('Giám đốc quyết định áp dụng TT99')
  await page.locator('label:has-text("Giải trình") textarea').fill('Chuyển sang TT99 từ 01/01/2026')
  await page.getByRole('button', { name: 'Lấy bảng tài khoản' }).click()
  assert.equal(await page.getByLabel('TK mới của 1386').inputValue(), '244')
  const capital = page.locator('tr', { has: page.getByLabel('TK mới của 4111') })
  await capital.getByRole('button', { name: 'Tách…' }).click()
  await page.getByLabel('TK tách 1 của 4111').fill('41112'); await page.getByLabel('Số tách 1 của 4111').fill('-400')
  await capital.locator('text=Còn lại ở TK mới: -600').waitFor()
  await page.getByRole('button', { name: 'Mô phỏng (không ghi gì)' }).click()
  await visible(page, 'text=Đủ điều kiện áp dụng')
  // Đổi ánh xạ thì kết quả mô phỏng cũ biến mất.
  await page.getByLabel('Số tách 1 của 4111').fill('-500')
  await page.locator('text=Đủ điều kiện áp dụng').waitFor({ state: 'detached' })
  await page.getByLabel('Số tách 1 của 4111').fill('-400')
  if (process.env.E2E_SHOTS) await page.screenshot({ path: `${process.env.E2E_SHOTS}/chuyen-che-do.png`, fullPage: true })
  await page.getByRole('button', { name: 'Lưu nháp' }).click()
  await visible(page, 'text=Đã lưu hồ sơ ở trạng thái Nháp')

  const chief = await openAs(duyet, code)
  await goScreen(chief, 'setup', undefined, { setupTab: 'regime' })
  await chief.getByRole('button', { name: 'Xem', exact: true }).click()
  await visible(chief, 'text=Đủ điều kiện áp dụng')
  await chief.getByRole('button', { name: 'Áp dụng…' }).click()
  const box = chief.getByRole('dialog')
  await box.locator('input').fill('DA SAO LUU')
  await box.getByRole('button', { name: 'Áp dụng' }).click()
  await visible(chief, 'text=Đã chuyển sang TT99')
  if (process.env.E2E_SHOTS) await chief.screenshot({ path: `${process.env.E2E_SHOTS}/da-chuyen.png`, fullPage: true })

  const tb = async (from, toDate) => Object.fromEntries((await call('GET', `/reports/trial-balance?from=${from}&to=${toDate}`, null, t1, company)).rows.map(r => [r.accountCode, r]))
  const old = await tb('2025-01-01', '2025-12-31'), now = await tb('2026-01-01', '2026-01-31')
  assert.equal(old['1386'].closingDebit, '300'); assert.equal(old['244'], undefined)
  assert.deepEqual([now['244'].openingDebit, now['41111'].openingCredit, now['41112'].openingCredit], ['300', '600', '400'])
})
