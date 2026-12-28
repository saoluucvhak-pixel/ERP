import { test } from 'node:test'
import assert from 'node:assert/strict'
import { mapSheet, type ImportField } from './importmap.ts'

const fields: ImportField[] = [{ key: 'date', label: 'Ngày', aliases: ['ngay'], required: true, date: true }, { key: 'code', label: 'Mã', aliases: ['ma'], required: true },
  { key: 'price', label: 'Giá', aliases: ['gia', 'don gia'], numeric: true }]

test('ERP-10: ngày từ ô xlsx theo hệ 1904 và chữ dd/mm/yyyy cùng ra 15/03/2026, giữ ô gốc để xem trước', () => {
  const m = mapSheet([['Ngày', 'Mã', 'Giá'], ['44634', 'A', '1'], ['15/03/2026', 'B', '2']], fields, { serial: true, date1904: true })!
  assert.deepEqual(m.rows.map(r => r.date), ['2026-03-15', '2026-03-15'])
  assert.deepEqual(m.source, [{ date: '44634' }, { date: '15/03/2026' }])
  assert.deepEqual(m.problems, [])
})

test('ERP-10: ngày không có thật hoặc số trong CSV bị chặn, báo dòng gốc', () => {
  const m = mapSheet([['Ngày', 'Mã'], ['31/02/2026', 'A'], ['46096', 'B']], fields)!
  assert.deepEqual(m.problems.map(p => [p.line, p.field]), [[2, 'Ngày'], [3, 'Ngày']])
  assert.match(m.problems[1].message, /là số/)
})

test('ERP-10: hai cột Giá khác số liệu phải chọn; đối chứng cùng số liệu thì nhận', () => {
  const g = [['Mã', 'Ngày', 'Giá', 'Giá'], ['A', '2026-01-05', '100', '200']]
  const m = mapSheet(g, fields)!
  assert.deepEqual([m.conflicts.map(c => c.columns.map(x => x.index)), m.map.price, m.problems.length, m.missing], [[[2, 3]], undefined, 1, []])
  assert.equal(mapSheet(g, fields, { picks: { price: 3 } })!.rows[0].price, '200')
  assert.deepEqual(mapSheet([['Mã', 'Ngày', 'Giá', 'Giá'], ['A', '2026-01-05', '100', '100']], fields)!.problems, [])
  // Trùng bí danh: "Giá" và "Đơn giá" cùng là giá, khác số liệu thì cũng phải chọn; cùng số liệu thì nhận cột đúng nhãn.
  assert.deepEqual(mapSheet([['Mã', 'Ngày', 'Giá', 'Đơn giá'], ['A', '2026-01-05', '100', '200']], fields)!.conflicts.map(c => c.columns.map(x => x.header)), [['Giá', 'Đơn giá']])
  assert.equal(mapSheet([['Mã', 'Ngày', 'Đơn giá', 'Giá'], ['A', '2026-01-05', '100', '100']], fields)!.map.price, 3)
})

test('ERP-10: tổng dòng, dòng trống bỏ qua, dòng thừa ô và cột không nhận', () => {
  const m = mapSheet([['Báo cáo'], ['Ngày', 'Mã', 'Ghi chú'], ['2026-01-05', 'A', 'x'], [], ['2026-01-06', 'B', '', 'lệch']], fields)!
  assert.deepEqual([m.headerLine, m.total, m.blank, m.rows.length, m.unknown], [2, 3, 1, 2, ['Ghi chú']])
  assert.deepEqual(m.problems.map(p => p.line), [5])
})
