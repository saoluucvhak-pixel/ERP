import { test } from 'node:test'
import assert from 'node:assert/strict'
import { readPaste, type PasteColumn } from './pastetable.ts'

const cols: PasteColumn[] = [{ key: 'qty', kind: 'quantity', label: 'SL' }, { key: 'price', kind: 'money', label: 'Giá' }]

test('ERP-10: hai cột Giá khác số liệu thì phải chọn cột, chọn xong mới đọc', () => {
  const r = readPaste('SL\tGiá\tGiá\n2\t100\t200', cols)
  assert.deepEqual(r.conflicts, [{ key: 'price', label: 'Giá', columns: [{ index: 1, header: 'Giá' }, { index: 2, header: 'Giá' }] }])
  assert.equal(r.rows[0].error, true)
  assert.match(r.rows[0].cells.price.error!, /chọn cột/)
  const picked = readPaste('SL\tGiá\tGiá\n2\t100\t200', cols, undefined, { price: 2 })
  assert.deepEqual([picked.conflicts, picked.rows[0].cells.price.value, picked.rows[0].error], [[], '200', false])
})

test('ERP-10: đối chứng: hai cột Giá cùng số liệu thì không phải chọn', () => {
  const r = readPaste('SL\tGiá\tGiá\n2\t100\t100', cols)
  assert.deepEqual([r.conflicts.length, r.rows[0].cells.price.value, r.rows[0].error], [0, '100', false])
})

test('ERP-10: dòng thừa ô là lỗi của dòng, có và không có tiêu đề', () => {
  const plain = readPaste('2\t100\t200', cols)
  assert.deepEqual([plain.mapped, plain.rows[0].error, plain.rows[0].extra], [false, true, 'thừa 1 ô ngoài 2 cột'])
  assert.equal(readPaste('2\t100', cols).rows[0].error, false)
  const head = readPaste('SL\tGiá\n2\t100\t7', cols)
  assert.deepEqual([head.rows[0].error, head.rows[0].extra], [true, 'thừa 1 ô ngoài các cột tiêu đề'])
})

test('ERP-10: một cột dán không cho hai trường; tên đúng nhãn được nhận trước tên gọi khác', () => {
  const two: PasteColumn[] = [{ key: 'amount', kind: 'money', label: 'Thành tiền', aliases: ['gia'] }, { key: 'price', kind: 'money', label: 'Giá' }, { key: 'qty', kind: 'quantity', label: 'SL' }]
  const r = readPaste('SL\tGiá\n2\t100', two)
  assert.deepEqual([r.rows[0].cells.price.value, r.rows[0].cells.amount.error], ['100', 'cột "Giá" đã dùng cho trường Giá'])
})

test('ERP-10: đếm dòng trống bỏ qua', () => {
  const r = readPaste('SL\tGiá\n2\t100\n\n1\t5', cols)
  assert.deepEqual([r.total, r.blank, r.rows.length], [3, 1, 2])
})
