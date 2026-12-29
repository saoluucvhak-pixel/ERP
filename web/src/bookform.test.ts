import { test } from 'node:test'
import assert from 'node:assert/strict'
import { capitalBook, constructionBook, costCardBook, costDetailBook, salesDetailBook, vatPayableBook, vatReliefBook, assetCardBook, fixedAssetBook, foreignBook, formLines, formParts, itemTotalsBook, loanBook, locationBook, journalBook, ledgerBook, ledgerForms, mainLedgerBook, partnerBook, specialBook, stockBook, suggestForm, trialBalanceColumns, type AssetCard, type FixedAssetBook, type Ledger, type LoanBook, type SpecialForm, type StockBook } from './bookform.ts'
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
  assert.equal(suggestForm({ code: '131' }), 'S31-DN')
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

const cell = (text: string, at: number, span = 1, down = 1) => ({ text, at, span, down })
test('hàng tiêu đề nhiều tầng: ô nhóm gộp ngang, ô lẻ gộp dọc, tách cột thì gộp lại theo phần', () => {
  const columns = [{ header: 'A', letter: 'A' }, { header: 'Nợ đầu', group: 'Đầu', label: 'Nợ', letter: '1' }, { header: 'Có đầu', group: 'Đầu', label: 'Có', letter: '2' }]
  assert.deepEqual(headRows(columns), { rows: [[cell('A', 0, 1, 2), cell('Đầu', 1, 2)], [cell('Nợ', 1), cell('Có', 2)]], letters: ['A', '1', '2'] })
  assert.deepEqual(headRows(columns, [0, 2]).rows[0][1], cell('Đầu', 1))
  assert.deepEqual(headRows([{ header: 'X' }]), { rows: [[cell('X', 0)]], letters: [] })
  // Ba tầng như S21: "Ghi tăng" gồm nhóm "Chứng từ" và ô "Tên" gộp dọc hai hàng còn lại; hai nhóm "Chứng từ" cạnh nhau của hai phần khác nhau không nhập làm một.
  const three = [{ header: 'STT' }, { header: 'a', group: ['Tăng', 'Chứng từ'], label: 'Số' }, { header: 'b', group: ['Tăng', 'Chứng từ'], label: 'Ngày' }, { header: 'Tên', group: 'Tăng', label: 'Tên' }, { header: 'c', group: ['Giảm', 'Chứng từ'], label: 'Số' }]
  assert.deepEqual(headRows(three).rows, [[cell('STT', 0, 1, 3), cell('Tăng', 1, 3), cell('Giảm', 4)], [cell('Chứng từ', 1, 2), cell('Tên', 3, 1, 2), cell('Chứng từ', 4)], [cell('Số', 1), cell('Ngày', 2), cell('Số', 4)]])
})

const fa: FixedAssetBook = { from: '2026-01-01', to: '2026-12-31', yearEnd: '2026-12-31', rows: [
  { accountId: 'a', accountCode: '2112', accountName: 'Máy móc', code: 'TS01', name: 'Máy nghiền', specs: '5 tấn/giờ', origin: 'Nhật Bản', inServiceDate: '2026-01-15', documentNumber: 'HD1', documentDate: '2026-01-10', cost: '120', yearlyRate: '20', yearlyAmount: '24', accumulatedAtDisposal: null, disposalNumber: null, disposalDate: null, disposalReason: null },
  { accountId: 'a', accountCode: '2112', accountName: 'Máy móc', code: 'TS02', name: 'Máy cũ', specs: null, origin: null, inServiceDate: '2020-02-01', documentNumber: 'SDDK', documentDate: '2026-01-01', cost: '60', yearlyRate: null, yearlyAmount: '5', accumulatedAtDisposal: '50', disposalNumber: 'GG1', disposalDate: '2026-02-20', disposalReason: 'Thanh lý' },
  { accountId: 'b', accountCode: '2113', accountName: 'Xe', code: 'TS03', name: 'Xe', specs: null, origin: null, inServiceDate: '2026-02-01', documentNumber: 'HD2', documentDate: '2026-02-01', cost: '9', yearlyRate: '10', yearlyAmount: '1', accumulatedAtDisposal: null, disposalNumber: null, disposalDate: null, disposalReason: null }] }

