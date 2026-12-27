// Đợt 27/12/2026: chứng từ in theo mẫu của Phụ lục I Thông tư 99/2025/TT-BTC. Đặt E2E_OUT=<thư mục> để giữ PDF lại xem.
import test from 'node:test'
import assert from 'node:assert/strict'
import { createHash, createHmac } from 'node:crypto'
import { answerConfirms, call, capture, ctx, goScreen, isoToday, newPartner, open, postedJournal, postVoucher, printed, stockDoc, visible, warehouse } from './lib.mjs'

const day = isoToday(), tag = Date.now().toString(36).slice(-5).toUpperCase(), A4 = [595, 842], WIDE = [842, 595]
const maker = (method, path, body) => call(method, path, body, ctx.preparerToken, ctx.company)
const chief = async (method, path, body) => call(method, path, body, await ctx.login('ktt'), ctx.company)
const D = (code, side, amount, partnerId) => ({ accountId: ctx.A(code), side, amount, partnerId })
const print = async (page, button, name, size, texts, pages = 1) => {
  await button.click(); const p = await printed(page, name), flat = p.text.replace(/\s+/g, ' ')
  for (const t of texts) assert.ok(flat.includes(t), `${name}: thiếu "${t}" trong\n${flat.slice(0, 1500)}`)
  assert.deepEqual([p.sizes[0], p.pages], [size, pages], name); assert.doesNotMatch(p.text, /công báo/i); return flat
}
const button = (scope, name) => scope.getByRole('button', { name, exact: true })

test('33 mẫu trống đều in được, đúng khổ, đủ tiêu đề', { timeout: 150_000 }, async () => {
  const page = await open('ktt'); await capture(page); await goScreen(page, 'setup'); await button(page, 'Mẫu in').click(); await visible(page, 'text=Danh mục bản in')
  const forms = await page.evaluate(async () => (await import('/src/voucherforms.ts')).VOUCHER_FORMS.map(f => ({ no: f.no, title: f.title, wide: !!f.wide })))
  assert.equal(forms.length, 33)
  for (const f of forms) {
    await button(page, `In mẫu trống ${f.no}`).click(); const p = await printed(page, `trong-${f.no}`)
    assert.ok(p.text.toUpperCase().includes(f.title.toUpperCase()), f.no); assert.match(p.text, new RegExp(`Mẫu số ${f.no}`)); assert.match(p.text, /99\/2025\/TT-BTC/)
    assert.deepEqual([p.sizes[0], p.pages], [f.wide ? WIDE : A4, 1], f.no)
  }
})

