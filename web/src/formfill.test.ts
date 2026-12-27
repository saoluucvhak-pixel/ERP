import test from 'node:test'
import assert from 'node:assert/strict'
import { advanceSettleFill, assetCountFill, cashCountFill, cashFill, contributionFill, depreciationFill, disposalFill, expenseFill, localDay, materialFill, payrollAllocationFill, payrollFill, shareOf, stockCountFill, stockFill, type PayrollForm, type StockFacts } from './formfill.ts'
import { voucherForm, type FormTable } from './voucherforms.ts'

const v = { number: 'PC01', voucherDate: '2026-03-10', postingDate: '2026-03-10', description: 'Mua văn phòng phẩm' }
const slip = { amount: '980000', unit: 'đồng', foreign: null, mainCodes: ['1111'], otherCodes: ['331', '6428'], who: 'Nguyễn A', address: 'Đà Nẵng', attached: 2 }

test('chia theo tỷ lệ làm tròn nửa lên, đúng cả số âm và số lẻ; mẫu số 0 thì để trống', () => {
  assert.equal(shareOf('1000000', '1', '3'), '333333'); assert.equal(shareOf('1000000', '2', '3'), '666667'); assert.equal(shareOf('100', '2.5', '4', 2), '62.5')
  assert.equal(shareOf('5', '1', '2'), '3'); assert.equal(shareOf('-5', '1', '2'), '-3'); assert.equal(shareOf('10', '1', '-4', 1), '-2.5'); assert.equal(shareOf('10', '1', '0'), null)
})

test('phiếu thu, chi: Nợ, Có theo chiều tiền; ngoại tệ ghi nguyên tệ, tỷ giá, số quy đổi', () => {
  const pay = cashFill(v, slip, false), get = cashFill(v, slip, true)
  assert.deepEqual([pay.head!.no, pay.head!.co, get.head!.no, get.head!.co], ['331, 6428', '1111', '1111', '331, 6428'])
  assert.equal(pay.values!.sotien, '980.000 đồng'); assert.equal(pay.values!.bangchu, 'Chín trăm tám mươi nghìn đồng'); assert.equal(pay.values!.tygia, null)
  const usd = cashFill(v, { ...slip, amount: '1008000', foreign: { amount: '40', unit: 'đô la Mỹ', currency: 'USD', rate: '25200' } }, true).values!
  assert.deepEqual([usd.sotien, usd.tygia, usd.quydoi], ['40 USD', '25.200', '1.008.000 đồng'])
  assert.match(cashFill({ ...v, postingDate: '2026-03-12' }, slip, true).warn!, /12\/03\/2026/)
})

test('bảng kê chi tiền: khoản giữ lại ghi số trừ nên tổng bằng tiền thật chi', () => {
  const f = expenseFill(v, [{ side: 'D', amount: '1000000', cash: false, description: 'Trả nợ' }, { side: 'C', amount: '980000', cash: true, description: null }, { side: 'C', amount: '20000', cash: false, description: 'Chiết khấu' }], null, 'đồng', null)
  assert.deepEqual(f.tables!.chi.rows.map(r => r[4]), ['1000000', '-20000']); assert.equal(f.tables!.chi.total![4], '980000'); assert.equal(f.values!.bangchu, 'Chín trăm tám mươi nghìn đồng')
})

test('thanh toán tạm ứng: chi không hết và chi quá nằm đúng dòng', () => {
  const r = { number: 'TU1', employeeName: 'A', employeeCode: 'NV1', purpose: 'Công tác', amount: '5000000', requestDate: '2026-03-01', dueDate: '2026-03-31', spentAmount: '4200000', paymentVoucherNumber: 'PC9', settlementVoucherNumber: 'PK3' }
  const lines = [{ amount: '4200000', description: 'Vé xe', documentNo: 'HD7', documentDate: '2026-03-05' }], rows = (s: string) => advanceSettleFill({ ...r, spentAmount: s }, lines).tables!.tamung.rows
  assert.deepEqual(rows('4200000').slice(-3).map(x => x[1]), ['800000', '800000', null]); assert.deepEqual(rows('5300000').slice(-3).map(x => x[1]), ['300000', null, '300000'])
  assert.equal(rows('4200000')[5][0], '1. Chứng từ số HD7 ngày 05/03/2026: Vé xe')
})

