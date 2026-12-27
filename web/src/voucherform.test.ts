import { test } from 'node:test'
import assert from 'node:assert/strict'
import type { Voucher } from './api.ts'
import type { PrintData } from './printdata.ts'
import { STANDARD } from './printlayout.ts'
import { advanceRequestForm, advanceSettleForm, assetCountForm, cashCountForm, departmentLine, excelForm, handoverForm, inspectionForm, payrollForm, stockCountForm, stockForm, voucherForm, voucherHead, type AdvancePrint, type FormLine, type PayrollPrint } from './voucherform.ts'

const data = (o: Partial<PrintData> = {}): PrintData => ({ type: 'voucher', id: 'v', factsFrozen: true, legacy: false, capturedAt: null, functionalCurrency: 'VND', functionalCurrencyName: 'Đồng', money: null, attachedCount: 2, stockLines: null, valuesHidden: false, layout: STANDARD, layoutName: '', logo: null, personal: false,
  regime: 'TT99', debitAccounts: [], creditAccounts: [], facts: { company: { name: 'Công ty', taxCode: null, address: null }, partners: { p: { code: 'KH01', name: 'Khách A', taxCode: '01', address: 'Đà Nẵng' } }, payer: null, warehouses: { w: { code: 'K1', name: 'Kho gỗ' } },
    items: { i: { code: 'GO', name: 'Gỗ keo', unit: 'tấn' } }, accounts: { cash: { code: '1111', name: 'Tiền', cash: true }, ar: { code: '131', name: 'Phải thu', cash: false }, fee: { code: '642', name: 'Phí', cash: false } } }, ...o })
const voucher = (o: Partial<Voucher>) => ({ id: 'v', number: 'PT01', voucherType: 'CR', status: 'Posted', voucherDate: '2026-03-05', postingDate: '2026-03-05', description: 'Thu nợ', totalDebit: '1000', totalCredit: '1000', rowVersion: 1, reversesVoucherId: null, partnerId: 'p',
  lines: [{ lineNo: 1, accountId: 'cash', side: 'D', amount: '980' }, { lineNo: 2, accountId: 'fee', side: 'D', amount: '20' }, { lineNo: 3, accountId: 'ar', side: 'C', amount: '1000', partnerId: 'p' }], ...o }) as unknown as Voucher
const text = (lines: FormLine[] = []) => lines.map(l => (typeof l === 'string' ? l : `${l.label}: ${l.value}`))
const titles = (f: { signers: { title: string }[] }) => f.signers.map(x => x.title)
const letters = (f: { tables: { columns: { letter?: string }[] }[] }, k = 0) => f.tables[k].columns.map(c => c.letter).join(' ')
const wide = (f: { tables: { columns: unknown[]; rows: unknown[][]; totals?: unknown[][] }[] }) => f.tables.every(t => [...t.rows, ...(t.totals ?? [])].every(r => r.length === t.columns.length))
const inward = { inward: true, amount: '980', currency: null, currencyName: null, foreignAmount: null, rate: null }

test('01-TT, 02-TT: tiền thật vào ra, tài khoản Nợ, Có đúng bên, người ký theo thứ tự của mẫu', () => {
  const f = voucherForm(voucher({}), data({ money: inward }))
  assert.equal(f.no, '01-TT'); assert.deepEqual(text(f.refs), ['Quyển số: ………', 'Số: PT01', 'Nợ: 1111', 'Có: 642, 131'])
  assert.deepEqual(text(f.lines).slice(0, 5), ['Họ và tên người nộp tiền: Khách A', 'Địa chỉ: Đà Nẵng. Mã số thuế: 01', 'Lý do nộp: Thu nợ', 'Số tiền: 980 đồng', 'Viết bằng chữ: Chín trăm tám mươi đồng'])
  assert.deepEqual(titles(f), ['Giám đốc', 'Kế toán trưởng', 'Người nộp tiền', 'Người lập phiếu', 'Thủ quỹ'])
  assert.ok(text(f.tail).includes('(Liên gửi ra ngoài phải đóng dấu)'))
  const out = voucherForm(voucher({ voucherType: 'CP', number: 'PC01', status: 'Draft' }), data({ money: { ...inward, inward: false, currency: 'USD', currencyName: 'đô la Mỹ', foreignAmount: '10', amount: '250000', rate: '25000' } }))
  assert.equal(out.no, '02-TT'); assert.match(out.stamp!, /NHÁP, CHƯA GHI SỔ/); assert.deepEqual(titles(out), ['Giám đốc', 'Kế toán trưởng', 'Thủ quỹ', 'Người lập phiếu', 'Người nhận tiền'])
  assert.ok(text(out.lines).includes('Số tiền: 10 USD')); assert.ok(text(out.tail).includes('+ Tỷ giá ngoại tệ (vàng bạc, đá quý): 25.000')); assert.ok(text(out.tail).includes('+ Số tiền quy đổi: 250.000 đồng'))
  // Bút toán đảo phiếu thu là tiền đi ra: in dạng phiếu kế toán. Báo Có ngân hàng không có mẫu riêng nên không ghi ký hiệu.
  const back = voucherForm(voucher({}), data({ money: { ...inward, inward: false } })); assert.equal(back.no, null); assert.ok(wide(back)); assert.match(text(back.after).join(), /Tiền thực chi: 980 đồng/)
  assert.equal(voucherForm(voucher({ voucherType: 'BR' }), data({ money: inward })).no, null)
})