test('Quỹ: bảng kê chi tiền, đề nghị và thanh toán tạm ứng, kiểm kê quỹ', { timeout: 120_000 }, async () => {
  await postedJournal('Quỹ đầu ngày', [D('CASH', 'D', '20000000'), D('RETAINED', 'C', '20000000')])
  const pay = await maker('POST', '/documents', { documentType: 'CP', businessEvent: 'EXPENSE', voucherDate: day, postingDate: day, description: `Chi tiếp khách ${tag}`, partnerId: null, mainAccountId: ctx.A('CASH'), counterpartyName: 'Người nhận thử', attachedCount: 1, lines: [{ amount: '1200000', counterAccountId: ctx.A('EXP') }] }); await postVoucher(pay.id)
  const page = await open('ktt'); await capture(page)
  await goScreen(page, 'vouchers', undefined, { open: { type: 'voucher', id: pay.id } }); await visible(page, `text=${pay.number}`)
  await print(page, button(page, 'In bảng kê chi tiền'), '09-TT', A4, ['BẢNG KÊ CHI TIỀN', '1.200.000', 'Một triệu hai trăm nghìn đồng', 'Mẫu số 09-TT'])

  await chief('POST', '/accounts', { code: `TU${tag}`, name: 'Tạm ứng thử', parentCode: null, isPostable: true, requiresPartner: true, balanceDisplay: 'GrossByPartner', openItemNature: 'Receivable', cashKind: 'None', negativeBalancePolicy: 'None' })
  await chief('POST', '/rules/role-mappings', { roleCode: 'ADVANCE', accountCode: `TU${tag}` })
  const get = await maker('POST', '/documents', { documentType: 'CR', businessEvent: 'CUSTOMER_RECEIPT', voucherDate: day, postingDate: day, description: `Thu khác ${tag}`, partnerId: ctx.P('KH01'), mainAccountId: ctx.A('CASH'), counterpartyName: 'Người nộp thử', attachedCount: 1, lines: [{ amount: '350000' }] }); await postVoucher(get.id)
  await goScreen(page, 'vouchers', undefined, { open: { type: 'voucher', id: get.id } }); await visible(page, `text=${get.number}`)
  await print(page, button(page, 'In biên lai thu tiền'), '06-TT', A4, ['BIÊN LAI THU TIỀN', 'Người nộp thử', '350.000', 'Ba trăm năm mươi nghìn đồng'])
  const ncc = await newPartner('Supplier'); await maker('POST', '/payment-orders', { bankAccountId: ctx.A('BANK'), partnerId: ncc.id, amount: '7250000', requestedDate: day, description: `Trả tiền hàng ${tag}`, settleJournalLineId: null, businessEvent: 'SUPPLIER_PAYMENT' })
  await goScreen(page, 'bank'); await print(page, button(page.locator('tr', { hasText: `Trả tiền hàng ${tag}` }), 'In giấy đề nghị thanh toán'), '05-TT', A4, ['GIẤY ĐỀ NGHỊ THANH TOÁN', '7.250.000', 'Bảy triệu hai trăm năm mươi nghìn đồng'])

  const nv = await newPartner('Employee'), adv = await maker('POST', '/advances', { employeeId: nv.id, purpose: `Công tác ${tag}`, amount: '5000000', requestDate: day, dueDate: day })
  await chief('POST', `/advances/${adv.id}/decide`, { approve: true, note: null })
  await postVoucher((await maker('POST', `/advances/${adv.id}/payment-voucher`, { cashAccountId: ctx.A('CASH'), date: day })).id)
  await postVoucher((await maker('POST', `/advances/${adv.id}/settle`, { date: day, cashAccountId: ctx.A('CASH'), lines: [{ expenseAccountId: ctx.A('EXP'), amount: '4200000', description: 'Vé xe', documentNo: 'HD7', documentDate: day }] })).id)
  await goScreen(page, 'advances'); await button(page.locator('tr', { hasText: `Công tác ${tag}` }), 'Xem').click(); const box = page.getByRole('dialog')
  await print(page, button(box, 'In giấy đề nghị'), '03-TT', A4, ['GIẤY ĐỀ NGHỊ TẠM ỨNG', '5.000.000 đồng', 'Năm triệu đồng'])
  await print(page, button(box, 'In giấy thanh toán tạm ứng'), '04-TT', A4, ['4.200.000', '800.000', 'Chứng từ số HD7'])
  await button(box, 'Đóng').last().click()

  const count = await maker('POST', '/cash-counts', { cashAccountId: ctx.A('CASH'), countDate: day, lines: [{ denomination: '500000', quantity: 3 }, { denomination: '20000', quantity: 1 }], note: 'Chờ xử lý', participants: 'Trần B' })
  await chief('POST', `/cash-counts/${count.id}/confirm`); await goScreen(page, 'cashcount')
  await button(page.locator('tr', { hasText: '1.520.000' }), 'Xem / In').click()
  await print(page, button(page.getByRole('dialog'), 'In biên bản'), '08a-TT', A4, ['BẢNG KIỂM KÊ QUỸ', '1.520.000', 'Chờ xử lý'])
})

