// 27/12/2026: tạm ứng, hoàn ứng nhiều đợt từ đầu tới cuối như người dùng: đề nghị, duyệt, chi (in 02-TT, 03-TT), đợt 1 có hóa đơn GTGT,
// đợt 2 nộp lại phần thừa (in 04-TT từng đợt, 01-TT), tuổi nợ tại ngày và mục Sổ theo dõi tạm ứng của Trung tâm đối chiếu khớp sổ cái.
import test from 'node:test'
import assert from 'node:assert/strict'
import { call, capture, ctx, goScreen, isoToday, open, optionValue, pick, picked, postedJournal, postVoucher, printed } from './lib.mjs'

const today = isoToday()
const api = async (method, path, body, user = 'ketoan') => call(method, path, body, user === 'ketoan' ? ctx.preparerToken : await ctx.login(user), ctx.company)
const has = (paper, ...words) => { for (const w of words) assert.ok(paper.text.includes(w), `thiếu "${w}" trong:\n${paper.text}`) }
const print = async (page, box, button, no) => { await capture(page); await box.getByRole('button', { name: button, exact: true }).first().click(); const p = await printed(page, no); has(p, `Mẫu số ${no}`); return p }
const longDay = iso => { const [y, m, d] = iso.split('-'); return `Ngày ${d} tháng ${m} năm ${y}` }
const money = v => Number(v).toLocaleString('vi-VN')