test('kiểm kê quỹ: chênh lệch là sổ trừ kiểm kê, lý do ghi đúng thừa hay thiếu', () => {
  const r = { number: 'KK1', countDate: '2026-03-31', cashAccountCode: '1111', countedTotal: '900000', bookBalance: '1000000', difference: '-100000', note: 'Chờ xử lý' }, lines = [{ denomination: '500000', quantity: 1, amount: '500000' }, { denomination: '100000', quantity: 4, amount: '400000' }]
  const short = cashCountFill(r, null, lines); assert.equal(short.tables!.quy.rows.at(-1)![3], '100000'); assert.match(short.values!.thieu!, /^100\.000 đồng/); assert.equal(short.values!.thua, null)
  const over = cashCountFill({ ...r, countedTotal: '1200000' }, null, lines); assert.equal(over.tables!.quy.rows.at(-1)![3], '-200000'); assert.match(over.values!.thua!, /^200\.000 đồng/)
  assert.equal(cashCountFill({ ...r, countedTotal: '1000000', note: null }, null, lines).values!.ketluan, 'Khớp với sổ quỹ.')
})

const stock: StockFacts = { number: 'NK1', date: '2026-03-10', postingDate: '2026-03-10', receipt: true, warehouse: 'K1 – Kho chính', partner: 'NCC', address: null, reason: 'Mua', orders: '', hidden: false, unit: 'đồng', debit: ['1521'], credit: ['331'],
  lines: [{ lineNo: 1, name: 'Gỗ', code: 'GO', unit: 'tấn', quantity: '2', unitPrice: '500', value: '1000', description: null }, { lineNo: 2, name: 'Dầu', code: 'DAU', unit: 'lít', quantity: '3', unitPrice: '100', value: '300', description: null }] }
test('phiếu kho: có tổng khi đủ giá; còn dòng chưa có giá hoặc thiếu quyền thì không in tổng', () => {
  const full = stockFill(stock); assert.equal(full.tables!.hang.total![7], '1300'); assert.equal(full.values!.bangchu, 'Một nghìn ba trăm đồng'); assert.deepEqual([full.head!.no, full.head!.co], ['1521', '331'])
  const waiting = stockFill({ ...stock, lines: [stock.lines[0], { ...stock.lines[1], unitPrice: null, value: null }] }); assert.equal(waiting.tables!.hang.total![7], null); assert.equal(waiting.values!.bangchu, null); assert.match(waiting.warn!, /chưa tính giá/)
  const hidden = stockFill({ ...stock, hidden: true }); assert.ok(hidden.tables!.hang.rows.every(r => r[6] == null && r[7] == null)); assert.match(hidden.warn!, /không có quyền xem/)
})