test('Kho: phiếu nhập, xuất, kiểm nghiệm, kiểm kê, bảng phân bổ vật liệu', { timeout: 120_000 }, async () => {
  const ncc = await newPartner('Supplier'), dam = ctx.item('GOKEO'), kho = await warehouse('K-AVG')
  const receipt = await stockDoc({ type: 'Receipt', warehouseId: kho, partnerId: ncc.id, lines: [{ itemId: dam, quantity: '10', amount: '5000000', counterAccountId: ctx.A('AP') }] })
  await maker('POST', '/cycles/procurement/inspections', { stockDocumentId: receipt.id, inspectionDate: day, inspector: `Người kiểm ${tag}`, conclusion: 'Đạt một phần', lines: [{ stockLineNo: 1, acceptedQty: '9.5', note: 'Ẩm' }] })
  const issue = await stockDoc({ type: 'Issue', warehouseId: kho, lines: [{ itemId: dam, quantity: '2', counterAccountId: ctx.A('EXP') }] })
  const page = await open('ktt'); await capture(page); await answerConfirms(page)
  for (const [doc, no, title, codes] of [[receipt, '01-VT', 'PHIẾU NHẬP KHO', ['Nợ: RAW', 'Có: AP', '5.000.000', 'Năm triệu đồng']], [issue, '02-VT', 'PHIẾU XUẤT KHO', ['Nợ: EXP', 'Có: RAW']]]) {
    await goScreen(page, 'stock', undefined, { stockTab: 'docs', open: { type: 'stockDocument', id: doc.id } })
    await print(page, button(page, 'In phiếu').first(), no, A4, [title, `Mẫu số ${no}`, ...codes])
  }
  await goScreen(page, 'procurement'); const row = page.locator('tr', { hasText: receipt.number }).filter({ has: page.getByRole('button', { name: 'In biên bản' }) })
  await print(page, row.getByRole('button', { name: 'In biên bản' }), '03-VT', A4, ['BIÊN BẢN KIỂM NGHIỆM', '9,5', '0,5', `Người kiểm ${tag}`])
  await goScreen(page, 'stock', undefined, { stockTab: 'summary' })
  await print(page, button(page, 'In bảng phân bổ vật liệu, dụng cụ'), '07-VT', A4, ['BẢNG PHÂN BỔ NGUYÊN LIỆU, VẬT LIỆU', 'Tài khoản RAW', 'TK EXP'])
  await button(page, 'Kiểm kê').click(); await page.locator('label', { hasText: /^Kho/ }).locator('select').selectOption(kho); await button(page, 'Lấy tồn sổ sách').click()
  const print05 = button(page, 'In biên bản'); await print05.isEnabled(); await page.locator('tr', { hasText: 'GOKEO' }).first().waitFor()
  await print(page, print05, '05-VT', WIDE, ['KIỂM KÊ VẬT TƯ', 'Gỗ keo nguyên liệu', '4.000.000'])
})