test('Tạm ứng nhiều đợt: đề nghị, duyệt, chi, quyết toán có hóa đơn GTGT, nộp lại phần thừa, tuổi nợ và đối chiếu khớp sổ cái', { timeout: 240_000 }, async () => {
  const nv = ctx.P('NV02')
  await postedJournal('Quỹ để chi tạm ứng', [{ accountId: ctx.A('CASH'), side: 'D', amount: '20000000' }, { accountId: ctx.A('RETAINED'), side: 'C', amount: '20000000' }])

  // Người lập đề nghị trên màn hình.
  const page = await open('ketoan')
  await goScreen(page, 'advances')
  await page.getByRole('button', { name: 'Lập đề nghị tạm ứng' }).click()
  const form = page.getByRole('dialog')
  await pick(form.locator('label', { hasText: /^Người nhận/ }), nv)
  await form.locator('label', { hasText: /^Bộ phận/ }).locator('input').fill('Phòng kinh doanh')
  const amount = form.locator('label', { hasText: /^Số tiền/ }).locator('input'); await amount.fill('10000000'); await amount.press('Tab')
  await form.locator('label', { hasText: /^Lý do tạm ứng/ }).locator('input').fill('Công tác Đà Nẵng E2E')
  await form.getByRole('button', { name: 'Lập đề nghị' }).click(); await form.waitFor({ state: 'detached' })
  const a = (await api('GET', '/advances/page?search=Đà Nẵng E2E')).items[0]
  assert.equal(a.status, 'Requested'); assert.equal(a.department, 'Phòng kinh doanh')

  // Kế toán trưởng duyệt trên màn hình.
  const chief = await open('ktt')
  await goScreen(chief, 'advances')
  await chief.locator('tr', { hasText: a.number }).getByRole('button', { name: 'Duyệt / từ chối' }).click()
  const decide = chief.getByRole('dialog'); await decide.getByRole('button', { name: 'Duyệt', exact: true }).click(); await decide.waitFor({ state: 'detached' })

  // Chi tạm ứng bằng phiếu chi 02-TT.
  let row = (await api('GET', `/advances/${a.id}`)).row
  assert.equal(row.status, 'Approved')
  const pay = await api('POST', `/advances/${a.id}/payment-voucher?rowVersion=${row.rowVersion}`, { cashAccountId: ctx.A('CASH'), date: today })
  assert.equal(pay.voucherType, 'CP')
  await postVoucher(pay.id)
  await goScreen(page, 'vouchers', undefined, { open: { type: 'voucher', id: pay.id } }); await page.getByRole('button', { name: 'In chứng từ', exact: true }).first().waitFor()
  has(await print(page, page, 'In chứng từ', '02-TT'), 'PHIẾU CHI', '10.000.000 đồng', 'Có: CASH')

  // Đợt 1, một phần: khách sạn có hóa đơn GTGT 10%, vé xe không hóa đơn; phần còn lại giữ trên TK tạm ứng.
  row = (await api('GET', `/advances/${a.id}`)).row
  const first = await api('POST', `/advances/${a.id}/settle?rowVersion=${row.rowVersion}`, { date: today, handling: 'KEEP', cashAccountId: null, lines: [
    { expenseAccountId: ctx.A('EXP'), amount: '2000000', description: 'Khách sạn E2E', documentNo: '0000777', documentDate: today, kind: 'Expense', sellerName: 'Khách sạn thử', sellerTaxCode: '0400999888', invoiceSeries: '1C26TKS', vatRate: '10', vatAmount: '200000' },
    { expenseAccountId: ctx.A('EXP'), amount: '300000', description: 'Vé xe E2E', documentNo: null, documentDate: null, kind: 'Expense' }] })
  await postVoucher(first.voucher.id)
  const gj = await api('GET', `/vouchers/${first.voucher.id}`)
  assert.equal(gj.lines.filter(l => l.accountId === ctx.A('VATIN')).reduce((s, l) => s + Number(l.amount), 0), 200000)
  row = (await api('GET', `/advances/${a.id}`)).row
  assert.deepEqual([row.status, Number(row.outstanding)], ['PartiallySettled', 7500000])

  // Đợt 2: nộp lại toàn bộ phần còn lại bằng tiền mặt, không có dòng chi: phiếu thu 01-TT riêng.
  const back = await api('POST', `/advances/${a.id}/settle?rowVersion=${row.rowVersion}`, { date: today, handling: 'REFUND_NOW', refund: '7500000', cashAccountId: ctx.A('CASH'), lines: [] })
  assert.equal(back.voucher, null); assert.equal(back.cashVoucher.voucherType, 'CR')
  await postVoucher(back.cashVoucher.id)
  row = (await api('GET', `/advances/${a.id}`)).row
  assert.deepEqual([row.status, Number(row.outstanding), row.rounds], ['Settled', 0, 2])
  await goScreen(page, 'vouchers', undefined, { open: { type: 'voucher', id: back.cashVoucher.id } }); await page.getByRole('button', { name: 'In chứng từ', exact: true }).first().waitFor()
  has(await print(page, page, 'In chứng từ', '01-TT'), 'PHIẾU THU', '7.500.000 đồng', 'Nợ: CASH')

  // Xem khoản tạm ứng: 03-TT và 04-TT của từng đợt, ngày in là ngày quyết toán, đợt 2 mang số còn lại của đợt 1 ở mục I.1.
  await goScreen(page, 'advances')
  await page.locator('tr', { hasText: a.number }).getByRole('button', { name: 'Xem', exact: true }).click()
  const box = page.getByRole('dialog')
  has(await print(page, box, 'In giấy đề nghị', '03-TT'), 'GIẤY ĐỀ NGHỊ TẠM ỨNG', 'Công tác Đà Nẵng E2E', '10.000.000 đồng', 'Phòng kinh doanh')
  const rounds = box.locator('tbody tr').filter({ has: page.getByRole('button', { name: 'In 04-TT' }) })
  const r1 = await print(page, rounds.nth(0), 'In 04-TT', '04-TT')
  has(r1, 'GIẤY THANH TOÁN TIỀN TẠM ỨNG', longDay(today), 'Phòng kinh doanh', `Phiếu chi số ${pay.number}`, 'Khách sạn E2E', 'hóa đơn 1C26TKS số 0000777', 'trong đó thuế GTGT 200.000', money(2500000), money(7500000))
  const r2 = await print(page, rounds.nth(1), 'In 04-TT', '04-TT')
  has(r2, longDay(today), `${a.number}/2`, '1. Số tạm ứng các kỳ trước chưa chi hết', money(7500000), `Nộp lại (chứng từ thu số ${back.cashVoucher.number})`)
  assert.doesNotMatch(r2.text, /Khách sạn E2E/)

  // Tuổi nợ tại ngày: NV02 không còn nợ; mục Sổ theo dõi tạm ứng khớp sổ cái.
  assert.equal((await api('GET', `/advances/aging?asOf=${today}`)).filter(x => x.employeeId === nv).length, 0)
  const item = (await api('GET', `/reconciliation?from=${today.slice(0, 8)}01&to=${today}`)).items.find(i => i.code === 'ADVANCES')
  assert.ok(item, 'thiếu mục ADVANCES'); assert.equal(item.status, 'Matched', JSON.stringify(item.lines))
})

