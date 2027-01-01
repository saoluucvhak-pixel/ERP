import { test } from 'node:test'
import assert from 'node:assert/strict'
import { requestLines } from './purchaserequestlines.ts'

const line = (p: Partial<{ itemId: string; qty: string; price: string; partnerId: string; note: string }>) => ({ itemId: '', qty: '', price: '', partnerId: '', note: '', ...p })

test('R14 P1 đề nghị mua: dòng hai thiếu mã nhưng có lượng 15, giá 200, ghi chú thì chặn, không lặng lẽ gửi một dòng', () => {
  const r = requestLines([line({ itemId: 'A', qty: '10', price: '100' }), line({ qty: '15', price: '200', note: 'Missing item' })])
  assert.deepEqual(r.lines, [])
  assert.deepEqual(r.problems.map(p => [p.row, p.field]), [[2, 'item']])
  assert.match(r.problems[0].message, /Dòng 2: chưa chọn vật tư \(dòng đã có số lượng 15, đơn giá 200, ghi chú\)/)
})

test('R14 đề nghị mua: chỉ bỏ dòng trống hoàn toàn (kể cả chỉ có khoảng trắng)', () => {
  const r = requestLines([line({ itemId: 'A', qty: '10', price: '100' }), line({}), line({ qty: '  ', note: ' ' })])
  assert.deepEqual(r.problems, [])
  assert.deepEqual(r.lines, [{ itemId: 'A', quantity: '10', estimatedPrice: '100', suggestedPartnerId: null, note: null }])
})

test('R14 đề nghị mua: dòng chỉ chọn nhà cung cấp gợi ý cũng là dòng có dữ liệu', () => {
  assert.deepEqual(requestLines([line({ partnerId: 'NCC' })]).problems.map(p => p.field), ['item', 'qty'])
})

test('R14 đề nghị mua: lỗi số lượng, đơn giá chỉ đúng ô', () => {
  const r = requestLines([line({ itemId: 'A', qty: 'abc', price: '1x' }), line({ itemId: 'B', price: '5' })])
  assert.deepEqual(r.problems.map(p => [p.row, p.field]), [[1, 'qty'], [1, 'price'], [2, 'qty']])
})