test('Tài sản: bàn giao, sửa chữa, kiểm kê, khấu hao, thanh lý', { timeout: 150_000 }, async () => {
  const ncc = await newPartner('Supplier'), code = `TS${tag}`, v = await postedJournal(`Mua ${code}`, [D('FA', 'D', '60000000'), D('AP', 'C', '60000000', ncc.id)])
  const line = (await maker('GET', `/assets/cost-candidates?accountId=${ctx.A('FA')}`)).find(x => x.voucherNumber === v.number)
  const asset = await maker('POST', '/assets', { code, name: 'Máy nghiền thử', class: 'FixedAsset', assetAccountId: ctx.A('FA'), accumulatedAccountId: ctx.A('FA_ACC'), expenseAccountId: ctx.A('DEP_EXP'), proration: 'FullMonth', residualValue: '0', usefulLifeMonths: 60, inServiceDate: day, costSources: [{ journalLineId: line.journalLineId, amount: '60000000' }] })
  await chief('POST', `/assets/${asset.id}/activate`); await chief('PUT', `/assets/${asset.id}/profile`, { specs: 'MX-5', origin: 'Nhật Bản', madeYear: 2024, capacity: '5 tấn/giờ', handoverNo: 'BB07', handoverDate: day, suspendedOn: null, suspendReason: null, accessories: [{ name: 'Mô tơ dự phòng', unit: 'cái', quantity: '2', value: '1500000' }] })
  await chief('POST', `/assets/${asset.id}/assign`, { department: `Xưởng ${tag}`, custodian: 'Lê C', location: 'Nhà A', date: day, note: null, documentNo: 'BB07' })
  const page = await open('ktt'); await capture(page); await answerConfirms(page)
  await goScreen(page, 'assetcycle'); 
  await print(page, page.locator('tr', { hasText: code }).getByRole('button', { name: 'In biên bản bàn giao' }), '01-TSCĐ', WIDE, ['BIÊN BẢN GIAO NHẬN', 'Máy nghiền thử', 'Nhật Bản', '60.000.000', 'Mô tơ dự phòng'], 2)

  const fix = await maker('POST', '/assets/repairs', { assetId: asset.id, type: 'Emergency', reportedDate: day, description: 'Hỏng bạc đạn', vendor: 'Cơ khí Bình', assignedTech: 'Ngô D', rootCause: 'Mòn', solutionPlan: 'Thay bạc đạn', estimatedLaborCost: '900000', materials: [] })
  const now = async () => (await chief('GET', '/assets/repairs')).find(r => r.id === fix.id)
  await goScreen(page, 'assets'); await goScreen(page, 'assetcycle'); const wo = page.locator('tr', { hasText: (await now()).number })   // gửi duyệt và duyệt bấm trên màn: nút cần đúng phiên bản dòng
  await button(wo, 'Gửi duyệt').click(); await button(wo, 'Duyệt').click(); await button(wo, 'Duyệt').waitFor({ state: 'detached' })
  await chief('POST', `/assets/repairs/${fix.id}/start`); await chief('POST', `/assets/repairs/${fix.id}/test`, { actualLaborCost: '950000', note: null }); await chief('POST', `/assets/repairs/${fix.id}/accept`, { passed: true, note: null })
  await goScreen(page, 'assets'); await goScreen(page, 'assetcycle'); await print(page, page.locator('tr', { hasText: (await now()).number }).getByRole('button', { name: 'In biên bản bàn giao sửa chữa' }), '03-TSCĐ', A4, ['Thay bạc đạn', '900.000', '950.000', 'Ngô D'])

  await chief('POST', '/assets/counts', { date: day, note: 'Kiểm kê thử' }); const count = (await chief('GET', '/assets/counts')).find(c => c.status === 'Draft')
  await chief('PUT', `/assets/counts/${count.id}/lines`, count.lines.map(l => ({ assetId: l.assetId, result: l.assetId === asset.id ? 'Missing' : 'Found', actualDepartment: null, note: l.assetId === asset.id ? 'Không thấy tại xưởng' : null })))
  await button(page, 'Tải lại').click(); await page.getByRole('button', { name: new RegExp(`^${count.number} ·`) }).click()
  await print(page, page.getByRole('button', { name: 'In biên bản kiểm kê TSCĐ' }), '05-TSCĐ', WIDE, ['KIỂM KÊ TÀI SẢN CỐ ĐỊNH', code, '-60.000.000'])

  await goScreen(page, 'depreciation'); await print(page, button(page, 'In bảng tính và phân bổ khấu hao'), '06-TSCĐ', WIDE, ['BẢNG TÍNH VÀ PHÂN BỔ KHẤU HAO'])
  await chief('POST', `/assets/${asset.id}/dispose`, { date: day, residualAccountId: ctx.A('EXP'), description: 'Hỏng không sửa được' })
  await goScreen(page, 'assets'); await print(page, page.locator('tr', { hasText: code }).first().getByRole('button', { name: 'In biên bản thanh lý' }), '02-TSCĐ', A4, ['BIÊN BẢN THANH LÝ', 'Máy nghiền thử', '60.000.000 đồng'])
})

