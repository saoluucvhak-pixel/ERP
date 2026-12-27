// Đợt 27/12/2026: mẫu chứng từ Phụ lục I (năm sổ S35 đến S52 ở detailbooks.e2e.mjs). Số liệu lập qua API rồi xem, in, xuất như người dùng.
import test from 'node:test'
import assert from 'node:assert/strict'
import { createHash, createHmac } from 'node:crypto'
import { readFileSync } from 'node:fs'
import { call, capture, ctx, goScreen, isoToday, labelled, newPartner, open, postedJournal, postVoucher, printed, saveDownload, stockDoc, stockIn, visible, warehouse } from './lib.mjs'

const today = isoToday()
const api = async (method, path, body, user = 'ketoan') => call(method, path, body, user === 'ketoan' ? ctx.preparerToken : await ctx.login(user), ctx.company)
const D = (account, side, amount, partnerId) => ({ accountId: account.length > 30 ? account : ctx.A(account), side, amount, partnerId })
const account = async (code, name, more = {}) => (await api('GET', '/accounts')).find(a => a.code === code)?.id ?? (await api('POST', '/accounts', { parentCode: null, code, name, ...more }, 'ktt')).id
const has = (paper, ...words) => { for (const w of words) assert.ok(paper.text.includes(w), `thiếu "${w}" trong:\n${paper.text}`) }
/** Bấm nút in của một khối, trả về bản in; mẫu của năm theo Thông tư 99 phải có ký hiệu và không được ghi là mẫu nội bộ. */
const print = async (page, box, button, no, title) => {
  await capture(page); await box.getByRole('button', { name: button, exact: true }).click()
  const p = await printed(page, no); has(p, `Mẫu số ${no}`, '99/2025/TT-BTC', title); assert.doesNotMatch(p.text, /Mẫu in nội bộ|Công báo/)
  return p
}
const excel = async (page, box, button, no, ...words) => {
  const file = await saveDownload(page, box.getByRole('button', { name: button, exact: true }), no), xml = readFileSync(await file.path(), 'utf8')
  for (const w of [`Mẫu số ${no}`, ...words]) assert.ok(xml.includes(w), `tệp ${no} thiếu "${w}"`)
}

test('01-TT, 02-TT: in và xuất phiếu thu, phiếu chi đúng số tiền thật, tài khoản và người ký', async () => {
  const kh = await newPartner('Customer'), page = await open('ketoan')
  const doc = async (type, event, more, line) => { const v = await api('POST', '/documents', { documentType: type, businessEvent: event, voucherDate: today, postingDate: today, mainAccountId: ctx.A('CASH'), partnerId: null, counterpartyName: 'Người giao dịch thử', attachedCount: 1, ...more, lines: [line] }); await postVoucher(v.id); return v }
  const thu = await doc('CR', 'CUSTOMER_RECEIPT', { partnerId: kh.id, description: 'Thu tiền hàng' }, { amount: '3500000' })
  const chi = await doc('CP', 'EXPENSE', { description: 'Mua giấy in' }, { amount: '250000', counterAccountId: ctx.A('EXP') })
  await goScreen(page, 'vouchers', undefined, { open: { type: 'voucher', id: thu.id } })
  const a = await print(page, page, 'In chứng từ', '01-TT', 'PHIẾU THU')
  has(a, `Số: ${thu.number}`, 'Nợ: CASH', 'Có: AR', 'Người giao dịch thử', '3.500.000 đồng', 'Ba triệu năm trăm nghìn đồng', 'Thủ quỹ', 'Người nộp tiền'); assert.equal(a.pages, 1)
  await excel(page, page.locator('.toolbar, .actions, .panel').filter({ has: page.getByRole('button', { name: 'In chứng từ' }) }).last(), 'Xuất Excel', '01-TT', '3500000', 'Thu tiền hàng')
  await goScreen(page, 'vouchers', undefined, { open: { type: 'voucher', id: chi.id } }); await visible(page, `text=${chi.number}`)
  has(await print(page, page, 'In chứng từ', '02-TT', 'PHIẾU CHI'), 'Nợ: EXP', 'Có: CASH', '250.000 đồng', 'Người nhận tiền')
})

