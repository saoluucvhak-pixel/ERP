// Đợt 26/12/2026: công ty còn giữ mẫu báo cáo cũ được báo có bản mới, xem chỗ khác nhau rồi lấy về làm bản nháp; bản đã xác minh vẫn đang dùng.
import test from 'node:test'
import assert from 'node:assert/strict'
import { mkdirSync, readFileSync } from 'node:fs'
import path from 'node:path'
import { WEB, addUser, answerConfirms, browser, call, ctx, goScreen, opened, visible } from './lib.mjs'

const shot = async (page, name) => { if (process.env.E2E_OUT) { mkdirSync(process.env.E2E_OUT, { recursive: true }); await page.screenshot({ path: path.join(process.env.E2E_OUT, `${name}.png`) }) } }
const CODE = 'B09-DN-V27'

test('Mẫu báo cáo cũ: nhắc ở màn chạy, xem chỗ khác nhau, lấy bản mới làm nháp', { timeout: 120_000 }, async () => {
  const code = `MC${Date.now().toString(36).slice(-5)}`.toUpperCase(), PW = 'E2e-Mau-Cu-1', lap = `lap${code}`.toLowerCase(), duyet = `duyet${code}`.toLowerCase()
  const admin = await ctx.login('admin')
  const regimeVersionId = (await call('POST', '/admin/regime-versions', { regimeCode: 'TT99', regimeName: 'Chế độ kế toán doanh nghiệp', versionCode: code, effectiveFrom: '2025-01-01', effectiveTo: null, sources: [{ ruleGroup: 'BCTC', documentNo: 'TT99', issuedDate: null, article: null, url: null }] }, admin)).id
  const company = (await call('POST', '/admin/companies', { code, name: 'Công ty thử mẫu cũ', taxCode: null, functionalCurrency: 'VND', regimeVersionId }, admin)).id
  for (const userName of [lap, duyet]) {
    const userId = await addUser(admin, userName, userName, PW)
    for (const roleCode of ['ADMIN', 'CHIEF_ACCOUNTANT']) await call('POST', '/admin/grants', { userId, companyId: company, roleCode }, admin)
  }
  const token = async userName => (await call('POST', '/auth/login', { userName, password: PW })).token
  const [t1, t2] = [await token(lap), await token(duyet)], one = (m, p, b) => call(m, p, b, t1, company)
  await one('POST', '/fiscal-years', { code: '2026', startDate: '2026-01-01', endDate: '2026-12-31' })
  // Đúng nội dung bản đã phát hành trước đó: hai cột tăng, giảm chưa loại phần chuyển trong nội bộ TK 421.
  const form = JSON.parse(readFileSync(new URL('../../legal/TT99-2025/mau-B09-DN-V27-von-chu-so-huu.json', import.meta.url), 'utf8'))
  for (const l of form.lines) l.formula = l.formula?.replaceAll(/ - PS_[CD]\(421\* ; 421\*\)/g, '') ?? null
  await one('POST', '/report-definitions', form)
  const own = (await one('GET', '/report-definitions')).find(d => d.code === CODE)
  await call('POST', `/report-definitions/${own.id}/verify`, { note: 'Bản cũ' }, t2, company)

  const page = await browser.newPage(), log = []
  opened.push({ page, log }); page.on('console', m => log.push(m.text())); page.on('pageerror', e => log.push(e.message)); await answerConfirms(page)
  await page.goto(WEB + '/'); await page.getByLabel('Tên đăng nhập').fill(lap); await page.getByLabel('Mật khẩu').fill(PW); await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
  await page.locator(`button:has-text("${code}"), .quick-add-btn`).first().waitFor()
  if (!await page.locator('.quick-add-btn').count()) await page.locator('button', { hasText: code }).first().click()
  await visible(page, '.quick-add-btn')
  await goScreen(page, 'reports')
  await page.getByRole('button', { name: 'Mẫu báo cáo', exact: true }).click()
  const badge = page.getByRole('button', { name: `Xem bản mới của ${CODE}` })
  await badge.waitFor()
  assert.ok(await badge.evaluate(b => { const r = b.getBoundingClientRect(); return r.right <= b.closest('.scroll').getBoundingClientRect().right }), 'lời báo phải thấy ngay, không phải cuộn ngang')
  await shot(page, 'mau-cu-bao')
  await page.getByRole('button', { name: 'Chạy báo cáo', exact: true }).click()
  await page.locator('label', { hasText: /^Mẫu / }).locator('select').selectOption(own.id)
  await page.getByText(`Mẫu ${CODE} có bản mới kèm phần mềm`).waitFor()
  await page.getByRole('button', { name: 'Xem chỗ khác nhau' }).click()
  const box = page.getByRole('dialog')
  await box.getByText('Công thức, cột Cộng').first().waitFor()
  assert.equal(await box.locator('tbody tr').count(), 4)
  await shot(page, 'mau-cu-so-sanh')
  await box.getByRole('button', { name: 'Lấy bản mới làm bản nháp' }).click()
  await page.getByText(`Đã lấy bản mới của mẫu ${CODE} thành bản nháp phiên bản 2`).waitFor()
  await page.getByText('(phiên bản 2) đang chờ xác minh').waitFor()

  await page.getByRole('button', { name: 'Mẫu báo cáo', exact: true }).click()
  await page.getByLabel(`Xác minh ${CODE} v2`).waitFor()
  assert.equal(await page.getByText('Có bản mới', { exact: true }).count(), 0)
  await shot(page, 'mau-cu-danh-sach')
  const draft = (await one('GET', '/report-definitions')).find(d => d.code === CODE && d.version === 2)
  assert.equal(draft.status, 'Draft')
  await call('POST', `/report-definitions/${draft.id}/verify`, { note: 'Đối chiếu mẫu' }, t2, company)
  assert.deepEqual(await one('GET', '/report-library/updates'), [])
})
