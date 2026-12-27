// Đợt 27/12/2026: mẫu chứng từ Phụ lục I (năm sổ S35 đến S52 ở detailbooks.e2e.mjs). Số liệu lập qua API rồi xem, in, xuất như người dùng.
import test from 'node:test'
import assert from 'node:assert/strict'
import { createHash, createHmac } from 'node:crypto'
import { readFileSync } from 'node:fs'
import { answerConfirms, call, capture, ctx, goScreen, isoToday, labelled, newPartner, open, postedJournal, postVoucher, printed, saveDownload, stockDoc, stockIn, visible, warehouse } from './lib.mjs'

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

test('33 mẫu trống: in được từ Danh mục bản in, một trang, đúng tiêu đề và khổ giấy', { timeout: 200_000 }, async () => {
  const page = await open('ktt'); await capture(page); await goScreen(page, 'setup'); await page.getByRole('button', { name: 'Mẫu in', exact: true }).click(); await page.getByRole('button', { name: 'In mẫu trống 01-TT', exact: true }).waitFor()
  const names = (await page.getByRole('button', { name: /^In mẫu trống / }).allTextContents()).map(x => x.replace('In mẫu trống ', ''))
  assert.equal(new Set(names).size, 33); assert.equal(names.length, 33)
  const wide = ['01-LĐTL', '02-LĐTL', '03-LĐTL', '04-LĐTL', '07-LĐTL', '08-LĐTL', '05-VT', '04-TSCĐ', '05-TSCĐ', '06-TSCĐ'], titles = await page.evaluate(async () => { const m = await import('/src/blankforms.ts'), { STANDARD } = await import('/src/printlayout.ts'), d = { regime: 'TT99', functionalCurrency: 'VND', layout: STANDARD, debitAccounts: [], creditAccounts: [], valuesHidden: false, stockLines: null, attachedCount: null, facts: { company: {}, partners: {}, warehouses: {}, items: {}, accounts: {} } }; return Object.fromEntries(Object.entries(m.BLANK_FORMS).map(([no, f]) => [no, f(d).title])) })
  const wrong = []   // 08-LĐTL có 11 dòng tài khoản in sẵn, bản gốc cũng sang trang hai
  for (const no of names) {
    await page.getByRole('button', { name: `In mẫu trống ${no}`, exact: true }).click(); const p = await printed(page, `trong-${no}`)
    has(p, `Mẫu số ${no}`, '99/2025/TT-BTC'); assert.doesNotMatch(p.text, /Mẫu in nội bộ|Công báo|NHÁP|CHƯA GHI SỔ/i)
    if (!p.text.replace(/\s+/g, ' ').toUpperCase().includes(titles[no].toUpperCase())) wrong.push(`${no}: thiếu tiêu đề`)
    if (p.pages !== (no === '08-LĐTL' ? 2 : 1)) wrong.push(`${no}: ${p.pages} trang`)
    if (wide.includes(no) && p.sizes[0][0] < p.sizes[0][1]) wrong.push(`${no}: phải in ngang`)
  }
  assert.deepEqual(wrong, [])
})

test('01-TT, 02-TT, 05-TT, 06-TT, 09-TT: in và xuất phiếu thu, phiếu chi đúng số tiền thật, tài khoản và người ký', async () => {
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
  has(await print(page, page, 'In bảng kê chi tiền', '09-TT', 'BẢNG KÊ CHI TIỀN'), chi.number, '250.000', 'Hai trăm năm mươi nghìn đồng'); await excel(page, page, 'Excel bảng kê', '09-TT', '250000', 'Mua giấy in')
  assert.equal(await page.getByRole('button', { name: 'In biên lai thu tiền' }).count(), 0)
  await goScreen(page, 'vouchers', undefined, { open: { type: 'voucher', id: thu.id } }); await visible(page, `text=${thu.number}`)
  has(await print(page, page, 'In biên lai thu tiền', '06-TT', 'BIÊN LAI THU TIỀN'), thu.number, 'Người giao dịch thử', '3.500.000 đồng'); await excel(page, page, 'Excel biên lai', '06-TT', '3500000')
  const ncc = await newPartner('Supplier'), why = `Trả tiền hàng ${ncc.code}`; await api('POST', '/payment-orders', { bankAccountId: ctx.A('BANK'), partnerId: ncc.id, amount: '7250000', requestedDate: today, description: why, settleJournalLineId: null, businessEvent: 'SUPPLIER_PAYMENT' })
  await goScreen(page, 'bank'); const order = page.locator('tr', { hasText: why })
  has(await print(page, order, 'In giấy đề nghị thanh toán', '05-TT', 'GIẤY ĐỀ NGHỊ THANH TOÁN'), '7.250.000 đồng', 'Bảy triệu hai trăm năm mươi nghìn đồng'); await excel(page, order, 'Excel giấy đề nghị', '05-TT', '7250000')
})

