import { test } from 'node:test'
import assert from 'node:assert/strict'
import { fiscalParts, groupRows, options, sortRows, totalsOf, viewRows, wholeRange, type DataColumn, type Row } from './datatable.ts'

const columns: DataColumn[] = [{ key: 'date', header: 'Ngày', kind: 'date' }, { key: 'account', header: 'Tài khoản' }, { key: 'text', header: 'Diễn giải' }, { key: 'debit', header: 'Nợ', kind: 'money', total: true }, { key: 'credit', header: 'Có', kind: 'money', total: true }, { key: 'qty', header: 'SL', kind: 'quantity' }]
const row = (date: string, account: string, text: string, debit: string, credit: string): Row => ({ date, account, text, debit, credit, qty: '1' })
const rows = [row('2026-03-05', '131', 'Bán dăm gỗ', '1000000', '0'), row('2026-03-02', '511', 'Bán dăm gỗ', '0', '1000000'), row('2026-03-09', '131', 'Thu nợ', '0', '9007199254740993.5')]
const state = { q: '', sel: {}, chip: null, from: '', to: '' }
const chips = [{ key: 'in', label: 'Có phát sinh Nợ', test: (r: Row) => r.debit !== '0' }]

test('tìm không dấu trên mọi cột chữ, so tiền với bất kỳ cột tiền nào', () => {
  assert.equal(viewRows(rows, columns, chips, { ...state, q: 'dam go' }).length, 2)
  assert.deepEqual(viewRows(rows, columns, chips, { ...state, q: 'dam go 511' }).map(r => r.account), ['511'])
  assert.deepEqual(viewRows(rows, columns, chips, { ...state, q: '>2tr' }).map(r => r.text), ['Thu nợ'])
  assert.equal(viewRows(rows, columns, chips, { ...state, q: '>=1tr' }).length, 3)
})
test('tìm được ngày theo cách người dùng đọc', () => assert.equal(viewRows(rows, columns, chips, { ...state, q: '05/03/2026' }).length, 1))
test('chọn trong danh sách và lọc nhanh cùng áp dụng; khóa nhóm "Cộng theo" không phải điều kiện lọc', () => {
  assert.equal(viewRows(rows, columns, chips, { ...state, sel: { account: '131', by: 'account' }, chip: 'in' }).length, 1)
})
test('sắp xếp số theo giá trị, chữ theo tiếng Việt, ô trống xuống cuối; không đổi mảng gốc', () => {
  assert.deepEqual(sortRows(rows, columns[4], 'desc').map(r => r.credit), ['9007199254740993.5', '1000000', '0'])
  assert.deepEqual(sortRows([{ ...rows[0], date: null }, rows[1], rows[2]], columns[0], 'asc').map(r => r.date), ['2026-03-02', '2026-03-09', null])
  assert.deepEqual(sortRows([{ ...rows[0], date: null }, rows[1]], columns[0], 'desc').map(r => r.date), ['2026-03-02', null])
  assert.equal(rows[0].date, '2026-03-05')
})
test('cộng đúng từng đồng, chỉ cộng cột khai có tổng', () => assert.deepEqual(totalsOf(rows, columns), ['Cộng 3 dòng', null, null, '1000000', '9007199255740993.5', null]))
test('cộng theo một cột: số dòng và tổng của từng nhóm, nhóm trống được nêu tên', () => {
  const g = groupRows([...rows, { ...rows[0], account: null }], columns, 'account')
  assert.deepEqual(g.columns.map(c => c.header), ['Tài khoản', 'Số dòng', 'Nợ', 'Có'])
  assert.deepEqual(g.rows, [['131', '2', '1000000', '9007199254740993.5'], ['511', '1', '0', '1000000'], ['(trống)', '1', '1000000', '0']])
})
test('danh sách chọn lấy từ số liệu, có tên kèm mã và giữ mục đang chọn dù kỳ này không có', () => {
  assert.deepEqual(options([{ a: '131', n: 'Phải thu' }, { a: '111', n: null }, { a: '131', n: 'Phải thu' }, { a: null, n: null }], 'a', 'n', '999'), [{ value: '111', label: '111' }, { value: '131', label: '131 – Phải thu' }, { value: '999', label: '999' }])
})
const years = [{ fiscalYearId: 'a', startDate: '2025-01-01', endDate: '2025-12-31' }, { fiscalYearId: 'b', startDate: '2026-01-01', endDate: '2026-06-30' }, { fiscalYearId: 'b', startDate: '2026-07-01', endDate: '2026-12-31' }]
test('khoảng ngày nhiều năm được chia theo năm tài chính; bỏ trống ngày thì lấy hết các kỳ đã khai', () => {
  assert.deepEqual(fiscalParts(years, '2025-11-01', '2026-02-10'), [{ from: '2025-11-01', to: '2025-12-31' }, { from: '2026-01-01', to: '2026-02-10' }])
  assert.deepEqual(fiscalParts(years, '2024-01-01', '2024-12-31'), [])
  assert.deepEqual(wholeRange(years, '', ''), { from: '2025-01-01', to: '2026-12-31' })
  assert.deepEqual(wholeRange(years, '2026-03-01', '2026-03-31'), { from: '2026-03-01', to: '2026-03-31' })
  assert.equal(wholeRange(years, '0002-03-01', '2026-03-31'), null); assert.equal(wholeRange(years, '2026-04-01', '2026-03-31'), null); assert.equal(wholeRange([], '', ''), null)
})

test('ô tìm và sắp xếp so số tiền bằng chuỗi thập phân, không qua số thực (lỗi 8)', () => {
  // Số thực chỉ giữ khoảng 15–16 chữ số: 999.999.999.999.999,9999 và 1.000.000.000.000.000 thành cùng một số.
  const big = [row('2026-03-01', '131', 'A', '999999999999999.9999', '0'), row('2026-03-02', '131', 'B', '1000000000000000', '0'), row('2026-03-03', '131', 'C', '9007199254740993', '0')]
  assert.deepEqual(viewRows(big, columns, [], { ...state, q: '=999.999.999.999.999,9999' }).map(r => r.text), ['A'])
  assert.deepEqual(viewRows(big, columns, [], { ...state, q: '>999.999.999.999.999,9999' }).map(r => r.text), ['B', 'C'])
  assert.deepEqual(sortRows([big[2], big[1], big[0]], columns[3], 'asc').map(r => r.text), ['A', 'B', 'C'])
  assert.deepEqual(sortRows([row('', '', 'x', '9007199254740992', '0'), row('', '', 'y', '9007199254740993', '0')], columns[3], 'desc').map(r => r.text), ['y', 'x'])
})
