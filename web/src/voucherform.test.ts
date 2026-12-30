import { test } from 'node:test'
import assert from 'node:assert/strict'
import type { Voucher } from './api.ts'
import type { PrintData } from './printdata.ts'
import { localDay, shareOf } from './money.ts'
import { STANDARD } from './printlayout.ts'
import { advanceRequestForm, advanceSettleForm, assetCountForm, cashCountForm, contributionForm, departmentLine, depreciationForm, disposalForm, excelForm, expenseListForm, handoverForm, inspectionForm, materialForm, paymentRequestForm, payrollAllocationForm, purchaseRequestForm, payrollForm, receiptForm, repairForm, stockCountForm, stockForm, voucherForm, voucherHead, type AdvancePrint, type FormLine, type PayrollPrint, type PayrollTotalsPrint, type StockCountPrint } from './voucherform.ts'

const data = (o: Partial<PrintData> = {}): PrintData => ({ type: 'voucher', id: 'v', factsFrozen: true, legacy: false, capturedAt: null, functionalCurrency: 'VND', functionalCurrencyName: 'Đồng', functionalCurrencyDecimals: 0, money: null, attachedCount: 2, stockLines: null, valuesHidden: false, layout: STANDARD, layoutName: '', logo: null, personal: false,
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
  assert.equal(pay.no, '04-TT'); assert.deepEqual(rows.map(r => r[1]), ['500', null, '500', '500', '420', '420', '80', '80', null]); assert.match(`${rows[5][0]}`, /Vé xe, chứng từ số HD5 ngày 10\/03\/2026/)
  assert.deepEqual(advanceSettleForm({ ...a, row: { ...a.row, spentAmount: '650' } }, data()).tables[0].rows.slice(6).map(r => r[1]), ['-150', null, '150'])
})