test('S21: mỗi loại tài sản một sổ, tỷ lệ và mức khấu hao năm, phần ghi giảm; mức thay đổi theo năm thì nói rõ', () => {
  const b = fixedAssetBook(fa, 'a')
  assert.equal(heads(b), 'ABCDEGH1234IKL')
  assert.deepEqual(b.lines, ['Năm: 2026', 'Loại tài sản: 2112 – Máy móc'])
  assert.deepEqual(b.rows, [['1', 'HD1', '2026-01-10', 'Máy nghiền, 5 tấn/giờ', 'Nhật Bản', '01/2026', 'TS01', '120', '20', '24', null, null, null, null],
    ['2', 'SDDK', '2026-01-01', 'Máy cũ', null, '02/2020', 'TS02', '60', null, '5', '50', 'GG1', '2026-02-20', 'Thanh lý']])
  assert.deepEqual(b.totals, [[null, null, null, 'Cộng', 'x', 'x', 'x', '180', null, '29', '50', 'x', 'x', 'x']])
  assert.match(b.warnings.join(), /1 tài sản có mức khấu hao thay đổi/)
  assert.deepEqual(fixedAssetBook({ ...fa, to: '2026-06-30' }, 'b').lines[0], 'Năm: 2026 (đến ngày 30/06/2026)')
  assert.deepEqual(fixedAssetBook({ ...fa, from: '2026-04-01', to: '2027-03-31', yearEnd: '2027-03-31' }, 'b').lines[0], 'Năm: từ ngày 01/04/2026 đến ngày 31/03/2027')
})

test('S22: tăng và giảm tại nơi sử dụng trên cùng dòng; thiếu số lượng, số biên bản, thẻ chưa bàn giao thì nhắc', () => {
  const r = { department: 'Xưởng 1', assetId: 'x', kind: 'Tool' as const, code: 'CC01', name: 'Kìm', specs: null, unit: 'bộ', inNumber: 'BG1', inDate: '2026-01-16', quantity: '4', unitPrice: '15', amount: '60', outNumber: 'BG2', outDate: '2026-03-01', outReason: 'Điều chuyển sang Xưởng 2', note: 'Kèm máy' }
  const b = locationBook({ from: '2026-01-01', to: '2026-12-31', yearEnd: '2026-12-31', unassigned: 2, rows: [r, { ...r, inNumber: null, quantity: null, unitPrice: null, outNumber: null, outDate: null, outReason: null, note: null }, { ...r, department: 'Xưởng 2' }] }, 'Xưởng 1')
  assert.equal(heads(b), 'ABCD123=1x2EGH45I')
  assert.deepEqual(b.rows, [['BG1', '2026-01-16', 'CC01 – Kìm', 'bộ', '4', '15', '60', 'BG2', '2026-03-01', 'Điều chuyển sang Xưởng 2', '4', '60', 'Kèm máy'], [null, '2026-01-16', 'CC01 – Kìm', 'bộ', null, null, '60', null, null, null, null, null, null]])
  assert.deepEqual(b.totals, [])
  assert.match(b.warnings.join('|'), /1 dòng chưa có số biên bản.*1 dòng chưa có số lượng.*2 tài sản, dụng cụ đang dùng chưa bàn giao/)
})