test('Ký hiệu mẫu chỉ in ở năm theo Thông tư 99', () => {
  assert.match(voucherHead('01-TT', 'TT99')!.join(' '), /Mẫu số 01-TT.*99\/2025\/TT-BTC/)
  assert.match(departmentLine('01-VT')!, /^Bộ phận: …/); assert.equal(departmentLine('01-TT'), undefined); assert.equal(departmentLine(null), undefined)
  assert.equal(voucherHead('01-TT', 'TT133'), null); assert.equal(voucherHead(null, 'TT99'), null)
})

test('01-VT, 02-VT: thực nhập, thực xuất; cột theo chứng từ để trống; thiếu giá thì không cộng, thiếu quyền thì không có cột giá', () => {
  const doc = { id: 'd', number: 'NK01', type: 'Receipt', status: 'Posted', postingDate: '2026-03-05', description: 'Mua gỗ', partnerId: 'p', warehouseId: 'w', toWarehouseId: null }
  const line = { lineNo: 1, itemId: 'i', quantity: '2.5', description: null, orderNumber: 'DM1', unitPrice: '100', value: '250' }
  const f = stockForm(doc, data({ stockLines: [line], debitAccounts: ['152'], creditAccounts: ['331'] }))
  assert.equal(f.no, '01-VT'); assert.equal(letters(f), 'A B C D 1 2 3 4'); assert.deepEqual(text(f.refs), ['Số: NK01', 'Nợ: 152', 'Có: 331'])
  assert.deepEqual(f.tables[0].rows, [['1', 'Gỗ keo', 'GO', 'tấn', null, '2.5', '100', '250']]); assert.equal(f.tables[0].totals![0][7], '250'); assert.ok(wide(f))
  assert.deepEqual(f.tables[0].columns.slice(4, 6).map(c => c.label), ['Theo chứng từ', 'Thực nhập']); assert.deepEqual(titles(f), ['Người lập phiếu', 'Người giao hàng', 'Thủ kho', 'Kế toán trưởng'])
  const out = stockForm({ ...doc, type: 'Issue' }, data({ stockLines: [{ ...line, unitPrice: null, value: null }] }), 'Đã ghi sổ')
  assert.equal(out.no, '02-VT'); assert.equal(out.tables[0].totals![0][7], null); assert.match(`${out.tables[0].totals![0][1]}`, /chưa tính giá/); assert.equal(titles(out).at(-1), 'Giám đốc')
  const hidden = stockForm({ ...doc, type: 'Issue' }, data({ stockLines: [{ ...line, unitPrice: null, value: null }], valuesHidden: true })); assert.equal(letters(hidden), 'A B C D 1 2'); assert.match(text(hidden.after).join(), /không có quyền xem/)
  assert.equal(stockForm({ ...doc, type: 'Transfer', toWarehouseId: 'w' }, data({ stockLines: [line] })).no, null)
})