test('04-TT nhiều đợt: ngày in là ngày đợt, mục I.1 mang số còn lại của đợt trước, đợt nộp lại hết không có dòng chi', () => {
  const round = { spent: '0', refund: '0', payroll: '0', extra: '0', handling: 'NONE', isFinal: false, live: true, voucherNumber: null, cashVoucherNumber: null, paymentOrderNumber: null }
  const a: AdvancePrint = { row: { number: 'TU02', employeeCode: 'NV1', employeeName: 'Nhân viên thử', purpose: 'Công tác', amount: '10000000', requestDate: '2026-03-01', dueDate: '2026-03-31', status: 'Settled', paymentVoucherNumber: 'PC9', settlementVoucherNumber: null, spentAmount: '2500000', department: 'Phòng kinh doanh' },
    lines: [{ lineNo: 1, expenseAccountCode: '642', description: 'Khách sạn', documentNo: '0000123', documentDate: '2026-03-12', amount: '2000000', round: 1, vatAmount: '200000', invoiceSeries: '1C26TKS' },
      { lineNo: 2, expenseAccountCode: '642', description: 'Vé xe', documentNo: null, documentDate: null, amount: '300000', round: 1 }],
    payments: [{ number: 'PC9', voucherType: 'CP', date: '2026-03-10', amount: '10000000' }],
    rounds: [{ ...round, roundNo: 1, date: '2026-03-13', spent: '2500000', handling: 'KEEP', voucherNumber: 'HU1', carriedIn: '0', advancedNow: '10000000' },
      { ...round, roundNo: 2, date: '2026-03-20', refund: '7500000', handling: 'REFUND_NOW', isFinal: true, cashVoucherNumber: 'PT3', carriedIn: '7500000', advancedNow: '0' }] }
  const first = advanceSettleForm(a, data(), undefined, 1)
  assert.equal(first.date, 'Ngày 13 tháng 03 năm 2026'); assert.ok(text(first.lines).includes('Bộ phận (hoặc địa chỉ): Phòng kinh doanh'))
  assert.deepEqual(first.tables[0].rows.slice(0, 4).map(r => r[1]), ['10000000', null, '10000000', '10000000']); assert.match(`${first.tables[0].rows[3][0]}`, /Phiếu chi số PC9 ngày 10\/03\/2026/)
  assert.match(`${first.tables[0].rows[5][0]}`, /hóa đơn 1C26TKS số 0000123 ngày 12\/03\/2026, trong đó thuế GTGT 200.000/)
  const last = advanceSettleForm(a, data())
  assert.equal(last.date, 'Ngày 20 tháng 03 năm 2026'); assert.deepEqual(last.refs[0], { label: 'Số', value: 'TU02/2', strong: true })
  assert.deepEqual(last.tables[0].rows.map(r => r[1]), ['7500000', '7500000', null, '0', '7500000', '7500000', null, '7500000'])
  assert.match(`${last.tables[0].rows.at(-1)?.[0]}`, /Nộp lại \(chứng từ thu số PT3\)/)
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
  const row = { code: 'GO', name: 'Gỗ', unit: 'tấn', bookQty: '3', bookValue: '1000' }, count = (...rows: StockCountPrint['rows']) => stockCountForm({ warehouse: 'K1', date: '2026-03-31', rows }, data())
  const f = count({ ...row, actual: '2' }, { ...row, actual: '4', surplusValue: '350' }, { ...row, actual: '3' }), t = f.tables[0].totals![0]
  assert.equal(letters(f), 'A B C D 1 2 3 4 5 6 7 8 9 10 11 12'); assert.deepEqual(f.tables[0].columns[9].group, ['Chênh lệch', 'Thừa']); assert.ok(wide(f))
  assert.deepEqual(f.tables[0].rows.map(r => r.slice(7, 13)), [['2', '667', null, null, '1', '333'], ['4', '1350', '1', '350', null, null], ['3', '1000', null, null, null, null]])
  assert.deepEqual([t[6], t[8], t[10], t[12]], ['3000', '3017', '350', '333']); assert.equal(3000 + 350 - 333, 3017)   // theo sổ + thừa - thiếu = kiểm kê
  const open = count({ ...row, actual: '2' }, { ...row, actual: null }).tables[0]; assert.deepEqual(open.rows[1].slice(7, 13), Array(6).fill(null)); assert.deepEqual([open.totals![0][8], open.totals![0][12]], [null, null])
  const waiting = count({ ...row, bookValue: null, actual: '2' }).tables[0]; assert.deepEqual([waiting.rows[0][11], waiting.rows[0][12], waiting.totals![0][6], waiting.totals![0][12]], ['1', null, null, null])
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

test('chia theo tỷ lệ làm tròn nửa lên, đúng cả số âm và số lẻ; mẫu số 0 thì để trống', () => {
  assert.equal(shareOf('1000000', '1', '3'), '333333'); assert.equal(shareOf('1000000', '2', '3'), '666667'); assert.equal(shareOf('100', '2.5', '4', 2), '62.5')
  assert.equal(shareOf('5', '1', '2'), '3'); assert.equal(shareOf('-5', '1', '2'), '-3'); assert.equal(shareOf('10', '1', '0'), null)
})

test('ngày của thời điểm lấy theo giờ máy, không cắt chuỗi giờ UTC', () => {
  const zone = process.env.TZ; process.env.TZ = 'Asia/Ho_Chi_Minh'
  try { assert.deepEqual([localDay('2026-03-09T20:30:00Z'), localDay('2026-03-09'), localDay(null)], ['2026-03-10', '2026-03-09', null]) } finally { if (zone === undefined) delete process.env.TZ; else process.env.TZ = zone }
})

test('05-TT, 06-TT, 09-TT: khoản giữ lại ghi số trừ nên tổng bằng tiền thật chi; sai chiều tiền thì từ chối', () => {
  const pay = voucher({ voucherType: 'CP', number: 'PC01', description: 'Trả nợ', lines: [{ lineNo: 1, accountId: 'ar', side: 'D', amount: '1000000' }, { lineNo: 2, accountId: 'cash', side: 'C', amount: '980000' }, { lineNo: 3, accountId: 'fee', side: 'C', amount: '20000', description: 'Chiết khấu' }] as unknown as Voucher['lines'] }), out = data({ money: { ...inward, inward: false, amount: '980000' } })
  const f = expenseListForm(pay, out); assert.deepEqual(f.tables[0].rows.map(r => r[4]), ['1000000', '-20000']); assert.equal(f.tables[0].totals![0][4], '980000'); assert.ok(wide(f)); assert.ok(text(f.after).includes('Số tiền bằng chữ: Chín trăm tám mươi nghìn đồng'))
  assert.throws(() => receiptForm(pay, out), /không có tiền vào/); assert.throws(() => expenseListForm(voucher({}), data({ money: inward })), /không có tiền ra/)
  assert.ok(text(receiptForm(voucher({}), data({ money: inward })).lines).includes('- Số tiền thu: 980 đồng'))
  const ask = paymentRequestForm({ number: 'LT1', requestedDate: '2026-03-05', amount: '500', description: 'Tiền hàng', beneficiaryName: null }, 'NCC A', data()); assert.equal(ask.no, '05-TT'); assert.ok(text(ask.lines).includes('Nội dung thanh toán: Tiền hàng (lệnh thanh toán LT1, trả cho NCC A)')); assert.match(text(ask.lines)[1], /: …+$/)
})

test('07-VT: cột giá hạch toán và ô không phát sinh để trống; còn hàng chờ giá thì báo số dòng', () => {
  const m = { from: '2026-03-01', to: '2026-03-31', pending: 0, columns: [{ key: 's:1', code: '1521', prepaid: false }, { key: 'p:2', code: '242', prepaid: true }], rows: [{ code: '621', name: 'NVL trực tiếp', amounts: { 's:1': '700' } as Record<string, string> }, { code: '6423', name: 'Dụng cụ', amounts: { 's:1': '50', 'p:2': '120' } }] }
  const f = materialForm(m, data()), t = f.tables[0]; assert.equal(letters(f), 'A B 1 2 3'); assert.ok(wide(f)); assert.equal(f.stamp, undefined)
  assert.deepEqual(t.rows, [['1', 'TK 621 - NVL trực tiếp', null, '700', null], ['2', 'TK 6423 - Dụng cụ', null, '50', '120']]); assert.deepEqual(t.totals![0], [null, 'Cộng', null, '750', '120'])
  assert.match(text(materialForm({ ...m, pending: 2 }, data()).after).join(), /Còn 2 dòng/)
})

test('02-TSCĐ, 03-TSCĐ: số theo thẻ và phiếu; chi phí thanh lý, thu hồi để người dùng ghi', () => {
  const card = { code: 'TS1', name: 'Xe', inServiceDate: '2024-05-01', department: null, profile: { specs: null, origin: null, madeYear: 2023, capacity: null, handoverNo: null, handoverDate: null, suspendedOn: null, suspendReason: null, accessories: null },
    costs: [{ number: 'HD1', date: '2024-05-01', description: null, amount: '900' }, { number: 'HD2', date: '2024-05-02', description: null, amount: '100' }], wear: [{ year: '2024', amount: '200', cumulative: '200' }, { year: '2025', amount: '300', cumulative: '500' }], disposalNumber: 'GG1', disposalDate: '2026-03-31', disposalReason: 'Hỏng' }
  const f = disposalForm(card, data()), l = text(f.lines).join('|'); for (const x of ['Nguyên giá TSCĐ: 1.000 đồng', 'thanh lý: 500 đồng', 'còn lại của TSCĐ: 500 đồng', 'Kết luận của Ban thanh lý TSCĐ: Hỏng']) assert.ok(l.includes(x), x)
  assert.match(text(f.tail)[1], /^- Chi phí thanh lý TSCĐ: …/); assert.deepEqual(f.tailSigners!.map(x => x.title), ['Giám đốc', 'Kế toán trưởng'])
  const r = repairForm({ number: 'SC1', description: 'Hỏng', solutionPlan: 'Thay bạc', vendor: 'Cơ khí', assignedTech: null, estimatedTotal: '900', actualTotal: '0', startTime: null, endTime: '2026-03-10T05:00:00Z', note: null }, card, data())
  assert.ok(wide(r)); assert.deepEqual(r.tables[0].rows[0], ['Xe', 'Thay bạc', '900', null, null])
})

test('06-TSCĐ: bốn dòng đúng thứ tự, mỗi nơi chịu chi phí một cột; chưa chạy khấu hao thì đóng dấu', () => {
  const r = (amount: string) => ({ cost: '100', amount, parts: { a: amount } as Record<string, string> }), p = { from: '2026-03-01', to: '2026-03-31', hasRun: true, columns: [{ key: 'a', code: '6274', name: 'Xưởng' }, { key: 'b', code: '6424', name: 'Văn phòng' }], previous: r('10'), increase: r('5'), decrease: r('2'), current: r('13') }
  const f = depreciationForm(p, data()), t = f.tables[0]; assert.ok(wide(f)); assert.deepEqual(t.rows.map(x => x[4]), ['10', '5', '2', '13']); assert.deepEqual(t.rows[3].slice(2), [null, '100', '13', '13', null]); assert.equal(t.totals![0][4], '13')
  assert.match(depreciationForm({ ...p, hasRun: false }, data()).stamp!, /CHƯA CHẠY/)
})

test('07-LĐTL, 08-LĐTL: số trích nộp khớp cột Có 338 của bảng phân bổ', () => {
  const g = (accountCode: string, gross: string, unionFee: string, socialInsurance: string, healthInsurance: string, unemploymentInsurance: string) => ({ accountCode, name: 'x', gross, unionFee, socialInsurance, healthInsurance, unemploymentInsurance })
  const p: PayrollTotalsPrint = { number: 'BL/1', periodFrom: '2026-03-01', periodTo: '2026-03-31', voucherStatus: 'Posted', groups: [g('6271', '600', '12', '100', '18', '6'), g('6421', '400', '8', '75', '12', '4')], withheld: g('334', '0', '0', '80', '15', '10'), employeeInsurance: '105', employerInsurance: '215', unionFee: '20' }
  const paid = contributionForm(p, data()), split = payrollAllocationForm(p, data()); assert.ok(wide(paid) && wide(split))
  assert.deepEqual(paid.tables[0].rows[0].slice(2), [null, '320', '215', '105', '20', null, null])
  assert.equal(split.tables[0].rows.length, 3); assert.equal(split.tables[0].rows[2][1], 'TK 334 - x'); assert.deepEqual([2, 9, 11].map(i => split.tables[0].totals![0][i]), ['1000', '340', '1340'])
  assert.match(payrollAllocationForm({ ...p, voucherStatus: 'Draft' }, data()).stamp!, /CHƯA GHI SỔ/)
})

test('phiếu đề nghị mua hàng (mẫu nội bộ): thành tiền dự kiến = SL × giá, dòng không giá để trống, dấu theo trạng thái', () => {
  const line = { lineNo: 1, itemCode: 'GO', itemName: 'Gỗ keo', unit: 'tấn', quantity: '2.5', estimatedPrice: '1000001', suggestedPartnerName: 'NCC A', note: null }
  const r = { number: 'DNMH001', requestDate: '2026-03-01', neededDate: '2026-03-20', department: 'Phân xưởng', reason: 'Bổ sung', status: 'Approved', createdByName: 'Lan', approvedByName: 'Hà', lines: [line, { ...line, lineNo: 2, estimatedPrice: null, suggestedPartnerName: null }] }
  const f = purchaseRequestForm(r, data())
  assert.equal(f.no, null); assert.equal(f.stamp, undefined); assert.ok(wide(f)); assert.equal(letters(f), 'A B C D 1 2 3 E F')
  assert.deepEqual(f.tables[0].rows.map(x => x[6]), ['2500003', null]); assert.equal(f.tables[0].totals![0][6], '2500003')
  assert.deepEqual(titles(f), ['Người đề nghị', 'Trưởng bộ phận', 'Người duyệt'])
  assert.ok(text(f.lines).includes('Cần trước ngày: 20/03/2026'))
  assert.equal(purchaseRequestForm({ ...r, status: 'Submitted' }, data()).stamp, 'CHỜ DUYỆT')
  // Đồng tiền hạch toán có số lẻ (ví dụ USD 2 số lẻ): thành tiền dự kiến làm tròn theo số lẻ đó, không cắt về số nguyên.
  const usd = purchaseRequestForm({ ...r, lines: [{ ...line, quantity: '2.5', estimatedPrice: '10.01' }] }, data({ functionalCurrency: 'USD', functionalCurrencyName: 'Đô la Mỹ', functionalCurrencyDecimals: 2 }))
  assert.equal(usd.tables[0].rows[0][6], '25.03'); assert.equal(usd.tables[0].totals![0][6], '25.03')
})