test('S23: nguyên giá và hao mòn từng năm đi song song, phụ tùng kèm theo, phần ghi giảm ở cuối; ô chưa khai để chấm', () => {
  const card: AssetCard = { code: 'TS01', name: 'Máy nghiền', inServiceDate: '2026-01-15', department: 'Xưởng 1', costs: [{ number: 'HD1', date: '2026-01-10', description: 'Mua máy', amount: '50' }],
    wear: [{ year: 'Đến 31/12/2025', amount: '10', cumulative: '10' }, { year: '2026', amount: '5', cumulative: '15' }], disposalNumber: 'GG1', disposalDate: '2026-05-01', disposalReason: 'Thanh lý',
    profile: { specs: 'MX-5', origin: 'Đức', madeYear: 2024, capacity: null, handoverNo: 'BB-07', handoverDate: '2026-01-14', suspendedOn: null, suspendReason: null, accessories: [{ name: 'Mô tơ', unit: 'cái', quantity: '2', value: '3' }] } }
  const b = assetCardBook(card)
  assert.equal(heads(b), 'ABC1234')
  assert.deepEqual(b.rows, [['HD1', '2026-01-10', 'Mua máy', '50', 'Đến 31/12/2025', '10', '10'], [null, null, null, null, '2026', '5', '15']])
  assert.ok(b.lines.includes('Căn cứ vào Biên bản giao nhận TSCĐ số BB-07 ngày 14/01/2026'))
  assert.ok(b.lines.includes('Tên, ký mã hiệu, quy cách (cấp hạng) TSCĐ: Máy nghiền, MX-5. Số hiệu TSCĐ: TS01'))
  assert.ok(b.lines.some(x => x.startsWith('Công suất (diện tích thiết kế): ……')))
  assert.equal(b.sections![0].name, 'Dụng cụ phụ tùng kèm theo')
  assert.deepEqual(b.sections![0].rows, [['1', 'Mô tơ', 'cái', '2', '3']])
  assert.deepEqual(b.after, ['Ghi giảm TSCĐ chứng từ số: GG1 ngày 01/05/2026', 'Lý do giảm: Thanh lý'])
  assert.deepEqual(assetCardBook({ ...card, disposalDate: null, disposalNumber: null, disposalReason: null, profile: { ...card.profile, accessories: [] } }).sections![0].rows, [[null, null, null, null, null]])
})

test('S32, S33: nguyên tệ và quy đổi ở bốn cặp cột; dòng đánh giá lại chỉ có số quy đổi', () => {
  const usd: Ledger = { ...cash, accountCode: '131', accountName: 'Phải thu', openingBalance: '2500', totalDebit: '5080', totalCredit: '1255', closingBalance: '6325', openingForeign: '100', totalForeignDebit: '200', totalForeignCredit: '50', closingForeign: '250',
    rows: [row({ debit: '5040', runningBalance: '7540', foreignAmount: '200', exchangeRate: '25.2', runningForeign: '300', discountUntil: '2026-03-20' }), row({ credit: '1255', runningBalance: '6285', foreignAmount: '50', exchangeRate: '25.1', runningForeign: '250' }), row({ debit: '40', runningBalance: '6325', foreignAmount: null, exchangeRate: null, runningForeign: '250' })] }
  const who = { partner: 'KH01 – A', currency: 'USD', period: at.period }
  const b = foreignBook('S32-DN', usd, who)
  assert.equal(heads(b), 'ABCDE12345678910')
  assert.deepEqual(b.lines, ['(Dùng cho TK: 131, 331)', 'Tài khoản: 131 – Phải thu', 'Đối tượng: KH01 – A', 'Loại ngoại tệ: USD', at.period])
  assert.deepEqual(b.rows[0].slice(5), [null, null, null, null, null, null, '100', '2500', null, null])
  assert.deepEqual(b.rows[1].slice(5), ['25.2', '2026-03-20', '200', '5040', null, null, '300', '7540', null, null])
  assert.deepEqual(b.rows[3].slice(5), [null, null, null, '40', null, null, '250', '6325', null, null])
  assert.deepEqual(b.totals.map(r => r.slice(4)), [['x', 'x', 'x', '200', '5080', '50', '1255', 'x', 'x', 'x', 'x'], ['x', 'x', 'x', 'x', 'x', 'x', 'x', '250', '6325', null, null]])
  assert.deepEqual(b.warnings, [])
  const o = foreignBook('S33-DN', { ...usd, accountCode: '3388' }, { ...who, partner: '' })
  assert.equal(heads(o), 'ABCDE123456789')
  assert.match(o.warnings.join(), /từng đối tượng/)
  assert.match(foreignBook('S33-DN', usd, who).warnings.join(), /S32-DN/)
  // Mã tài khoản riêng của công ty không theo số hiệu của chế độ thì không đoán mẫu.
  assert.deepEqual(foreignBook('S32-DN', { ...usd, accountCode: 'AR' }, who).warnings, [])
})

