import { test } from 'node:test'
import assert from 'node:assert/strict'
import { BASIS_VI, accountCodes, changedSince, profitQuery } from './contractprofitcalc.ts'

test('mã tài khoản chi phí chung tách theo dấu phẩy, chấm phẩy, khoảng trắng; bỏ ô trống', () => {
  assert.deepEqual(accountCodes(' 627, 641;642  6422 ,,'), ['627', '641', '642', '6422'])
  assert.deepEqual(accountCodes(''), [])
})

test('đủ bốn tiêu thức chia, có tên tiếng Việt', () => {
  assert.deepEqual(Object.keys(BASIS_VI), ['NetRevenue', 'Quantity', 'Cost', 'Manual'])
})

test('R14 P1 lãi lỗ hợp đồng: đổi từ ngày, tiêu thức, tài khoản hay trọng số thì kết quả đang hiện không còn khớp bộ lọc', () => {
  const v = { from: '2027-01-01', to: '2027-01-31', accounts: '627, 641', basis: 'NetRevenue' as const }
  const shown = profitQuery(v, {})
  assert.deepEqual(changedSince(shown, profitQuery({ ...v, accounts: '641 627' }, {})), [], 'cùng tài khoản, khác thứ tự')
  assert.deepEqual(changedSince(shown, profitQuery({ ...v, from: '2025-01-01', basis: 'Manual' }, {})), ['từ ngày', 'tiêu thức chia'])
  const manual = profitQuery({ ...v, basis: 'Manual' }, { a: '2', b: ' ' })
  assert.deepEqual(manual.manualWeights, { a: '2' })
  assert.deepEqual(changedSince(manual, profitQuery({ ...v, basis: 'Manual' }, { a: '3' })), ['trọng số'])
  assert.deepEqual(changedSince(manual, profitQuery({ ...v, basis: 'Manual' }, { a: ' 2 ', b: '' })), [])
  assert.deepEqual(changedSince(shown, profitQuery({ ...v, accounts: '627' }, {})), ['tài khoản chi phí chung'])
})