test('kiểm kê kho: thừa, thiếu theo giá sổ; chưa kiểm thì để trống và không cộng', () => {
  const item = { name: 'Gỗ', code: 'GO', unit: 'tấn', bookQty: '3', bookValue: '1000' }
  const f = stockCountFill('2026-03-31', 'K1', [{ ...item, actualQty: '2' }, { ...item, actualQty: '4', surplusValue: '350' }, { ...item, actualQty: '3' }]), t = f.tables!.hang.total!
  assert.deepEqual(f.tables!.hang.rows.map(r => r.slice(7, 13)), [['2', '667', null, null, '1', '333'], ['4', '1350', '1', '350', null, null], ['3', '1000', null, null, null, null]])
  assert.deepEqual([t[6], t[8], t[10], t[12]], ['3000', '3017', '350', '333'])
  // Tổng theo kiểm kê = theo sổ + thừa - thiếu.
  assert.equal(3000 + 350 - 333, 3017)
  const open = stockCountFill('2026-03-31', 'K1', [{ ...item, actualQty: '2' }, { ...item, actualQty: null }]); assert.equal(open.tables!.hang.total![8], null); assert.deepEqual(open.tables!.hang.rows[1].slice(7, 13), [null, null, null, null, null, null])
  const secret = stockCountFill('2026-03-31', 'K1', [{ ...item, bookValue: null, actualQty: '2' }]); assert.equal(secret.tables!.hang.total![6], null); assert.equal(secret.tables!.hang.rows[0][11], '1'); assert.equal(secret.tables!.hang.total![12], null)
})

test('bảng phân bổ vật liệu: cột giá hạch toán để trống, ô không phát sinh để trống, còn hàng chờ giá thì báo', () => {
  const m = { from: '2026-03-01', to: '2026-03-31', pending: 0, columns: [{ key: 's:1', code: '1521', name: 'NVL', prepaid: false }, { key: 'p:2', code: '242', name: 'Trả trước', prepaid: true }], rows: [{ code: '621', name: 'NVL trực tiếp', amounts: { 's:1': '700' } }, { code: '6423', name: 'Dụng cụ', amounts: { 's:1': '50', 'p:2': '120' } }] }
  const t = materialFill(m).tables!.phanbo
  assert.deepEqual(t.rows, [['1', 'TK 621 - NVL trực tiếp', null, '700', undefined], ['2', 'TK 6423 - Dụng cụ', null, '50', '120']]); assert.deepEqual(t.total, [null, 'Cộng', null, '750', '120']); assert.equal(t.columns!.length, 5)
  assert.match(materialFill({ ...m, pending: 2 }).warn!, /Còn 2 dòng/)
})

test('kiểm kê tài sản: không thấy ra số âm, chưa kiểm thì chưa có tổng chênh lệch', () => {
  const a = { code: 'TS1', name: 'Máy', department: 'Xưởng', result: 'Found' as const, actualDepartment: 'Kho', note: null, cost: '1000', netBookValue: '400' }, lost = { ...a, code: 'TS2', result: 'Missing' as const, actualDepartment: null }
  const t = assetCountFill('KK', '2026-12-31', [a, lost], null).tables!.taisan
  assert.deepEqual(t.rows[1].slice(8, 14), ['0', '0', '0', '-1', '-1000', '-400']); assert.match(t.rows[0][14]!, /thực tế ở Kho/); assert.deepEqual([t.total![6], t.total![9], t.total![12], t.total![13]], ['2000', '1000', '-1000', '-400'])
  const open = assetCountFill('KK', '2026-12-31', [lost, { ...a, result: 'NotCounted' }], null).tables!.taisan.total!; assert.deepEqual([open[9], open[12], open[13]], [null, null, null])
})

test('thanh lý: hao mòn, giá trị còn lại theo thẻ; chi phí và thu hồi để trống cho người dùng ghi', () => {
  const f = disposalFill({ code: 'TS1', name: 'Xe', inServiceDate: '2024-05-01', department: null, profile: { specs: null, origin: null, madeYear: 2023, capacity: null, handoverNo: null, handoverDate: null, suspendedOn: null, suspendReason: null, accessories: null },
    costs: [{ number: 'HD1', date: '2024-05-01', description: null, amount: '900' }, { number: 'HD2', date: '2024-05-02', description: null, amount: '100' }], wear: [{ year: '2024', amount: '200', cumulative: '200' }, { year: '2025', amount: '300', cumulative: '500' }], disposalNumber: 'GG1', disposalDate: '2026-03-31', disposalReason: 'Hỏng' }).values!
  assert.deepEqual([f.nguyengia, f.haomon, f.conlai, f.namsd, f.chiphi], ['1.000 đồng', '500 đồng', '500 đồng', '2024', undefined])
})