test('03-TT, 04-TT: đề nghị và thanh toán tạm ứng, chi không hết hoặc chi quá nằm đúng dòng', () => {
  const a: AdvancePrint = { row: { number: 'TU01', employeeCode: 'NV1', employeeName: 'Nhân viên thử', purpose: 'Công tác', amount: '500', requestDate: '2026-03-01', dueDate: '2026-03-31', status: 'Settled', paymentVoucherNumber: 'PC9', settlementVoucherNumber: 'HU1', spentAmount: '420' },
    lines: [{ lineNo: 1, expenseAccountCode: '642', description: 'Vé xe', documentNo: 'HD5', documentDate: '2026-03-10', amount: '420' }] }
  const ask = advanceRequestForm(a, data()); assert.equal(ask.no, '03-TT'); assert.ok(text(ask.lines).includes('Đề nghị cho tạm ứng số tiền: 500 đồng')); assert.equal(ask.tables.length, 0)
  const pay = advanceSettleForm(a, data()), rows = pay.tables[0].rows
  assert.equal(pay.no, '04-TT'); assert.deepEqual(rows.map(r => r[1]), ['500', null, '500', '420', '420', '80', '80', null]); assert.match(`${rows[4][0]}`, /Vé xe, chứng từ số HD5 ngày 10\/03\/2026/)
  assert.deepEqual(advanceSettleForm({ ...a, row: { ...a.row, spentAmount: '650' } }, data()).tables[0].rows.slice(5).map(r => r[1]), ['-150', null, '150'])
})

test('08a-TT: số dư sổ quỹ trừ số kiểm kê; thừa, thiếu ghi đúng chỗ', () => {
  const c = { row: { number: 'KQ1', cashAccountCode: '1111', countDate: '2026-03-31', status: 'Confirmed', countedTotal: '900000', bookBalance: '1000000', difference: '-100000', note: null }, participants: 'A, B', lines: [{ denomination: '100000', quantity: 9, amount: '900000' }] }
  const f = cashCountForm(c, data()); assert.equal(f.no, '08a-TT'); assert.deepEqual(f.tables[0].rows.map(r => r[3]), ['1000000', '900000', '900000', '100000']); assert.ok(text(f.after).includes('+ Thiếu: 100.000 đồng'))
  const more = cashCountForm({ ...c, row: { ...c.row, bookBalance: '850000', difference: '50000' } }, data()); assert.equal(more.tables[0].rows.at(-1)![3], '-50000'); assert.ok(text(more.after).includes('Lý do: + Thừa: 50.000 đồng'))
  assert.equal(cashCountForm({ ...c, row: { ...c.row, bookBalance: null, difference: null } }, data()).tables[0].rows.at(-1)![3], null)
})

test('03-VT, 05-VT: kiểm nghiệm và kiểm kê kho; giá trị chưa biết để trống, không cộng thiếu', () => {
  const b = inspectionForm({ number: 'BB1', inspectionDate: '2026-03-05', inspector: 'Ban KN', conclusion: null, stockNumber: 'NK01', partnerName: 'NCC', lines: [{ stockLineNo: 1, itemCode: 'GO', itemName: 'Gỗ', unit: 'tấn', receivedQty: '10', acceptedQty: '9', rejectedQty: '1', note: null }] })
  assert.deepEqual(titles(b), ['Đại diện bộ phận có nhu cầu kiểm nghiệm', 'Đại diện bộ phận cung cấp dịch vụ kiểm nghiệm']); assert.equal(letters(b), 'A B C D E 1 2 3 F'); assert.deepEqual(b.tables[0].rows[0].slice(5, 8), ['10', '9', '1'])
  const row = { code: 'GO', name: 'Gỗ', unit: 'tấn', bookQty: '10', bookValue: '1000', actual: '10' }
  const f = stockCountForm({ warehouse: 'K1', date: '2026-03-31', rows: [row, { ...row, code: 'B', actual: '12' }, { ...row, code: 'C', actual: '7' }, { ...row, code: 'D', actual: null }] }, data())
  assert.equal(letters(f), 'A B C D 1 2 3 4 5 6 7 8 9 10 11 12'); assert.deepEqual(f.tables[0].columns[9].group, ['Chênh lệch', 'Thừa']); assert.ok(wide(f)); assert.equal(f.tables[0].totals![0][6], '4000')
  assert.deepEqual(f.tables[0].rows.map(r => [r[7], r[8], r[9], r[11]]), [['10', '1000', null, null], ['12', null, '2', null], ['7', null, null, '3'], [null, null, null, null]])
  assert.equal(stockCountForm({ warehouse: 'K1', date: '2026-03-31', rows: [row, { ...row, bookValue: null }] }, data()).tables[0].totals![0][6], null)
})

