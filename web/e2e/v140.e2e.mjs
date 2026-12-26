// Đợt 26/12/2026: đầu năm mới chuyển lãi năm trước 4212 sang 4211 ngay ở màn Kỳ kế toán, trên một công ty riêng có năm trước đã khóa.
import test from 'node:test'
import assert from 'node:assert/strict'
import { mkdirSync } from 'node:fs'
import path from 'node:path'
import { WEB, addUser, answerConfirms, browser, call, ctx, goScreen, opened, visible } from './lib.mjs'

const shot = async (page, name) => { if (process.env.E2E_OUT) { mkdirSync(process.env.E2E_OUT, { recursive: true }); await page.screenshot({ path: path.join(process.env.E2E_OUT, `${name}.png`) }) } }

test('Chuyển lãi năm trước 4212 sang 4211: chờ khóa hết năm trước, xem trước rồi lập nháp, ghi sổ xong thì không lập lại được', { timeout: 180_000 }, async () => {
  const code = `LN${Date.now().toString(36).slice(-5)}`.toUpperCase(), PW = 'E2e-Lai-Lo-1', lap = `lap${code}`.toLowerCase(), duyet = `duyet${code}`.toLowerCase()
  const admin = await ctx.login('admin')
  const regimeVersionId = (await call('POST', '/admin/regime-versions', { regimeCode: 'TT99', regimeName: 'Chế độ kế toán doanh nghiệp', versionCode: code, effectiveFrom: '2025-01-01', effectiveTo: null, sources: [{ ruleGroup: 'BCTC', documentNo: 'TT99', issuedDate: null, article: null, url: null }] }, admin)).id
  const company = (await call('POST', '/admin/companies', { code, name: 'Công ty thử chuyển lãi', taxCode: null, functionalCurrency: 'VND', regimeVersionId }, admin)).id
  for (const userName of [lap, duyet]) {
    const userId = await addUser(admin, userName, userName, PW)
    for (const roleCode of ['ADMIN', 'CHIEF_ACCOUNTANT']) await call('POST', '/admin/grants', { userId, companyId: company, roleCode }, admin)
  }
  const token = async userName => (await call('POST', '/auth/login', { userName, password: PW })).token
  const [t1, t2] = [await token(lap), await token(duyet)], one = (m, p, b) => call(m, p, b, t1, company), two = (m, p, b) => call(m, p, b, t2, company)
  for (const y of ['2025', '2026']) await one('POST', '/fiscal-years', { code: y, startDate: `${y}-01-01`, endDate: `${y}-12-31` })
  const account = async (accountCode, name, cashKind = 'None') => (await one('POST', '/accounts', { code: accountCode, name, parentCode: null, isPostable: true, requiresPartner: false, balanceDisplay: 'Net', openItemNature: 'None', cashKind, negativeBalancePolicy: 'None' })).id
  const cash = await account('111', 'Tiền mặt', 'Cash'), prior = await account('4211', 'Lợi nhuận đến cuối năm trước'), current = await account('4212', 'Lợi nhuận năm nay')
  const post = async id => { let v = await one('GET', `/vouchers/${id}`); for (const [step, by] of [['submit', one], ['approve', two], ['post', two]]) v = await by('POST', `/vouchers/${id}/${step}?rowVersion=${v.rowVersion}`, {}) }
  await post((await one('POST', '/vouchers', { voucherType: 'GJ', voucherDate: '2025-12-31', postingDate: '2025-12-31', description: 'Lãi năm 2025 (thử)', lines: [{ accountId: cash, side: 'D', amount: '123456789' }, { accountId: current, side: 'C', amount: '123456789' }] })).id)

  const page = await browser.newPage(), log = []
  opened.push({ page, log }); page.on('console', m => log.push(m.text())); page.on('pageerror', e => log.push(e.message)); await answerConfirms(page)
  await page.goto(WEB + '/'); await page.getByLabel('Tên đăng nhập').fill(lap); await page.getByLabel('Mật khẩu').fill(PW); await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
  await page.locator(`button:has-text("${code}"), .quick-add-btn`).first().waitFor()
  if (!await page.locator('.quick-add-btn').count()) await page.locator('button', { hasText: code }).first().click()
  await visible(page, '.quick-add-btn')
  await goScreen(page, 'periods')
  const panel = page.getByLabel('Chuyển lãi/lỗ năm trước (4212 → 4211)').first(), start = panel.getByRole('button', { name: 'Xem trước và lập chứng từ' })
  await panel.getByText('Năm 2025 còn 12 kỳ chưa khóa').waitFor()
  assert.equal(await start.count(), 0)

  for (const p of (await two('GET', '/periods')).filter(p => p.startDate < '2026')) {
    const list = await two('GET', `/periods/${p.id}/close-checklist`)
    await two('POST', `/periods/${p.id}/lock`, { confirmations: list.items.filter(i => i.severity === 'Confirm').map(i => ({ code: i.code, reason: 'Dữ liệu thử' })), fingerprint: list.fingerprint })
  }
  await page.getByRole('button', { name: 'Tải lại' }).click()
  // Khóa kỳ đầu năm mà chưa chuyển thì bảng kiểm hỏi lý do.
  const item = page.locator('tr', { hasText: 'Lãi, lỗ năm trước đã chuyển sang lũy kế' }), checkJanuary = () => page.locator('tr', { hasText: '01/01/2026' }).getByRole('button', { name: 'Bảng kiểm và khóa sổ' }).click()
  await start.waitFor(); await checkJanuary()
  await item.getByText('Cần xác nhận').waitFor(); await item.getByText('Chưa lập chứng từ chuyển').waitFor()
  assert.equal(await item.getByRole('button').count(), 0)
  await page.waitForFunction(() => { const r = [...document.querySelectorAll('.panel strong')].find(x => x.textContent.startsWith('Bảng kiểm đóng kỳ'))?.getBoundingClientRect(); return r && r.top >= 0 && r.bottom <= innerHeight })
  const cells = await item.locator('td').evaluateAll(t => t.map(x => x.getBoundingClientRect().right)), frame = await item.evaluate(x => x.closest('.scroll').getBoundingClientRect().right)
  assert.ok(Math.max(...cells) <= frame + 1, 'câu giải thích phải đọc được mà không cuộn ngang')
  await shot(page, 'chuyen-lai-bang-kiem')
  await start.click()
  const box = page.getByRole('dialog')
  await box.getByText('ghi ngày 01/01/2026').waitFor()
  assert.deepEqual((await box.locator('tbody tr').allInnerTexts()).map(t => t.split('\t').map(x => x.trim())), [['4212 Lợi nhuận năm nay', '123.456.789', ''], ['4211 Lợi nhuận đến cuối năm trước', '', '123.456.789']])
  await shot(page, 'chuyen-lai-xem-truoc')
  await box.getByRole('button', { name: 'Tạo chứng từ nháp' }).click()
  await visible(page, 'text=/Đã tạo chứng từ chuyển lãi, lỗ năm trước/')
  await panel.getByText('chưa ghi sổ').waitFor()
  assert.equal(await start.count(), 0, 'đã có nháp thì không lập thêm')
  const rows = () => one('GET', '/closing/year-result'), voucher = (await rows()).find(r => r.yearCode === '2026').vouchers[0]
  const draft = await one('GET', `/vouchers/${voucher.id}`)
  assert.deepEqual([draft.status, draft.postingDate, draft.lines.map(l => [l.accountId, l.side])], ['Draft', '2026-01-01', [[current, 'D'], [prior, 'C']]])

  await post(voucher.id)
  await page.getByRole('button', { name: 'Tải lại' }).click()
  await panel.getByText(`Đã chuyển 123.456.789 bằng ${voucher.number}`).waitFor()
  assert.equal(await start.count(), 0)
  await shot(page, 'chuyen-lai-da-xong')
  await checkJanuary(); await item.getByText('Đạt', { exact: true }).waitFor()
  await panel.getByRole('button', { name: `Mở ${voucher.number}` }).click()
  await visible(page, `text=${voucher.number}`)
})
