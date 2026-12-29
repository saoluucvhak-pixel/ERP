import { test } from 'node:test'
import assert from 'node:assert/strict'
import { BASIS_VI, accountCodes } from './contractprofitcalc.ts'

test('mã tài khoản chi phí chung tách theo dấu phẩy, chấm phẩy, khoảng trắng; bỏ ô trống', () => {
  assert.deepEqual(accountCodes(' 627, 641;642  6422 ,,'), ['627', '641', '642', '6422'])
  assert.deepEqual(accountCodes(''), [])
})

test('đủ bốn tiêu thức chia, có tên tiếng Việt', () => {
  assert.deepEqual(Object.keys(BASIS_VI), ['NetRevenue', 'Quantity', 'Cost', 'Manual'])
})