test('S34: mỗi khế ước một sổ, ngày đến hạn ở dòng nhận vay; khế ước ngoại tệ nói rõ là số quy đổi', () => {
  const d: LoanBook = { code: 'KU-01', description: 'Vay vốn lưu động', accountCode: '3411', accountName: 'Các khoản đi vay', lenderCode: 'VCB', lenderName: 'Ngân hàng A', currency: null, startDate: '2026-01-05', annualRatePercent: '10.5', openingBalance: '-500', totalDebit: '100', totalCredit: '300', closingBalance: '-700',
    rows: [{ postingDate: '2026-02-03', documentDate: '2026-02-02', voucherNumber: 'BC1', voucherId: 'v', description: 'Giải ngân', counterAccounts: '1121', dueDate: '2026-12-31', debit: '0', credit: '300' }] }
  const b = loanBook(d, at.period)
  assert.equal(heads(b), 'ABCDEG12')
  assert.deepEqual(b.lines, ['(Dùng cho TK 341)', 'Tài khoản: 3411 – Các khoản đi vay', 'Đối tượng cho vay: VCB – Ngân hàng A', 'Khế ước vay: Vay vốn lưu động. Số KU-01 ngày 05/01/2026', '(Tỷ lệ lãi vay: 10,5%/năm)', at.period])
  assert.deepEqual(b.rows, [[null, null, null, 'Số dư đầu kỳ', null, null, null, '500'], ['2026-02-03', 'BC1', '2026-02-02', 'Giải ngân', '1121', '2026-12-31', null, '300']])
  assert.deepEqual(b.totals, [[null, null, null, 'Cộng số phát sinh', 'x', 'x', '100', '300'], [null, null, null, 'Số dư cuối kỳ', 'x', 'x', null, '700']])
  assert.match(loanBook({ ...d, currency: 'USD' }, at.period).warnings.join(), /USD.*đánh giá lại/)
})

test('ký hiệu mẫu chỉ ghi khi năm theo Thông tư 99; S06, S11 không có số trang, S12 không có đơn vị tiền', () => {
  assert.equal(formLines('S08-DN', 'TT99')![0], 'Mẫu số S08-DN')
  assert.equal(formLines('S08-DN', 'TT133'), null)
  assert.equal(formLines(null, 'TT99'), null)
  assert.deepEqual(['S06-DN', 'S10-DN', 'S11-DN', 'S12-DN', 'S23-DN'].map(n => formParts(formLines(n, 'TT99')!)), [{ pages: false, money: true }, { pages: true, money: true }, { pages: false, money: true }, { pages: true, money: false }, { pages: false, money: true }])
  assert.equal(trialBalanceColumns.map(c => c.letter).join(''), 'AB123456')
})

const jr = (rowNo: number, accountCode: string, debit: string, credit: string) => ({ rowNo, postingDate: '2026-03-05', documentDate: '2026-03-04', voucherType: 'GJ', voucherNumber: 'PK1', voucherId: 'v', lineNo: 1, accountCode, partnerCode: null, debit, credit, description: 'Bán hàng' })
test('S03a: số cộng mang sang, số thứ tự dòng, mỗi tài khoản một dòng', () => {
  const b = journalBook({ from: '2026-03-01', to: '2026-03-31', yearStart: '2026-01-01', carriedDebit: '500', carriedCredit: '500', totalDebit: '1000', totalCredit: '1000', rows: [jr(3, '131', '1000', '0'), jr(4, '511', '0', '1000')] })
  assert.equal(b.no, 'S03a-DN'); assert.equal(heads(b), 'ABCDEGH12')
  assert.deepEqual(b.rows[0], [null, null, null, 'Số trang trước chuyển sang', null, null, null, '500', '500'])
  assert.deepEqual(b.rows[1], ['2026-03-05', 'PK1', '2026-03-04', 'Bán hàng', '✓', '3', '131', '1000', null])
  assert.deepEqual(b.rows[2].slice(5), ['4', '511', null, '1000'])
  assert.deepEqual(b.totals.map(r => r.slice(3)), [['Cộng phát sinh trong kỳ', 'x', 'x', 'x', '1000', '1000'], ['Cộng chuyển sang trang sau', 'x', 'x', 'x', '1500', '1500']])
  assert.deepEqual(b.source, [null, 0, 1])
})