test('Lương: bảng thanh toán, trích nộp, phân bổ khớp gói lương', { timeout: 120_000 }, async () => {
  const roles = ['PAYROLL_EXPENSE_GENERAL', 'PAYROLL_PAYABLE', 'PAYROLL_SI_PAYABLE', 'PAYROLL_HI_PAYABLE', 'PAYROLL_UI_PAYABLE', 'PAYROLL_PIT_PAYABLE', 'PAYROLL_UNION_PAYABLE']
  for (const role of roles) {
    const code = `L${roles.indexOf(role)}${tag}`, pay = role === 'PAYROLL_PAYABLE'
    await chief('POST', '/accounts', { code, name: `Tài khoản ${role}`, parentCode: null, isPostable: true, requiresPartner: pay, balanceDisplay: pay ? 'GrossByPartner' : 'Net', openItemNature: pay ? 'Payable' : 'None', cashKind: 'None', negativeBalancePolicy: 'None' })
    await chief('POST', '/rules/role-mappings', { roleCode: role, accountCode: code })
  }
  const nv = await newPartner('Employee'), key = await chief('POST', '/exchange/keys', { sourceSystem: `HR${tag}`, keyId: `k-${tag}` })
  const canon = v => (Array.isArray(v) ? `[${v.map(canon).join(',')}]` : v && typeof v === 'object' ? `{${Object.keys(v).sort().map(k => `${JSON.stringify(k)}:${canon(v[k])}`).join(',')}}` : JSON.stringify(v))
  const company = (await maker('GET', '/me/companies')).find(c => c.id === ctx.company).code, month = day.slice(0, 7)
  const pack = { schema_version: '1.0', package_id: `PKG-${tag}`, event_id: `evt-${tag}`, source_system: `HR${tag}`, company_code: company, created_at: `${day}T09:00:00+07:00`, document_type: 'payroll', source_id: `BL-${tag}`, source_version: '1',
    payload: { period_from: `${month}-01`, period_to: day, posting_date: day, description: 'Bảng lương thử', employees: [{ employee_code: nv.code, expense_group: 'ADMIN', gross: '20000000', net: '16900000', deductions: { social_insurance: '1600000', health_insurance: '300000', unemployment_insurance: '200000', personal_income_tax: '1000000' }, employer: { social_insurance: '3500000', health_insurance: '600000', unemployment_insurance: '200000', union_fee: '400000' } }] } }
  pack.checksum = { algorithm: 'SHA-256', value: createHash('sha256').update(canon(pack.payload)).digest('hex') }
  const auth = { method: 'HMAC-SHA256', key_id: `k-${tag}` }; pack.auth = { ...auth, signature: createHmac('sha256', Buffer.from(key.secretBase64, 'base64')).update(canon({ ...pack, auth })).digest('base64') }
  const done = await maker('POST', '/payroll/import?commit=true', pack); assert.equal(done.outcome, 'CREATED', JSON.stringify(done)); await postVoucher(done.voucherId)
  const page = await open('ktt'); await capture(page); await goScreen(page, 'payroll'); const row = page.locator('tr', { hasText: `BL-${tag}` }).first()
  await print(page, button(row, 'In bảng lương'), '01-LĐTL', WIDE, ['BẢNG THANH TOÁN TIỀN LƯƠNG', '20.000.000', '16.900.000'])
  await print(page, button(row, 'In bảng kê trích nộp'), '07-LĐTL', WIDE, ['6.400.000', '2.100.000', '4.300.000'])
  await print(page, button(row, 'In bảng phân bổ'), '08-LĐTL', WIDE, ['BẢNG PHÂN BỔ', '4.700.000', `TK L0${tag}`])
})