test('01-VT, 02-VT, 05-VT: phiếu nhập, xuất và biên bản kiểm kê kho', async () => {
  const n = await stockIn(ctx.item('GOKEO'), '10', '1000000'), x = await stockDoc({ type: 'Issue', warehouseId: await warehouse('K-AVG'), lines: [{ itemId: ctx.item('GOKEO'), quantity: '2', counterAccountId: ctx.A('EXP') }] })
  const page = await open('ketoan')
  await goScreen(page, 'stock', undefined, { open: { type: 'stockDocument', id: n.id } }); await visible(page, `text=${n.number}`)
  const a = await print(page, page, 'In phiếu', '01-VT', 'PHIẾU NHẬP KHO'); has(a, 'Nợ: RAW', 'Có: RETAINED', 'Thực nhập', 'GOKEO', '1.000.000', 'Người giao hàng')
  await excel(page, page.locator('.toolbar, .actions, .form-row, .panel, div').filter({ has: page.getByRole('button', { name: 'In phiếu' }) }).last(), 'Xuất Excel', '01-VT', 'GOKEO', '1000000')
  await goScreen(page, 'vouchers'); await goScreen(page, 'stock', undefined, { open: { type: 'stockDocument', id: x.id } }); await visible(page, `text=${x.number}`)
  has(await print(page, page, 'In phiếu', '02-VT', 'PHIẾU XUẤT KHO'), 'Nợ: EXP', 'Có: RAW', 'Thực xuất', 'Người nhận hàng')

  await page.getByRole('button', { name: 'Kiểm kê', exact: true }).click()
  await labelled(page, 'Kho').locator('select').selectOption(await warehouse('K-AVG')); await page.getByRole('button', { name: 'Lấy tồn sổ sách' }).click()
  const box = page.getByLabel('Thực tế GOKEO'); await box.waitFor()
  const book = (await api('GET', `/stock/quantities?asOf=${today}&warehouseId=${await warehouse('K-AVG')}`)).find(r => r.itemCode === 'GOKEO').closingQty
  await box.fill(String(Number(book)).replace('.', ',')); await box.blur()
  const value = (await api('GET', `/reports/inventory-summary?from=${today}&to=${today}`)).find(r => r.warehouseCode === 'K-AVG' && r.itemCode === 'GOKEO').closingValue
  const c = await print(page, page, 'In biên bản', '05-VT', 'BIÊN BẢN TỔNG HỢP KIỂM KÊ'); has(c, Number(value).toLocaleString('vi-VN'), 'Phẩm chất'); assert.ok(c.sizes.every(([w, h]) => w > h), 'bảng 16 cột in ngang')
})

test('03-VT: biên bản kiểm nghiệm lấy số đạt, không đạt của phiếu', async () => {
  const s = await newPartner('Supplier'), d = await stockDoc({ type: 'Receipt', partnerId: s.id, warehouseId: await warehouse('K-AVG'), lines: [{ itemId: ctx.item('GOKEO'), quantity: '5', amount: '500000', counterAccountId: ctx.A('GRNI') }] }, false)
  await api('POST', '/cycles/procurement/inspections', { stockDocumentId: d.id, inspectionDate: today, inspector: 'Ban kiểm nghiệm thử', conclusion: 'Một phần ẩm', lines: [{ stockLineNo: 1, acceptedQty: '4', note: null }] })
  const page = await open('ketoan'); await goScreen(page, 'procurement')
  const row = page.locator('tr', { hasText: d.number }).filter({ has: page.getByRole('button', { name: 'In biên bản' }) })
  has(await print(page, row, 'In biên bản', '03-VT', 'BIÊN BẢN KIỂM NGHIỆM'), 'Ban kiểm nghiệm thử', 'GOKEO', 'Một phần ẩm', d.number)
  await excel(page, row, 'Xuất Excel', '03-VT', 'GOKEO')
})