const main = { accountCode: '111', accountName: 'Tiền mặt', from: '2026-05-01', to: '2026-05-31', yearStart: '2026-01-01', openingDebit: '310', openingCredit: '0', totalDebit: '400', totalCredit: '0', closingDebit: '710', closingCredit: '0',
  quarterStart: '2026-04-01', quarterDebit: '600', quarterCredit: '0', rows: [{ rowNo: 7, postingDate: '2026-05-06', documentDate: '2026-05-06', voucherNumber: 'PT1', voucherId: 'v', description: 'Thu nợ', counterAccounts: '131', debit: '400', credit: '0' }] }
test('S03b: số dư, dòng Nhật ký chung dẫn về, cộng tháng và lũy kế từ đầu quý', () => {
  const b = mainLedgerBook(main)
  assert.equal(b.no, 'S03b-DN'); assert.equal(heads(b), 'ABCDEGH12')
  assert.deepEqual(b.lines, ['(Dùng cho hình thức kế toán Nhật ký chung)', 'Từ ngày 01/05/2026 đến ngày 31/05/2026', 'Tên tài khoản: Tiền mặt', 'Số hiệu: 111'])
  assert.deepEqual(b.rows.map(r => r[3]), ['Số dư đầu tháng', 'Số phát sinh trong tháng', 'Thu nợ'])
  assert.deepEqual(b.rows[0].slice(-2), ['310', null])
  assert.deepEqual(b.rows[2], ['2026-05-06', 'PT1', '2026-05-06', 'Thu nợ', null, '7', '131', '400', null])
  assert.deepEqual(b.totals.map(r => [r[3], r[7], r[8]]), [['Cộng số phát sinh tháng', '400', '0'], ['Số dư cuối tháng', '710', null], ['Cộng lũy kế từ đầu quý', '600', '0']])
})

test('S03b nhiều tháng: có dòng cộng từng tháng; mở từ đầu năm thì ghi số dư đầu năm', () => {
  const b = mainLedgerBook({ ...main, from: '2026-01-01', rows: [{ ...main.rows[0], postingDate: '2026-02-03', debit: '100' }, { ...main.rows[0], debit: '0', credit: '30' }] })
  assert.deepEqual(b.rows.map(r => r[3]), ['Số dư đầu năm', 'Số phát sinh trong kỳ', 'Thu nợ', 'Cộng số phát sinh tháng 02/2026', 'Thu nợ', 'Cộng số phát sinh tháng 05/2026'])
  assert.deepEqual([b.rows[3].slice(7), b.rows[5].slice(7)], [['100', '0'], ['0', '30']])
  assert.deepEqual(b.source, [null, null, 0, null, 1, null])
  assert.deepEqual(b.totals.map(r => r[3]), ['Cộng số phát sinh kỳ', 'Số dư cuối kỳ', 'Cộng lũy kế từ đầu quý'])
})

const acc = (code: string) => ({ accountId: code, code, name: `Tên ${code}` })
const special: SpecialForm = { journal: 'CashReceipts', from: '2026-03-01', to: '2026-03-31', yearStart: '2026-01-01', account: acc('1111'), columns: [acc('131'), acc('511')], hasOther: true, choices: [],
  carried: { main: '100', amounts: ['100', '0'], other: '0' }, total: { main: '105', amounts: ['90', '0'], other: '15' }, leftOutCount: 1, leftOutAmount: '40', notMoney: '10',
  rows: [{ postingDate: '2026-03-02', documentDate: '2026-03-01', voucherNumber: 'PT1', voucherId: 'v', description: 'Thu nợ', continued: false, main: '105', amounts: ['90', null], other: '10', otherAccount: '3331' },
    { postingDate: '2026-03-02', documentDate: '2026-03-01', voucherNumber: 'PT1', voucherId: 'v', description: 'Thu nợ', continued: true, main: null, amounts: [null, null], other: '5', otherAccount: '711' }] }

