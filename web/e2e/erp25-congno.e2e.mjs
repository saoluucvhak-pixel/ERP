// ERP 25 (01/01/2027): khoản công nợ còn mở để chọn khi quyết toán tạm ứng (trừ lương) và khi chuyển nợ thành vốn tải theo đúng ngày đang nhập.
// Đổi ngày thì bỏ lựa chọn cũ và tải lại; mạng lỗi thì báo lỗi kèm Thử lại, không coi là hết nợ và không để lại danh sách của ngày trước.
import test from 'node:test'
import assert from 'node:assert/strict'
import { call, ctx, goScreen, isoToday, labelled, newPartner, open, optionValue, pick, postedJournal, postVoucher, visible } from './lib.mjs'

const today = isoToday()
const yesterday = (() => { const d = new Date(`${today}T12:00:00`); d.setDate(d.getDate() - 1); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}` })()
const api = async (method, path, body, user = 'ketoan') => call(method, path, body, user === 'ketoan' ? ctx.preparerToken : await ctx.login(user), ctx.company)
const OPEN_ITEMS = '**/settlement/open-items**'

test('Quyết toán tạm ứng, trừ lương: đổi ngày tải lại khoản lương, lỗi mạng có Thử lại, lựa chọn cũ bị bỏ', { timeout: 180_000 }, async () => {
  const nv = ctx.P('NV01')
  await postedJournal('Quỹ chi tạm ứng ERP 25', [{ accountId: ctx.A('CASH'), side: 'D', amount: '5000000' }, { accountId: ctx.A('RETAINED'), side: 'C', amount: '5000000' }])
  const wage = await postedJournal('Lương phải trả ERP 25', [{ accountId: ctx.A('SAL_GEN'), side: 'D', amount: '8000000' }, { accountId: ctx.A('SAL_PAY'), side: 'C', amount: '8000000', partnerId: nv }])
  const made = await api('POST', '/advances', { employeeId: nv, purpose: 'Tạm ứng ERP 25 đổi ngày', amount: '3000000', requestDate: today, dueDate: today })
  await api('POST', `/advances/${made.id}/decide?rowVersion=${made.rowVersion}`, { approve: true, note: 'Đồng ý' }, 'ktt')
  const row = (await api('GET', `/advances/${made.id}`)).row
  await postVoucher((await api('POST', `/advances/${made.id}/payment-voucher?rowVersion=${row.rowVersion}`, { cashAccountId: ctx.A('CASH'), date: today })).id)

  const page = await open('ketoan')
  await goScreen(page, 'advances')
  await page.locator('tr', { hasText: made.number }).getByRole('button', { name: 'Quyết toán đợt 1' }).click()
  const box = page.getByRole('dialog')
  await pick(box.locator('table').first().locator('tbody tr').first().locator('td').nth(1), ctx.A('EXP'))
  await box.getByLabel('Số tiền').first().fill('1000000')
  await box.getByLabel('Trừ vào lương').check()
  const wages = box.getByLabel('Khoản lương phải trả'), date = box.locator('label', { hasText: /^Ngày quyết toán/ }).locator('input')
  const id = await optionValue(wages, wage.number); await wages.selectOption(id)

  // Mạng lỗi khi tải khoản lương của ngày mới: báo lỗi, không hiện "chưa có khoản lương", lựa chọn của ngày cũ đã bị bỏ.
  let calls = 0
  await page.route(OPEN_ITEMS, r => { calls++; return r.abort() })
  await date.fill(yesterday)
  await box.getByText('Chưa tải được khoản lương phải trả').waitFor()
  assert.ok(calls >= 1)
  assert.equal(await wages.inputValue(), '')
  assert.equal(await wages.locator('option', { hasText: wage.number }).count(), 0)
  assert.equal(await box.getByText('Nhân viên chưa có khoản lương phải trả còn mở').count(), 0)

  // Mạng hồi phục, bấm Thử lại: hôm qua khoản lương chưa ghi sổ nên đúng là chưa có khoản nào.
  await page.unroute(OPEN_ITEMS)
  await box.getByRole('button', { name: 'Thử lại' }).click()
  await box.getByText('Nhân viên chưa có khoản lương phải trả còn mở tại ngày').waitFor()

  // Về lại hôm nay: khoản lương hiện lại nhưng phải chọn lại; chưa chọn thì không lập được đợt.
  await date.fill(today)
  await wages.locator('option', { hasText: wage.number }).waitFor({ state: 'attached' })
  assert.equal(await wages.inputValue(), '')
  await box.getByRole('button', { name: 'Lập đợt quyết toán' }).click()
  await visible(page, 'text=chọn khoản lương phải trả của nhân viên để trừ')
  await wages.selectOption(id)
  await box.getByRole('button', { name: 'Lập đợt quyết toán' }).click(); await box.waitFor({ state: 'detached' })
  const round = (await api('GET', `/advances/${made.id}`)).rounds[0]
  assert.equal(Number(round.payroll), 2000000)
})

test('Chuyển nợ thành vốn: đổi ngày khi tải lỗi không còn chọn được khoản của ngày trước', { timeout: 120_000 }, async () => {
  const hit = (await api('GET', '/accounts')).find(a => a.code === 'VONGOP') ?? await api('POST', '/accounts', { parentCode: null, code: 'VONGOP', name: 'VONGOP (thử)' }, 'ktt')
  assert.ok(hit)
  await api('POST', '/rules/role-mappings', { roleCode: 'CAPITAL_CONTRIBUTED', accountCode: 'VONGOP' }, 'ktt')
  const p = await newPartner('Supplier')
  await api('POST', '/equity/shareholders', { partnerId: p.id, committedCapital: '1000000000', isIndividual: true }, 'ktt')
  const debt = await postedJournal(`Nợ cổ đông ${p.code}`, [{ accountId: ctx.A('EXP'), side: 'D', amount: '5000000' }, { accountId: ctx.A('AP'), side: 'C', amount: '5000000', partnerId: p.id }])

  const page = await open('ketoan'); await goScreen(page, 'equity', undefined, { tab: 'moves' })
  const holder = labelled(page, 'Chủ sở hữu').locator('select')
  await holder.locator('option', { hasText: p.code }).waitFor({ state: 'attached' })
  await holder.selectOption(await holder.locator('option', { hasText: p.code }).first().getAttribute('value'))
  await labelled(page, 'Hình thức').locator('select').selectOption('account')
  await pick(page.locator('label', { hasText: /^Tài khoản đối ứng/ }).getByRole('combobox'), ctx.A('AP'))
  const debts = page.locator('label', { hasText: /^Khoản công nợ/ }).locator('select'), date = page.locator('label', { hasText: /^Ngày$/ }).first().locator('input')
  await debts.locator('option', { hasText: debt.number }).waitFor({ state: 'attached' })
  await debts.selectOption(await optionValue(debts, debt.number))

  await page.route(OPEN_ITEMS, r => r.abort())
  await date.fill(yesterday)
  await page.getByText('Chưa tải được khoản công nợ').waitFor()
  assert.equal(await debts.inputValue(), '')
  assert.equal(await debts.locator('option', { hasText: debt.number }).count(), 0)      // danh sách của hôm nay không còn để chọn
  assert.ok(await debts.isDisabled())

  await page.unroute(OPEN_ITEMS)
  await page.getByRole('button', { name: 'Thử lại' }).click()
  await page.getByText('Không còn khoản công nợ nào còn mở tại ngày').waitFor()
  await date.fill(today)
  await debts.locator('option', { hasText: debt.number }).waitFor({ state: 'attached' })
  assert.equal(await debts.inputValue(), '')
})
