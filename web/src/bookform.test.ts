import { test } from 'node:test'
import assert from 'node:assert/strict'
import { formLines, formParts, itemTotalsBook, ledgerBook, ledgerForms, partnerBook, stockBook, suggestForm, trialBalanceColumns, type Ledger, type StockBook } from './bookform.ts'
import { headRows } from './tablehead.ts'

const row = (o: Partial<Ledger['rows'][number]>) => ({ postingDate: '2026-03-08', documentDate: '2026-03-05', discountUntil: null, voucherType: 'CR', voucherNumber: 'PT01', description: 'Thu', counterAccounts: '131', debit: '0', credit: '0', runningBalance: '0', ...o })
const cash: Ledger = { accountCode: '1111', accountName: 'Tiền Việt Nam', openingBalance: '100', totalDebit: '50', totalCredit: '30', closingBalance: '120',
  rows: [row({ debit: '50', runningBalance: '150' }), row({ voucherNumber: 'PC01', credit: '10', runningBalance: '140' }), row({ postingDate: '2026-03-09', voucherNumber: 'PC02', credit: '20', runningBalance: '120' })] }
const at = { partner: '', bankPlace: null, bankAccountNo: null, period: 'Từ ngày 01/03/2026 đến ngày 31/03/2026' }
const heads = (b: { columns: { letter?: string }[] }) => b.columns.map(c => c.letter).join('')

test('mẫu gợi ý theo loại tài khoản: quỹ, tiền gửi, người mua người bán, còn lại', () => {
  assert.equal(suggestForm({ code: '1111', cashKind: 'Cash' }), 'S07a-DN')
  assert.equal(suggestForm({ code: '1121', cashKind: 'Bank' }), 'S08-DN')
  assert.equal(suggestForm({ code: '3311', cashKind: 'None' }), 'S31-DN')
  assert.equal(suggestForm({ code: '3388', cashKind: 'None' }), 'S38-DN')
  assert.equal(suggestForm(undefined), 'S38-DN')
  assert.ok(Object.keys(ledgerForms).length === 5)
})

test('S07a: số phiếu thu, phiếu chi ở hai cột, có tài khoản đối ứng và số tồn sau từng phiếu', () => {
  const b = ledgerBook('S07a-DN', cash, at)
  assert.equal(heads(b), 'ABCDEF123G')
  assert.deepEqual(b.rows[0], [null, null, null, null, 'Số tồn đầu kỳ', null, null, null, '100', null])
  assert.deepEqual(b.rows[1], ['2026-03-08', '2026-03-05', 'PT01', null, 'Thu', '131', '50', null, '150', null])
  assert.deepEqual(b.rows[2], ['2026-03-08', '2026-03-05', null, 'PC01', 'Thu', '131', null, '10', '140', null])
  assert.deepEqual(b.totals, [[null, null, null, null, 'Cộng số phát sinh trong kỳ', 'x', '50', '30', 'x', 'x'], [null, null, null, null, 'Số tồn cuối kỳ', 'x', 'x', 'x', '120', 'x']])
})

test('S07: số tồn chỉ ghi ở dòng cuối của mỗi ngày', () => {
  const b = ledgerBook('S07-DN', cash, at)
  assert.equal(heads(b), 'ABCDE123G')
  assert.deepEqual(b.rows.slice(1).map(r => r[7]), [null, '140', '120'])
})

test('S08: ghi nơi mở, số tài khoản; chưa khai thì nhắc', () => {
  assert.deepEqual(ledgerBook('S08-DN', cash, { ...at, bankPlace: 'Ngân hàng A', bankAccountNo: '0123' }).lines, ['Nơi mở tài khoản giao dịch: Ngân hàng A', 'Số hiệu tài khoản tại nơi gửi: 0123', at.period])
  assert.match(ledgerBook('S08-DN', cash, at).warnings.join(), /Chưa khai số tài khoản/)
})

test('S31: thời hạn chiết khấu, dư Nợ và dư Có ở hai cột', () => {
  const b = ledgerBook('S31-DN', { ...cash, accountCode: '331', openingBalance: '-100', closingBalance: '-80', rows: [row({ credit: '30', runningBalance: '-130', discountUntil: '2026-03-20' })] }, { ...at, partner: 'NCC01 – Người bán A' })
  assert.equal(heads(b), 'ABCDE12345')
  assert.deepEqual(b.rows[0].slice(-2), [null, '100'])
  assert.deepEqual(b.rows[1], ['2026-03-08', 'PT01', '2026-03-05', 'Thu', '131', '2026-03-20', null, '30', null, '130'])
  assert.deepEqual(b.totals[1].slice(5), ['x', 'x', 'x', null, '80'])
  assert.deepEqual(b.warnings, [])
  assert.match(ledgerBook('S31-DN', cash, at).warnings.join(), /từng đối tượng/)
})

test('S38 không có cột thời hạn chiết khấu', () => assert.equal(heads(ledgerBook('S38-DN', cash, at)), 'ABCDE1234'))

const stock: StockBook = { warehouseCode: 'K1', warehouseName: 'Kho một', itemCode: 'DAM', itemName: 'Dăm gỗ', unit: 'tấn', accountCode: '1521', accountName: 'Nguyên liệu', openingQty: '10', openingValue: '1000', inQty: '5', inValue: '650', outQty: '8', outValue: '900', closingQty: '7', closingValue: null, pendingRows: 1,
  rows: [{ date: '2026-03-03', documentDate: '2026-03-02', documentNumber: 'PN1', description: 'Nhập', counterAccount: '331', unitCost: '120', inQty: '5', outQty: '0', inValue: '600', outValue: null, value: '600', balanceQty: '15', balanceValue: '1600', documentId: 'a', lineNo: 1 },
    { date: '2026-03-04', documentDate: '2026-03-04', documentNumber: 'HD9', description: 'Chênh giá', counterAccount: null, unitCost: null, inQty: '0', outQty: '0', inValue: '50', outValue: null, value: '50', balanceQty: '15', balanceValue: '1650', documentId: null, lineNo: 0 },
    { date: '2026-03-05', documentDate: '2026-03-05', documentNumber: 'PX1', description: 'Xuất', counterAccount: '621', unitCost: null, inQty: '0', outQty: '8', inValue: null, outValue: null, value: null, balanceQty: '7', balanceValue: null, documentId: 'b', lineNo: 1 }] }

