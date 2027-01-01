// Rà soát đợt 23 (01/01/2027), nhóm chuyển số đầu kỳ: nhập lặp cùng tệp bị chặn khi chưa có lý do, gửi lại vào cùng đợt chỉ trả chứng từ đã có,
// đối chiếu có bốn trạng thái và so với tổng kiểm soát của đợt. Chạy trên công ty mới, người lập và người kiểm khác nhau, số liệu giả.
import test from 'node:test'
import assert from 'node:assert/strict'
import { WEB, addUser, answerConfirms, browser, call, ctx, goScreen, opened, visible } from './lib.mjs'

const DAY = '2026-01-01'

async function newCompany() {
  const code = `DK${Date.now().toString(36).slice(-5)}`.toUpperCase(), PW = 'E2e-Dau-Ky-23-Thu', user = `u${code}`.toLowerCase(), boss = `d${code}`.toLowerCase()
  const admin = await ctx.login('admin')
  const regimeVersionId = (await call('POST', '/admin/regime-versions', { regimeCode: 'TT99', regimeName: 'Chế độ kế toán doanh nghiệp', versionCode: code, effectiveFrom: '2025-01-01', effectiveTo: null, sources: [{ ruleGroup: 'TK', documentNo: 'TT99', issuedDate: null, article: null, url: null }] }, admin)).id
  const company = (await call('POST', '/admin/companies', { code, name: `Đầu kỳ ${code}`, taxCode: null, functionalCurrency: 'VND', regimeVersionId }, admin)).id
  const userId = await addUser(admin, user, user, PW), bossId = await addUser(admin, boss, boss, PW)
  for (const roleCode of ['ADMIN', 'GL_ACCOUNTANT']) await call('POST', '/admin/grants', { userId, companyId: company, roleCode }, admin)
  await call('POST', '/admin/grants', { userId: bossId, companyId: company, roleCode: 'CHIEF_ACCOUNTANT' }, admin)
  const token = (await call('POST', '/auth/login', { userName: user, password: PW })).token, one = (m, p, b) => call(m, p, b, token, company)
  const bossToken = (await call('POST', '/auth/login', { userName: boss, password: PW })).token, two = (m, p, b) => call(m, p, b, bossToken, company)
  await one('POST', '/fiscal-years', { code: '2026', startDate: '2026-01-01', endDate: '2026-12-31' })
  for (const a of [{ code: '1111', name: 'Tiền Việt Nam', cashKind: 'Cash' }, { code: '4111', name: 'Vốn góp của chủ sở hữu' }]) await one('POST', '/accounts', { parentCode: null, ...a })
  const post = async id => {
    let v = await one('GET', `/vouchers/${id}`)
    v = await one('POST', `/vouchers/${id}/submit?rowVersion=${v.rowVersion}`, {})
    v = await two('POST', `/vouchers/${id}/approve?rowVersion=${v.rowVersion}`, {})
    return two('POST', `/vouchers/${id}/post?rowVersion=${v.rowVersion}`, {})
  }
  const page = await browser.newPage(), log = []
  opened.push({ page, log }); page.on('console', m => log.push(m.text())); page.on('pageerror', e => log.push(e.message)); await answerConfirms(page)
  await page.goto(WEB + '/'); await page.getByLabel('Tên đăng nhập').fill(user); await page.getByLabel('Mật khẩu').fill(PW); await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
  await page.locator(`button:has-text("${code}"), .quick-add-btn`).first().waitFor()
  if (!await page.locator('.quick-add-btn').count()) await page.locator('button', { hasText: code }).first().click()
  await visible(page, '.quick-add-btn')
  return { page, one, two, post }
}

const rows = amount => [{ line: 2, accountCode: '1111', debit: amount }, { line: 3, accountCode: '4111', credit: amount }]

test('R23 P0 nhập lặp số dư đầu kỳ: chặn khi chưa có lý do, gửi lại vào cùng đợt không tạo thêm, lô bổ sung lệch tổng kiểm soát', { timeout: 180_000 }, async () => {
  const { page, one, two, post } = await newCompany()
  // Chưa khai đợt: nhập và ghi sổ một chứng từ số dư → màn đối chiếu báo "Chưa đủ dữ liệu", không báo đã khớp.
  const first = await one('POST', '/import/opening-balances', { date: DAY, description: null, rows: rows('10000000'), commit: true })
  await post(first.voucherId)
  await goScreen(page, 'opening')
  const reconcile = page.locator('[data-section=opening-reconcile]')
  await reconcile.locator('text=Chưa đủ dữ liệu').first().waitFor()

  // Khai đợt với tổng kiểm soát 10 triệu: đối chiếu khớp.
  const batch = await one('POST', '/opening-batches', { code: 'B23', cutoff: DAY, sourceSystem: 'Phần mềm cũ (thử)', modules: ['GL', 'CASH'], clearingAccountCode: null, warehouseCodes: [], expectedLines: 2,
    totals: [{ accountCode: '1111', debit: '10000000', credit: '0' }, { accountCode: '4111', debit: '0', credit: '10000000' }] })
  await page.reload(); await visible(page, '.quick-add-btn'); await goScreen(page, 'opening')
  await page.locator('[data-section=opening-batches] td', { hasText: 'B23' }).first().waitFor()
  await reconcile.locator('text=Đã đối chiếu').first().waitFor()

  // Cùng tệp lần hai, không lý do: bị chặn, nêu chứng từ nghi trùng.
  const again = await one('POST', '/import/opening-balances', { date: DAY, description: null, rows: rows('10000000'), commit: true })
  assert.equal(again.committed, false)
  assert.ok(again.issues.some(i => i.field === 'Nghi nhập trùng'))
  assert.ok(again.suspects.some(s => s.includes(first.voucherNumber)))

  // Lô bổ sung có lý do, vào đợt: tạo được; gửi lại đúng yêu cầu đó chỉ trả chứng từ đã có.
  const body = { date: DAY, description: null, rows: rows('10000000'), commit: true, batchId: batch.id, reason: 'Quỹ phụ chưa chuyển' }
  const supplement = await one('POST', '/import/opening-balances', body)
  assert.equal(supplement.committed, true)
  const retry = await one('POST', '/import/opening-balances', body)
  assert.equal(retry.voucherId, supplement.voucherId)
  await post(supplement.voucherId)

  // Sổ cái 20 triệu, tổng kiểm soát 10 triệu: "Có chênh lệch", không kiểm được đợt.
  await page.reload(); await visible(page, '.quick-add-btn'); await goScreen(page, 'opening')
  await reconcile.locator('text=Có chênh lệch').first().waitFor()
  const rowOf = reconcile.locator('tr', { hasText: 'Tổng kiểm soát của đợt chuyển số' })
  await rowOf.getByRole('button', { name: 'Xem dòng' }).click()
  await reconcile.locator('td', { hasText: 'TK 1111' }).first().waitFor()
  const list = await one('GET', '/opening-batches')
  await assert.rejects(() => two('POST', `/opening-batches/${batch.id}/check`, { rowVersion: list[0].rowVersion }), /chưa kiểm được/)
})