test('01-LĐTL: chỉ điền các cột tệp lương có, cộng ngang và cộng dọc khớp', () => {
  const l = { employeeId: 'e', employeeCode: 'NV1', employeeName: 'Nhân viên thử', gross: '100', socialInsurance: '8', healthInsurance: '1.5', unemploymentInsurance: '1', personalIncomeTax: '5', otherDeduction: '0', net: '84.5' }
  const p: PayrollPrint = { sheet: { sourceId: 'L03', sourceVersion: '1', periodFrom: '2026-03-01', periodTo: '2026-03-31', postingDate: '2026-03-31', voucherNumber: 'PKT1', voucherStatus: 'Posted' }, lines: [l, { ...l, employeeId: 'f', employeeCode: 'NV2' }] }
  const f = payrollForm(p, data()); assert.equal(letters(f), 'A B 1 2 3 4 5 6 7 8 9 10 11 12 13 14a 14b 14c 15 16 17 C'); assert.ok(wide(f)); assert.equal(f.date, 'Tháng 03/2026')
  assert.deepEqual(f.tables[0].rows[0].slice(12, 21), ['100', null, '8', '1.5', '1', null, '5', '15.5', '84.5']); assert.deepEqual(f.tables[0].totals![0].slice(12, 21), ['200', null, '16', '3', '2', '0', '10', '31', '169'])
  assert.equal(excelForm(f, 'TT99').info.department, departmentLine('01-LĐTL'))
  assert.ok(f.tables[0].rows[0].slice(2, 12).every(v => v === null)); assert.ok(wide(payrollForm({ ...p, lines: [] }, data())) || p.lines.length)
})

test('01-TSCĐ, 05-TSCĐ: tài sản không thấy là chênh lệch âm; giao nhận lấy nguyên giá trên thẻ, phụ tùng ở bảng thứ hai', () => {
  const line = { code: 'TS1', name: 'Máy', bookDepartment: 'Xưởng 1', result: 'Found' as const, actualDepartment: 'Xưởng 2', note: null, netBookValue: '60', originalCost: '100' }
  const f = assetCountForm({ number: 'KK1', countDate: '2026-12-31', note: null, status: 'Completed', lines: [line, { ...line, code: 'TS2', result: 'Missing', actualDepartment: null }] }, data())
  assert.equal(letters(f), 'A B C D E 1 2 3 4 5 6 7 8 9 F'); assert.ok(wide(f)); assert.equal(f.tables[0].rows[0][14], 'Đang ở Xưởng 2'); assert.deepEqual(f.tables[0].rows[1].slice(8), [null, null, null, '-1', '-100', '-60', 'Không thấy'])
  assert.deepEqual(f.tables[0].totals![0].slice(5, 14), ['x', '200', '120', 'x', '100', '60', 'x', '-100', '-60'])
  const profile = { specs: 'MX5', origin: 'Đức', madeYear: 2024, capacity: null, handoverNo: 'BB7', handoverDate: null, suspendedOn: null, suspendReason: null, accessories: [{ name: 'Mô tơ', unit: 'cái', quantity: '2', value: null }] }
  const h = handoverForm({ start: '2026-02-01', giver: null, receiver: 'Xưởng 1', note: null, originalCost: '100', card: { code: 'TS1', name: 'Máy', inServiceDate: '2026-01-15', department: null, profile, costs: [], wear: [], disposalNumber: null, disposalDate: null, disposalReason: null } }, data())
  assert.equal(h.no, '01-TSCĐ'); assert.ok(wide(h)); assert.deepEqual(h.tables[0].rows[0].slice(1, 6), ['Máy, MX5', 'TS1', 'Đức', '2024', '2026']); assert.equal(h.tables[0].rows[0][11], '100'); assert.equal(h.tables[1].rows[0][1], 'Mô tơ')
})

test('Excel của phiếu không có bảng: mỗi mục một dòng, số tiền ở cột số; ký hiệu theo chế độ của năm', () => {
  const x = excelForm(voucherForm(voucher({}), data({ money: inward })), 'TT99')
  assert.equal(x.sheet, '01-TT'); assert.deepEqual(x.rows[3], ['Số tiền', '980 đồng', '980']); assert.match(x.info.subtitle, /Số: PT01.*Nợ: 1111/); assert.ok(x.info.form && x.info.tail.length === 4)
  const y = excelForm(voucherForm(voucher({ voucherType: 'GJ' }), data()), 'TT133'); assert.equal(y.info.form, undefined); assert.equal(y.rows.length, 3); assert.equal(y.info.totals!.length, 1)
})
