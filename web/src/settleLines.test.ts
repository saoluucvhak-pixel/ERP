import test from 'node:test'
import assert from 'node:assert/strict'
import { addOpenItems, pickItem, settleProblem, unlinkAll, type SettleLine } from './settleLines.ts'

const line = (p: Partial<SettleLine> = {}): SettleLine => ({ amount: '', settle: '', ...p })
const a = { journalLineId: 'a', open: '10000000', voucherNumber: 'HDB-1' }, b = { journalLineId: 'b', open: '3000000', voucherNumber: 'HDB-2' }

test('chọn khoản: điền số còn lại; đổi khoản thì số tự điền đổi theo', () => {
  const l = pickItem(line(), a)
  assert.deepEqual([l.settle, l.amount], ['a', '10.000.000'])
  assert.equal(pickItem(l, b).amount, '3.000.000')
  assert.deepEqual([pickItem(l, undefined).settle, pickItem(l, undefined).amount], ['', ''])
})
test('số thu từng phần người dùng tự nhập được giữ khi còn hợp lệ với khoản mới', () => {
  const l = { ...pickItem(line(), a), amount: '4.000.000' }
  assert.equal(pickItem(l, { ...b, open: '5000000' }).amount, '4.000.000')
  assert.equal(pickItem(l, b).amount, '3.000.000')   // 4 triệu vượt khoản mới 3 triệu
  assert.equal(pickItem(l, undefined).amount, '4.000.000')
})
test('đổi đối tượng / nghiệp vụ: bỏ liên kết và số tự điền, giữ số tự nhập', () => {
  assert.deepEqual(unlinkAll([pickItem(line(), a), { ...pickItem(line(), a), amount: '4.000.000' }]).map(l => [l.settle, l.amount]), [['', ''], ['', '4.000.000']])
})
test('không gửi được khi khoản không còn trong danh sách hiện hành, chưa tải xong, hoặc tổng nhiều dòng vượt khoản', () => {
  const l = pickItem(line(), a)
  assert.equal(settleProblem([l], [a, b], true), null)
  assert.match(settleProblem([l], [b], true)!, /không còn mở/)
  assert.match(settleProblem([l], [a], false)!, /đang tải/)
  assert.equal(settleProblem([line({ amount: '5' })], [], false), null)   // ứng trước, không gắn khoản nào
  assert.match(settleProblem([{ ...l, amount: '6.000.000' }, { ...l, amount: '4.000.001' }], [a], true)!, /HDB-1.*còn 10\.000\.000/)
})
test('thêm nhiều khoản: bỏ dòng trống, không lặp khoản đã có', () => {
  const r = addOpenItems([line(), pickItem(line(), a)], [a, b], x => ({ ...line(), ...x }))
  assert.deepEqual(r.map(l => l.settle), ['a', 'b'])
})