test('S10: đơn giá, tài khoản đối ứng, nhập và xuất riêng cột; dòng chưa tính giá được nói rõ', () => {
  const b = stockBook('S10-DN', stock, at.period)
  assert.equal(heads(b), 'ABCD12345678')
  assert.deepEqual(b.rows[0], [null, null, 'Số dư đầu kỳ', null, null, null, null, null, null, '10', '1000', null])
  assert.deepEqual(b.rows[1], ['PN1', '2026-03-02', 'Nhập', '331', '120', '5', '600', null, null, '15', '1600', null])
  assert.deepEqual(b.rows[3], ['PX1', '2026-03-05', 'Xuất', '621', null, null, null, '8', null, '7', null, 'Chờ tính giá'])
  assert.deepEqual(b.totals, [[null, null, 'Cộng', 'x', 'x', '5', '650', '8', '900', '7', null, null]])
  assert.match(b.warnings.join(), /1 dòng xuất chưa tính giá/)
})

test('S12: thẻ kho chỉ có số lượng, bỏ dòng chỉ đổi giá trị; index giữ đúng dòng gốc', () => {
  const b = stockBook('S12-DN', stock, at.period)
  assert.equal(heads(b), 'ABCDEF123G')
  assert.deepEqual(b.rows.map(r => r[4]), ['Tồn đầu kỳ', 'Nhập', 'Xuất'])
  assert.deepEqual(b.rows[2], ['2', '2026-03-05', null, 'PX1', 'Xuất', '2026-03-05', null, '8', '7', null])
  assert.deepEqual(b.source, [null, 0, 2])
  assert.deepEqual(b.warnings, [])
})

test('S11: gộp các kho theo từng vật tư của một tài khoản', () => {
  const r = (o: object) => ({ accountCode: '1521', accountName: 'Nguyên liệu', itemCode: 'DAM', itemName: 'Dăm gỗ', openingValue: '10', inValue: '5', outValue: '3', closingValue: '12', pendingOutQty: '0', ...o })
  const b = itemTotalsBook([r({}), r({ openingValue: '1.5', closingValue: '3.5' }), r({ itemCode: 'KEO', itemName: 'Gỗ keo' }), r({ accountCode: '156' })], '1521', at.period)
  assert.deepEqual(b.rows, [['1', 'DAM – Dăm gỗ', '11.5', '10', '6', '15.5'], ['2', 'KEO – Gỗ keo', '10', '5', '3', '12']])
  assert.deepEqual(b.totals, [[null, 'Cộng', '21.5', '15', '9', '27.5']])
})

test('Tổng hợp công nợ: dòng cộng từng cột, dòng không ghi đối tượng được nêu rõ', () => {
  const p = (o: object) => ({ partnerId: 'a', partnerCode: 'KH01', partnerName: 'A', openingDebit: '5', openingCredit: '0', periodDebit: '10', periodCredit: '20', closingDebit: '0', closingCredit: '5', ...o })
  const b = partnerBook({ accountCode: '131', accountName: 'Phải thu', rows: [p({}), p({ partnerId: null, partnerCode: null, partnerName: null })] }, at.period)
  assert.deepEqual(b.rows[1].slice(0, 3), ['2', null, 'Không ghi đối tượng'])
  assert.deepEqual(b.totals[0].slice(3), ['10', '0', '20', '40', '0', '10'])
})

test('hàng tiêu đề hai tầng: ô nhóm gộp ngang, ô lẻ gộp dọc, tách cột thì gộp lại theo phần', () => {
  const columns = [{ header: 'A', letter: 'A' }, { header: 'Nợ đầu', group: 'Đầu', label: 'Nợ', letter: '1' }, { header: 'Có đầu', group: 'Đầu', label: 'Có', letter: '2' }]
  assert.deepEqual(headRows(columns), { top: [{ text: 'A', span: 1, tall: true }, { text: 'Đầu', span: 2, tall: false }], sub: ['Nợ', 'Có'], letters: ['A', '1', '2'] })
  assert.deepEqual(headRows(columns, [0, 2]).top[1], { text: 'Đầu', span: 1, tall: false })
  assert.deepEqual(headRows([{ header: 'X' }]), { top: [{ text: 'X', span: 1, tall: false }], sub: [], letters: [] })
})

test('ký hiệu mẫu chỉ ghi khi năm theo Thông tư 99; S06, S11 không có số trang, S12 không có đơn vị tiền', () => {
  assert.equal(formLines('S08-DN', 'TT99')![0], 'Mẫu số S08-DN')
  assert.equal(formLines('S08-DN', 'TT133'), null)
  assert.equal(formLines(null, 'TT99'), null)
  assert.deepEqual(['S06-DN', 'S10-DN', 'S11-DN', 'S12-DN'].map(n => formParts(formLines(n, 'TT99')!)), [{ pages: false, money: true }, { pages: true, money: true }, { pages: false, money: true }, { pages: true, money: false }])
  assert.equal(trialBalanceColumns.map(c => c.letter).join(''), 'AB123456')
})