test('01-VT, 02-VT, 05-VT, 07-VT: phiếu nhập, xuất, kiểm kê kho và bảng phân bổ vật liệu', async () => {
  const n = await stockIn(ctx.item('GOKEO'), '10', '1000000'), x = await stockDoc({ type: 'Issue', warehouseId: await warehouse('K-AVG'), lines: [{ itemId: ctx.item('GOKEO'), quantity: '2', counterAccountId: ctx.A('EXP') }] })
  const page = await open('ketoan')
  await goScreen(page, 'stock', undefined, { open: { type: 'stockDocument', id: n.id } }); await visible(page, `text=${n.number}`)
  const a = await print(page, page, 'In phiếu', '01-VT', 'PHIẾU NHẬP KHO'); has(a, 'Nợ: RAW', 'Có: RETAINED', 'Thực nhập', 'GOKEO', '1.000.000', 'Người giao hàng')
  await excel(page, page.locator('.toolbar, .actions, .form-row, .panel, div').filter({ has: page.getByRole('button', { name: 'In phiếu' }) }).last(), 'Xuất Excel', '01-VT', 'GOKEO', '1000000')
  await goScreen(page, 'vouchers'); await goScreen(page, 'stock', undefined, { open: { type: 'stockDocument', id: x.id } }); await visible(page, `text=${x.number}`)
  has(await print(page, page, 'In phiếu', '02-VT', 'PHIẾU XUẤT KHO'), 'Nợ: EXP', 'Có: RAW', 'Thực xuất', 'Người nhận hàng')

  await page.getByRole('button', { name: 'Kiểm kê', exact: true }).click(); await page.getByRole('button', { name: 'Lập biên bản kiểm kê' }).click()
  await labelled(page, 'Kho').locator('select').selectOption(await warehouse('K-AVG')); await page.getByRole('button', { name: 'Lấy tồn sổ sách' }).click()
  const box = page.getByLabel('Thực tế GOKEO'); await box.waitFor()
  const book = (await api('GET', `/stock/quantities?asOf=${today}&warehouseId=${await warehouse('K-AVG')}`)).find(r => r.itemCode === 'GOKEO').closingQty
  await box.fill(String(Number(book)).replace('.', ',')); await box.blur()
  await box.fill(String(Number(book) - 1).replace('.', ',')); await box.blur()
  const value = (await api('GET', `/reports/inventory-summary?from=${today}&to=${today}`)).find(r => r.warehouseCode === 'K-AVG' && r.itemCode === 'GOKEO').closingValue
  await page.getByLabel('Kém phẩm chất GOKEO').fill('1'); await page.getByLabel('Thành viên 1').fill('Nguyễn Văn A')
  await page.getByRole('button', { name: 'Lưu biên bản' }).click(); await visible(page, 'text=Đã lưu biên bản')
  await page.getByRole('table', { name: 'Biên bản kiểm kê kho' }).locator('tbody tr').first().getByRole('button', { name: 'Xem / In' }).click()
  const c = await print(page, page, 'In biên bản', '05-VT', 'BIÊN BẢN TỔNG HỢP KIỂM KÊ'); has(c, Number(value).toLocaleString('vi-VN'), 'Phẩm chất'); assert.ok(c.sizes.every(([w, h]) => w > h), 'bảng 16 cột in ngang')
  has(c, Math.round(Number(value) / Number(book)).toLocaleString('vi-VN'))   // thiếu 1 đơn vị: giá trị thiếu theo giá sổ
  has(c, 'Nguyễn Văn A', 'BẢN NHÁP')
  await page.locator('.modal').getByRole('button', { name: 'Đóng', exact: true }).last().click()
  await page.getByRole('button', { name: 'Nhập – xuất – tồn', exact: true }).click()
  const m = (await api('GET', `/voucher-forms/materials?month=${today.slice(0, 8)}01`)), exp = m.rows.find(r => r.code === 'EXP')
  has(await print(page, page, 'In bảng phân bổ vật liệu, dụng cụ', '07-VT', 'BẢNG PHÂN BỔ NGUYÊN LIỆU, VẬT LIỆU'), 'Tài khoản RAW', 'TK EXP', Number(Object.values(exp.amounts)[0]).toLocaleString('vi-VN'))
  await excel(page, page, 'Excel bảng phân bổ', '07-VT', 'TK EXP', Object.values(exp.amounts)[0])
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

test('01-LĐTL, 07-LĐTL, 08-LĐTL: chỉ người có quyền xem lương mới in được bảng lương', async () => {
  const sorted = v => (v && typeof v === 'object' && !Array.isArray(v) ? Object.fromEntries(Object.keys(v).sort().map(k => [k, sorted(v[k])])) : Array.isArray(v) ? v.map(sorted) : v), text = v => JSON.stringify(sorted(v))
  const key = await api('POST', '/exchange/keys', { sourceSystem: 'LUONGTHU', keyId: 'K1' }, 'ktt'), id = `BL-${Date.now()}`
  const zero = { social_insurance: '0', health_insurance: '0', unemployment_insurance: '0' }
  const p = { schema_version: '1.0', package_id: id, event_id: `${id}-e`, source_system: 'LUONGTHU', company_code: 'DEV01', created_at: `${today}T09:00:00+07:00`, document_type: 'payroll', source_id: id, source_version: '1',
    payload: { period_from: `${today.slice(0, 8)}01`, period_to: today, posting_date: today, description: 'Lương thử', employees: [{ employee_code: 'NV01', expense_group: 'GENERAL', gross: '9000000', net: '8000000', deductions: { ...zero, social_insurance: '720000', personal_income_tax: '280000' }, employer: { ...zero, social_insurance: '1575000', union_fee: '180000' } }] } }
  p.checksum = { algorithm: 'SHA-256', value: createHash('sha256').update(text(p.payload)).digest('hex') }
  p.auth = { method: 'HMAC-SHA256', key_id: 'K1' }; p.auth.signature = createHmac('sha256', Buffer.from(key.secretBase64 ?? key.secret, 'base64')).update(text(p)).digest('base64')
  assert.equal((await api('POST', '/payroll/import?commit=true', p)).outcome, 'CREATED')
  const chief = await open('ktt'); await goScreen(chief, 'payroll')
  const row = chief.locator('tr', { hasText: id }); await row.first().waitFor()
  const a = await print(chief, row, 'In', '01-LĐTL', 'BẢNG THANH TOÁN TIỀN LƯƠNG'); has(a, 'Nhân viên A', '9.000.000', '720.000', '8.000.000', 'BHYT', 'BHTN', 'Bộ phận: …'); assert.ok(a.sizes.every(([w, h]) => w > h))
  await excel(chief, row, 'Xuất Excel', '01-LĐTL', '9000000')
  const paid = await print(chief, row, 'In bảng kê trích nộp', '07-LĐTL', 'BẢNG KÊ TRÍCH NỘP'); has(paid, '2.295.000', '1.575.000', '720.000', '180.000')
  const split = await print(chief, row, 'In bảng phân bổ lương', '08-LĐTL', 'BẢNG PHÂN BỔ TIỀN LƯƠNG'); has(split, '9.000.000', '1.755.000', '2.475.000', '11.475.000')
  await excel(chief, row, 'Excel trích nộp', '07-LĐTL', '2295000'); await excel(chief, row, 'Excel phân bổ lương', '08-LĐTL', '11475000')
  const other = await open('ketoan'); await goScreen(other, 'payroll'); const seen = other.locator('tr', { hasText: id }); await seen.first().waitFor()
  for (const [b, no] of [['In bảng kê trích nộp', '07-LĐTL'], ['In bảng phân bổ lương', '08-LĐTL']]) assert.doesNotMatch((await print(other, seen, b, no, 'BẢNG')).text, /Nhân viên A|NV01/)
  assert.equal(await seen.getByRole('button', { name: 'In', exact: true }).count(), 0)
  await assert.rejects(api('GET', `/payroll/sheets/${(await api('GET', `/payroll/sheets?from=${today}&to=${today}`)).find(x => x.sourceId === id).id}`), /403/)
})

test('01-TSCĐ đến 06-TSCĐ: giao nhận, sửa chữa (bấm Gửi duyệt, Duyệt), kiểm kê, khấu hao, thanh lý', { timeout: 150_000 }, async () => {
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

  const fix = await api('POST', '/assets/repairs', { assetId: asset.id, type: 'Emergency', reportedDate: today, description: 'Hỏng bạc đạn', vendor: 'Cơ khí thử', assignedTech: 'Thợ thử', rootCause: 'Mòn', solutionPlan: 'Thay bạc đạn', estimatedLaborCost: '900000', materials: [] })
  const now = async () => (await api('GET', '/assets/repairs')).find(r => r.id === fix.id), number = (await now()).number, exact = name => ({ name, exact: true })
  await answerConfirms(page); await goScreen(page, 'assets'); await goScreen(page, 'assetcycle'); const wo = page.locator('tr', { hasText: number })
  await wo.getByRole('button', exact('Gửi duyệt')).click(); await wo.getByRole('button', exact('Duyệt')).click(); await wo.getByRole('button', exact('Duyệt')).waitFor({ state: 'detached' })
  assert.equal((await now()).status, 'Approved')
  await api('POST', `/assets/repairs/${fix.id}/start`, {}, 'ktt'); await api('POST', `/assets/repairs/${fix.id}/test`, { actualLaborCost: '950000', note: null }, 'ktt'); await api('POST', `/assets/repairs/${fix.id}/accept`, { passed: true, note: null }, 'ktt')
  await goScreen(page, 'assets'); await goScreen(page, 'assetcycle')
  has(await print(page, wo, 'In biên bản bàn giao sửa chữa', '03-TSCĐ', 'BIÊN BẢN BÀN GIAO TSCĐ SỬA CHỮA'), number, 'Thay bạc đạn', '900.000', '950.000', 'Thợ thử'); await excel(page, wo, 'Excel bàn giao sửa chữa', '03-TSCĐ', '950000')

  const period = (await api('GET', '/periods')).find(x => x.startDate <= today && x.endDate >= today), before = await api('GET', `/assets/depreciation-preview?periodId=${period.id}`)
  const run = await api('POST', `/assets/depreciation-runs?periodId=${period.id}&fingerprint=${before.fingerprint}`, {}, 'ktt'), sums = await api('GET', `/voucher-forms/depreciation?month=${today.slice(0, 8)}01`), vn = v => Number(v).toLocaleString('vi-VN')
  assert.ok(sums.hasRun && Number(sums.current.amount) >= 116666)
  await goScreen(page, 'depreciation'); const dep = page.locator('[data-section="dep-form"]')
  const k = await print(page, dep, 'In bảng phân bổ khấu hao', '06-TSCĐ', 'BẢNG TÍNH VÀ PHÂN BỔ KHẤU HAO'); has(k, 'IV. Số KH trích tháng này', 'TK DEP_EXP', vn(sums.current.amount), vn(sums.current.cost)); assert.doesNotMatch(k.text, /CHƯA CHẠY/); await excel(page, dep, 'Excel bảng phân bổ khấu hao', '06-TSCĐ', 'DEP_EXP', sums.current.amount)
  await api('POST', `/assets/depreciation-runs/${run.id ?? run.runId}/reverse`, { reason: 'Dữ liệu thử', date: today }, 'ktt')

  await api('POST', `/assets/${asset.id}/dispose`, { date: today, residualAccountId: ctx.A('EXP'), description: 'Hỏng không sửa được' }, 'ktt')
  await goScreen(page, 'assets'); const gone = page.locator('tr', { hasText: code }).first()
  has(await print(page, gone, 'In biên bản thanh lý', '02-TSCĐ', 'BIÊN BẢN THANH LÝ TSCĐ'), 'Máy băm thử', '7.000.000 đồng', 'Hỏng không sửa được', 'Trưởng Ban thanh lý'); await excel(page, gone, 'Excel thanh lý', '02-TSCĐ', '7000000')
})