test('03-TT, 04-TT, 08a-TT: tạm ứng và kiểm kê quỹ', async () => {
  const nv = ctx.P('NV01'), adv = await account('TAMUNG', 'Tạm ứng (thử)', { requiresPartner: true, balanceDisplay: 'GrossByPartner', openItemNature: 'Receivable' })
  assert.ok(adv); await api('POST', '/rules/role-mappings', { roleCode: 'ADVANCE', accountCode: 'TAMUNG' }, 'ktt')
  await postedJournal('Quỹ để tạm ứng', [D('CASH', 'D', '5000000'), D('RETAINED', 'C', '5000000')])
  const a = await api('POST', '/advances', { employeeId: nv, purpose: 'Công tác thử', amount: '2000000', requestDate: today, dueDate: today })
  await api('POST', `/advances/${a.id}/decide`, { approve: true, note: null }, 'ktt')
  await postVoucher((await api('POST', `/advances/${a.id}/payment-voucher`, { cashAccountId: ctx.A('CASH'), date: today })).id)
  await api('POST', `/advances/${a.id}/settle`, { date: today, cashAccountId: ctx.A('CASH'), lines: [{ expenseAccountId: ctx.A('EXP'), amount: '1500000', description: 'Vé xe thử', documentNo: 'HD7', documentDate: today }] })
  const page = await open('ketoan'), number = (await api('GET', `/advances/${a.id}`)).row.number
  await goScreen(page, 'advances'); await page.locator('tr', { hasText: number }).getByRole('button', { name: 'Xem', exact: true }).click()
  const box = page.getByRole('dialog')
  has(await print(page, box, 'In giấy đề nghị', '03-TT', 'GIẤY ĐỀ NGHỊ TẠM ỨNG'), 'Công tác thử', '2.000.000 đồng', 'Hai triệu đồng')
  has(await print(page, box, 'In giấy thanh toán', '04-TT', 'GIẤY THANH TOÁN TIỀN TẠM ỨNG'), 'Vé xe thử', 'HD7', '1.500.000', '500.000')
  await excel(page, box, 'Excel giấy thanh toán', '04-TT', '1500000')

  const c = await api('POST', '/cash-counts', { cashAccountId: ctx.A('CASH'), countDate: today, lines: [{ denomination: '500000', quantity: 3 }], note: null, participants: 'Ban kiểm kê thử' })
  await api('POST', `/cash-counts/${c.id}/confirm`, {}, 'ktt')
  const r = (await api('GET', `/cash-counts/${c.id}`)).row
  await goScreen(page, 'cashcount'); await page.locator('tr', { hasText: r.number }).getByRole('button', { name: 'Xem / In' }).click()
  has(await print(page, box, 'In biên bản', '08a-TT', 'KIỂM KÊ QUỸ'), '1.500.000', Number(r.bookBalance).toLocaleString('vi-VN'), 'Ban kiểm kê thử')
  await excel(page, box, 'Xuất Excel', '08a-TT', '1500000')
})

