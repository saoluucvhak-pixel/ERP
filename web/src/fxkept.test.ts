import test from 'node:test'
import assert from 'node:assert/strict'
import { exclusionsOf } from './fxkept.ts'

test('Phần giữ nguyên: gửi đủ lựa chọn, ô trống hoặc gõ sai thì báo lỗi chứ không thành 0', () => {
  assert.deepEqual(exclusionsOf({ a: { reason: ' QĐ 01 ', amount: '4.000' } }), [{ lineId: 'a', reason: 'QĐ 01', foreignAmount: '4000', change: false, allocation: null, keptBook: null }])
  assert.equal(exclusionsOf({ a: { reason: 'x', amount: '0', change: true } })[0].foreignAmount, '0')
  assert.equal(exclusionsOf({ a: { reason: 'x', allocation: 'Proportional' } })[0].allocation, 'Proportional')
  assert.equal(exclusionsOf({ a: { reason: 'x', amount: '4.000', change: true, keptBook: '100.000.000' } })[0].keptBook, '100000000')
  assert.throws(() => exclusionsOf({ a: { reason: 'x', amount: '', change: true } }), /nhập 0/)
  assert.throws(() => exclusionsOf({ a: { reason: 'x', amount: '4,x' } }), /Nhập số nguyên tệ/)
  assert.throws(() => exclusionsOf({ a: { reason: 'x', amount: '4.000', change: true, keptBook: '' } }), /giá trị ghi sổ gốc/)
})