test('khấu hao: bốn dòng đúng thứ tự, đủ cột theo nơi chịu chi phí; chưa chạy thì đóng dấu', () => {
  const r = (amount: string) => ({ cost: '100', amount, parts: { a: amount } }), d = { from: '2026-03-01', to: '2026-03-31', hasRun: true, columns: [{ key: 'a', code: '6274', name: 'Xưởng' }, { key: 'b', code: '6424', name: 'Văn phòng' }], previous: r('10'), increase: r('5'), decrease: r('2'), current: r('13') }
  const t = depreciationFill(d).tables!.khauhao; assert.deepEqual(t.rows.map(x => x[4]), ['10', '5', '2', '13']); assert.deepEqual(t.rows[3].slice(2), [null, '100', '13', '13', undefined]); assert.equal(t.columns!.length, 7); assert.deepEqual(t.total!.slice(0, 6), [null, 'Cộng', 'x', '100', '13', '13'])
  assert.match(depreciationFill({ ...d, hasRun: false }).stamp!, /CHƯA CHẠY/)
})

const g = (accountCode: string, gross: string, unionFee: string, si: string, hi: string, ui: string) => ({ accountCode, name: 'x', gross, unionFee, socialInsurance: si, healthInsurance: hi, unemploymentInsurance: ui })
const pay: PayrollForm = { number: 'BL/1', periodFrom: '2026-03-01', periodTo: '2026-03-31', postingDate: '2026-03-31', voucherStatus: 'Posted', employees: [{ code: 'NV1', name: 'A', gross: '1000', insurance: '105', personalIncomeTax: '20', otherDeduction: '5', deductions: '130', net: '870' }],
  groups: [g('6271', '600', '12', '100', '18', '6'), g('6421', '400', '8', '75', '12', '4')], withheld: g('334', '0', '0', '80', '15', '10'), employeeInsurance: '105', employerInsurance: '215', unionFee: '20' }
test('lương: cột không có số liệu để trống, phân bổ cân với bảng kê trích nộp', () => {
  const t = payrollFill(pay).tables!.luong; assert.deepEqual(t.rows[0].slice(12, 19), ['1000', null, '105', '5', '20', '130', '870']); assert.deepEqual([t.total![12], t.total![13], t.total![18]], ['1000', null, '870'])
  assert.equal(t.columns!.length, (voucherForm('01-LĐTL').parts[0] as FormTable).columns.length)
  assert.throws(() => payrollFill({ ...pay, employees: null }), /quyền xem dữ liệu nhạy cảm/)
  const split = payrollAllocationFill(pay).tables!.phanbo; assert.equal(split.rows.length, 3)
  // 338: phần doanh nghiệp 215 + kinh phí công đoàn 20 + phần trừ lương 105.
  assert.deepEqual([split.total![2], split.total![9], split.total![11]], ['1000', '340', '1340']); assert.equal(split.rows[2][1], 'TK 334 - x')
  const paid = contributionFill(pay).tables!.trich.rows[0]; assert.deepEqual(paid.slice(2), [null, '320', '215', '105', '20', null, null])
  assert.equal(payrollFill(pay).stamp, undefined); assert.match(payrollFill({ ...pay, voucherStatus: 'Draft' }).stamp!, /CHƯA GHI SỔ/)
})

test('ngày của thời điểm lấy theo giờ máy, không cắt chuỗi giờ UTC', () => {
  const zone = process.env.TZ; process.env.TZ = 'Asia/Ho_Chi_Minh'
  try { assert.deepEqual([localDay('2026-03-09T20:30:00Z'), localDay('2026-03-09'), localDay(null)], ['2026-03-10', '2026-03-09', undefined]) } finally { if (zone === undefined) delete process.env.TZ; else process.env.TZ = zone }
})