test('01-LĐTL: chỉ người có quyền xem lương mới in được bảng lương', async () => {
  const sorted = v => (v && typeof v === 'object' && !Array.isArray(v) ? Object.fromEntries(Object.keys(v).sort().map(k => [k, sorted(v[k])])) : Array.isArray(v) ? v.map(sorted) : v), text = v => JSON.stringify(sorted(v))
  const key = await api('POST', '/exchange/keys', { sourceSystem: 'LUONGTHU', keyId: 'K1' }, 'ktt'), id = `BL-${Date.now()}`
  const zero = { social_insurance: '0', health_insurance: '0', unemployment_insurance: '0' }
  const p = { schema_version: '1.0', package_id: id, event_id: `${id}-e`, source_system: 'LUONGTHU', company_code: 'DEV01', created_at: `${today}T09:00:00+07:00`, document_type: 'payroll', source_id: id, source_version: '1',
    payload: { period_from: `${today.slice(0, 8)}01`, period_to: today, posting_date: today, description: 'Lương thử', employees: [{ employee_code: 'NV01', expense_group: 'GENERAL', gross: '9000000', net: '8000000', deductions: { ...zero, social_insurance: '720000', personal_income_tax: '280000' }, employer: { ...zero, union_fee: '0' } }] } }
  p.checksum = { algorithm: 'SHA-256', value: createHash('sha256').update(text(p.payload)).digest('hex') }
  p.auth = { method: 'HMAC-SHA256', key_id: 'K1' }; p.auth.signature = createHmac('sha256', Buffer.from(key.secretBase64 ?? key.secret, 'base64')).update(text(p)).digest('base64')
  assert.equal((await api('POST', '/payroll/import?commit=true', p)).outcome, 'CREATED')
  const chief = await open('ktt'); await goScreen(chief, 'payroll')
  const row = chief.locator('tr', { hasText: id }); await row.first().waitFor()
  const a = await print(chief, row, 'In', '01-LĐTL', 'BẢNG THANH TOÁN TIỀN LƯƠNG'); has(a, 'Nhân viên A', '9.000.000', '720.000', '8.000.000', 'BHYT', 'BHTN', 'Bộ phận: …'); assert.ok(a.sizes.every(([w, h]) => w > h))
  await excel(chief, row, 'Xuất Excel', '01-LĐTL', '9000000')
  const other = await open('ketoan'); await goScreen(other, 'payroll'); const seen = other.locator('tr', { hasText: id }); await seen.first().waitFor()
  assert.equal(await seen.getByRole('button', { name: 'In', exact: true }).count(), 0)
  await assert.rejects(api('GET', `/payroll/sheets/${(await api('GET', `/payroll/sheets?from=${today}&to=${today}`)).find(x => x.sourceId === id).id}`), /403/)
})

test('01-TSCĐ, 05-TSCĐ: giao nhận và kiểm kê tài sản', async () => {
  await postedJournal('Mua máy để in biên bản', [D('FA', 'D', '7000000'), D('RETAINED', 'C', '7000000')])
  const line = (await api('GET', `/assets/cost-candidates?accountId=${ctx.A('FA')}`)).find(l => Number(l.lineAmount) - Number(l.assigned) >= 7000000), code = `MAU-${Date.now()}`
  const asset = await api('POST', '/assets', { code, name: 'Máy băm thử', class: 'FixedAsset', assetAccountId: ctx.A('FA'), accumulatedAccountId: ctx.A('FA_ACC'), expenseAccountId: ctx.A('DEP_EXP'), proration: 'FullMonth', residualValue: '0', usefulLifeMonths: 60, inServiceDate: today, costSources: [{ journalLineId: line.journalLineId, amount: '7000000' }] })
  await api('POST', `/assets/${asset.id}/activate`, {}, 'ktt')
  await api('POST', `/assets/${asset.id}/assign`, { department: 'Xưởng băm thử', custodian: 'Tổ trưởng thử', location: null, date: today, note: null })
  const page = await open('ktt'); await goScreen(page, 'assetcycle')
  const row = page.locator('tr', { hasText: code }).filter({ has: page.getByRole('button', { name: 'In biên bản bàn giao' }) })
  has(await print(page, row, 'In biên bản bàn giao', '01-TSCĐ', 'BIÊN BẢN GIAO NHẬN'), code, 'Máy băm thử', '7.000.000', 'Xưởng băm thử')
  await excel(page, row, 'Xuất Excel', '01-TSCĐ', code, '7000000')
  const count = await api('POST', '/assets/counts', { date: today, note: null }, 'ktt')
  await api('PUT', `/assets/counts/${count.id}/lines`, count.lines.map(l => ({ assetId: l.assetId, ...(l.assetId === asset.id ? { result: 'Missing', note: 'Chưa rõ nguyên nhân' } : { result: 'Found' }) })), 'ktt')
  await page.getByRole('button', { name: 'Tải lại' }).click(); await page.getByRole('button', { name: new RegExp(count.number) }).click()
  has(await print(page, page, 'In biên bản kiểm kê', '05-TSCĐ', 'BIÊN BẢN TỔNG HỢP KIỂM KÊ'), code, 'Chưa rõ nguyên nhân', '-7.000.000')
  await api('POST', `/assets/counts/${count.id}/cancel`, { reason: 'Dữ liệu thử' }, 'ktt')
})