test('Quyết toán trên màn hình: chọn người bán trong danh mục, TK thuế gợi ý sẵn, trừ phần thừa vào đúng khoản lương phải trả', { timeout: 180_000 }, async () => {
  const nv = ctx.P('NV01'), seller = 'Nhà cung cấp B'
  await postedJournal('Quỹ chi tạm ứng ca trừ lương', [{ accountId: ctx.A('CASH'), side: 'D', amount: '5000000' }, { accountId: ctx.A('RETAINED'), side: 'C', amount: '5000000' }])
  const wage = await postedJournal('Lương phải trả ca trừ lương', [{ accountId: ctx.A('SAL_GEN'), side: 'D', amount: '8000000' }, { accountId: ctx.A('SAL_PAY'), side: 'C', amount: '8000000', partnerId: nv }])
  const made = await api('POST', '/advances', { employeeId: nv, purpose: 'Mua vật dụng E2E trừ lương', amount: '3000000', requestDate: today, dueDate: today })
  await api('POST', `/advances/${made.id}/decide?rowVersion=${made.rowVersion}`, { approve: true, note: 'Đồng ý' }, 'ktt')
  let row = (await api('GET', `/advances/${made.id}`)).row
  await postVoucher((await api('POST', `/advances/${made.id}/payment-voucher?rowVersion=${row.rowVersion}`, { cashAccountId: ctx.A('CASH'), date: today })).id)

  const page = await open('ketoan')
  await goScreen(page, 'advances')
  await page.locator('tr', { hasText: made.number }).getByRole('button', { name: 'Quyết toán đợt 1' }).click()
  const box = page.getByRole('dialog')
  await pick(box.locator('table').first().locator('tbody tr').first().locator('td').nth(1), ctx.A('EXP'))
  await box.getByLabel('Số tiền').first().fill('1000000')
  await box.getByLabel('Nội dung').fill('Văn phòng phẩm E2E')
  await box.getByLabel('Số chứng từ').fill('0000888'); await box.getByLabel('Ngày chứng từ').fill(today)
  await box.getByLabel('Có hóa đơn GTGT đầu vào').check()
  await pick(box.locator('label', { hasText: /^Người bán trong danh mục/ }), ctx.P('NCC01'))
  assert.equal(await box.getByLabel('Người bán', { exact: true }).inputValue(), seller)
  await box.getByLabel('MST người bán').fill('0400999777'); await box.getByLabel('Ký hiệu hóa đơn').fill('1C26TNC')
  await box.getByLabel('Thuế suất').fill('10'); await box.getByRole('button', { name: 'Tính thuế' }).click()
  assert.equal(await picked(box.locator('label', { hasText: /^TK thuế/ })), ctx.A('VATIN'))
  await box.getByLabel('Trừ vào lương').check()
  const wages = box.getByLabel('Khoản lương phải trả')
  const id = await optionValue(wages, wage.number); await wages.selectOption(id)
  await box.getByRole('button', { name: 'Lập đợt quyết toán' }).click(); await box.waitFor({ state: 'detached' })

  const round = (await api('GET', `/advances/${made.id}`)).rounds[0]
  await postVoucher(round.voucherId)
  row = (await api('GET', `/advances/${made.id}`)).row
  assert.deepEqual([row.status, Number(row.outstanding), Number(row.payroll)], ['Settled', 0, 1900000])
  const left = (await api('GET', `/settlement/open-items?accountId=${ctx.A('SAL_PAY')}&partnerId=${nv}&asOf=${today}`)).find(i => i.journalLineId === id)
  assert.equal(Number(left.open), 6100000)
})