test('S03a1, S03a2: đủ bốn cột tài khoản, cột chưa dùng để trống, phần không phải tiền thu nêu ở cuối sổ', () => {
  const b = specialBook(special)
  assert.equal(b.no, 'S03a1-DN'); assert.equal(b.title, 'Sổ Nhật ký thu tiền'); assert.equal(heads(b), 'ABCD123456E')
  assert.deepEqual(headRows(b.columns).rows[0].map(c => c.text), ['Ngày, tháng ghi sổ', 'Chứng từ', 'Diễn giải', 'Ghi Nợ TK 1111', 'Ghi Có các TK'])
  assert.deepEqual(b.rows[0], [null, null, null, 'Số trang trước chuyển sang', '100', '100', null, null, null, null, null])
  assert.deepEqual(b.rows[1], ['2026-03-02', 'PT1', '2026-03-01', 'Thu nợ', '105', '90', null, null, null, '10', '3331'])
  assert.deepEqual(b.rows[2], [null, null, null, null, null, null, null, null, null, '5', '711'])
  assert.deepEqual(b.totals.map(r => r.slice(3, 6)), [['Cộng phát sinh trong kỳ', '105', '90'], ['Cộng chuyển sang trang sau', '205', '190']])
  assert.equal(b.totals[1][9], '15'); assert.deepEqual(b.source, [null, 0, 1])
  assert.ok(b.after!.some(x => x.includes('1 bút toán') && x.includes('40')) && b.after!.some(x => x.startsWith('Phần không phải tiền thu') && x.includes('10')))
  const paid = specialBook({ ...special, journal: 'CashPayments', account: null })
  assert.equal(paid.no, 'S03a2-DN'); assert.equal(paid.columns[4].header, 'Ghi Có TK tiền')
})

test('S03a3: số hiệu đứng trước số tiền ở tài khoản khác, cột cuối là phải trả người bán', () => {
  const b = specialBook({ ...special, journal: 'Purchases', account: null, leftOutCount: 0, notMoney: '0', columns: [acc('152')], carried: { main: '0', amounts: ['0'], other: '0' }, total: { main: '110', amounts: ['100'], other: '10' }, rows: [{ ...special.rows[0], main: '110', amounts: ['100'], other: '10', otherAccount: '1331' }] })
  assert.equal(b.no, 'S03a3-DN'); assert.equal(heads(b), 'ABCD12E34')
  assert.deepEqual(b.rows[1].slice(4), ['100', null, '1331', '10', '110'])
  assert.equal(b.after!.length, 0)
  const back = specialBook({ ...special, journal: 'Purchases', account: null, leftOutCount: 0, notMoney: '0', columns: [acc('152')], rows: [{ ...special.rows[0], main: '95', amounts: ['100'], other: '-5', otherAccount: '711' }] })
  assert.equal(back.rows[1][6], '711 (Có)'); assert.ok(back.after![0].startsWith('Số âm'))
})

test('S03a4: ba cột doanh thu; nhiều tài khoản hơn thì cột thứ ba là doanh thu khác', () => {
  const one = { ...special.rows[0], main: '30', amounts: ['10', '20'], other: null, otherAccount: null }, sums = { main: '30', amounts: ['10', '20'], other: '0' }
  const b = specialBook({ ...special, journal: 'Sales', account: null, notMoney: '0', hasOther: false, carried: sums, total: sums, rows: [one] })
  assert.equal(b.no, 'S03a4-DN'); assert.equal(heads(b), 'ABCD1234')
  assert.deepEqual(b.rows[1].slice(4), ['30', '10', '20', null]); assert.ok(b.after!.some(x => x.includes('thuế GTGT')))
  const more = specialBook({ ...special, journal: 'Sales', account: null, notMoney: '0', carried: sums, total: { main: '37', amounts: ['10', '20'], other: '7' }, rows: [{ ...one, main: '37', other: '7', otherAccount: '5118' }] })
  assert.equal(more.columns.at(-1)!.label, 'Doanh thu khác'); assert.equal(more.rows[1].at(-1), '7'); assert.equal(more.totals[1].at(-1), '7')
})

const doc1 = { postingDate: '2026-03-05', documentDate: '2026-03-04', voucherNumber: 'CT1', voucherId: 'v', description: 'Nghiệp vụ', counterAccounts: '112' }
test('S35: doanh thu thuần, giá vốn, lãi gộp ghi ở cột thành tiền; chưa biết giá vốn thì để trống', () => {
  const d = { itemCode: 'DAM', itemName: 'Dăm gỗ', unit: 'tấn', from: '2026-03-01', to: '2026-03-31', totalQuantity: '10', totalAmount: '1000', totalDeduction: '50', netRevenue: '950', cost: '600', grossProfit: '350', whyNoCost: null, bdmtRows: 0, noItemRevenue: '0', rows: [{ ...doc1, documentNumber: 'HD1', quantity: '10', unitPrice: '100', amount: '1000', deduction: null }] }
  const b = salesDetailBook(d)
  assert.equal(heads(b), 'ABCDE12345'); assert.deepEqual(b.rows[0].slice(4), ['112', '10', '100', '1000', null, null])
  assert.deepEqual(b.totals.map(r => r[7]), ['1000', '950', '600', '350']); assert.equal(b.totals[0][9], '50')
  assert.deepEqual(salesDetailBook({ ...d, cost: null, grossProfit: null }).totals.slice(2).map(r => r[7]), [null, null])
})

test('S35: giá vốn có điều chỉnh sau khi bán thì ghi chú số đó dưới sổ; không có thì không ghi', () => {
  const d = { itemCode: 'DAM', itemName: 'Dăm gỗ', unit: 'tấn', from: '2026-03-01', to: '2026-03-31', totalQuantity: '4', totalAmount: '20000', totalDeduction: '0', netRevenue: '20000', cost: '4400', grossProfit: '15600', whyNoCost: null, bdmtRows: 0, noItemRevenue: '0', rows: [] }
  assert.equal(salesDetailBook({ ...d, costAdjustment: '400' }).after!.length, 2)
  assert.match(salesDetailBook({ ...d, costAdjustment: '400' }).after![1], /^Giá vốn hàng bán gồm 400 điều chỉnh sau khi bán/)
  assert.equal(salesDetailBook({ ...d, costAdjustment: '0' }).after!.length, 1)
  assert.equal(salesDetailBook(d).after!.length, 1)
})

test('S36: luôn đủ cột 1 đến 8; vượt bảy tài khoản thì cột 8 là Khác', () => {
  const sum = (total: string, amounts: string[] | null, other: string | null = null) => ({ total, amounts, other })
  const d = { account: acc('627'), from: '2026-03-01', to: '2026-03-31', split: 'Child' as const, columns: [acc('6271'), acc('6277')], hasOther: false, opening: sum('0', ['0', '0']), totalDebit: sum('30', ['10', '20']), totalCredit: sum('30', ['10', '20']), closing: sum('0', ['0', '0']), choices: [], products: [], rows: [{ ...doc1, total: '10', amounts: ['10', null], other: null }] }
  const b = costDetailBook(d)
  assert.equal(heads(b), 'ABCDE12345678'); assert.deepEqual(b.rows[2].slice(5, 9), ['10', '10', null, null]); assert.deepEqual(b.source, [null, null, 0]); assert.equal(b.totals[1][3], '- Ghi Có TK 627')
  assert.deepEqual(headRows(b.columns).rows[0].map(c => c.text).at(-1), 'Ghi Nợ Tài khoản 627')
  const more = costDetailBook({ ...d, hasOther: true, columns: ['1', '2', '3', '4', '5', '6'].map(acc), totalDebit: sum('9', ['1', '1', '1', '1', '1', '1'], '3') })
  assert.equal(heads(more), 'ABCDE12345678'); assert.equal(more.columns.at(-1)!.label, 'Khác'); assert.equal(more.totals[0].at(-1), '3')
})

test('S37: bốn dòng, tám cột khoản mục, không có số trang và ngày mở sổ', () => {
  const l = (total: string, amounts: string[] | null) => ({ total, amounts })
  const b = costCardBook({ objectCode: 'SX', objectName: 'SX', itemCode: 'TP', itemName: 'Thành phẩm', unit: 'cái', periodStart: '2026-03-01', periodEnd: '2026-03-31', split: 'Material', columns: ['Nguyên liệu, vật liệu', '622 Nhân công'], opening: l('0', ['0', '0']), incurred: l('90', ['40', '50']), output: l('81', ['31', '50']), closing: l('9', ['9', '0']), quantity: '10', unitCost: '8.1', notes: [] })
  assert.equal(heads(b), 'A123456789'); assert.deepEqual(b.rows.map(r => r[1]), ['0', '90', '81', '9']); assert.deepEqual(b.rows[3].slice(2, 4), ['9', null]); assert.equal(b.lines[0], 'Tháng 03/2026')
  assert.deepEqual(formParts(['Mẫu số S37-DN']), { pages: false, money: true })
})

test('S51: phát sinh giảm, tăng và số dư của bốn loại vốn', () => {
  const b = capitalBook({ from: '2026-01-01', to: '2026-12-31', accounts: [acc('411')], opening: ['100', '0', '0', '0'], totalDecrease: ['0', '0', '0', '0'], totalIncrease: ['50', '5', '0', '0'], closing: ['150', '5', '0', '0'], rows: [{ ...doc1, decrease: ['0', '0', '0', '0'], increase: ['50', '0', '0', '0'], balance: ['150', '0', '0', '0'] }] })
  assert.equal(heads(b), 'ABCDE123456789101112'); assert.deepEqual(b.rows[0].slice(13), ['100', '0', '0', '0']); assert.equal(b.rows[2][9], '50'); assert.equal(b.totals[0][4], 'x'); assert.deepEqual(b.totals[1].slice(13), ['150', '5', '0', '0'])
  assert.equal(headRows(b.columns).rows.length, 3)
})

test('S52: cột 1 bằng cột 2, 3, 7; bàn giao chỉ trừ vào số dư', () => {
  const c = (building: string, toInstall: string, ready: string, tools: string, other: string, total: string) => ({ building, toInstall, ready, tools, other, total }), zero = c('0', '0', '0', '0', '0', '0'), all = c('800', '200', '0', '100', '0', '1100')
  const b = constructionBook({ project: { id: 'p', code: 'NX', name: 'Nhà xưởng', workItem: null, startedOn: '2026-01-10', completedOn: null, budget: '5000', rowVersion: 1, spent: '1100', handedOver: '500' }, from: '2026-05-01', to: '2026-05-31', openingCost: all, openingHandedOver: '0', period: zero, periodHandedOver: '500', quarterStart: '2026-04-01', quarter: all, year: all, sinceStart: all, sinceStartHandedOver: '500', unassigned: 0, rows: [{ ...doc1, cost: zero, handedOver: '500' }] })
  assert.equal(heads(b), 'ABCDE1234567F'); assert.deepEqual(b.rows[0].slice(5), ['1100', '800', '300', '200', null, '100', null, null])
  assert.equal(b.rows[2][5], null); assert.equal(b.rows[2][12], 'Bàn giao, quyết toán 500')
  assert.deepEqual(b.totals.map(r => r[5]), ['0', '600', '1100', '1100', '1100']); assert.equal(b.totals[1][6], null)
  assert.ok(b.lines.includes('Khởi công: 10/01/2026') && b.lines.includes('Tổng dự toán: 5.000'))
})

test('S61, S62, S63: số dư ở cột phải nộp, ở cột được hoàn, được miễn giảm', () => {
  const p = vatPayableBook({ from: '2026-03-01', to: '2026-03-31', accounts: [acc('33311')], opening: '10', totalPaid: '45', totalPayable: '40', closing: '5', rows: [{ ...doc1, paid: '45', payable: '0' }] })
  assert.equal(heads(p), 'ABC12'); assert.deepEqual(p.rows[0].slice(3), [null, '10']); assert.deepEqual(p.rows[2].slice(3), ['45', null]); assert.deepEqual(p.totals.map(r => r.slice(3)), [['45', '40'], [null, '5']]); assert.ok(p.after![0].includes('phương pháp trực tiếp'))
  const d = { kind: 'Refund' as const, from: '2026-03-01', to: '2026-03-31', opening: '100', totalGranted: '0', totalSettled: '60', closing: '40', ledgerRefund: '60', rows: [{ id: 'r', entryDate: '2026-03-10', documentNo: 'QĐ-1', documentDate: '2026-03-10', description: 'Nhận tiền', granted: null, settled: '60' }] }
  const r = vatReliefBook(d); assert.equal(r.no, 'S62-DN'); assert.deepEqual(r.rows[0].slice(3), ['100', null]); assert.deepEqual(r.totals[1].slice(3), ['40', null])
  const e = vatReliefBook({ ...d, kind: 'Exemption' }); assert.equal(e.no, 'S63-DN'); assert.equal(e.columns[3].header, 'Số thuế GTGT được miễn giảm')
})
