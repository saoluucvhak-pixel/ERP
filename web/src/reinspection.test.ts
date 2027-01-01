import { test } from 'node:test'
import assert from 'node:assert/strict'
import { reinspectionStatusLabel, rejectedLines } from './reinspection.ts'

test('hậu kiểm: chỉ dòng có lượng đạt giảm mới là phần không đạt thêm', () => {
  const lines = [
    { stockLineNo: 1, originalAcceptedQty: '100', acceptedQty: '80' },
    { stockLineNo: 2, originalAcceptedQty: '50', acceptedQty: '50' },
    { stockLineNo: 3, originalAcceptedQty: '10', acceptedQty: '12.5' },
    { stockLineNo: 4, originalAcceptedQty: 7.25, acceptedQty: 0 },
  ]
  const bad = rejectedLines(lines)
  assert.deepEqual(bad.map(b => [b.line.stockLineNo, b.less]), [[1, '20'], [4, '7.25']])
})

test('hậu kiểm: trạng thái bằng lời', () => {
  assert.equal(reinspectionStatusLabel('Pending'), 'Chờ duyệt')
  assert.equal(reinspectionStatusLabel('Approved'), 'Đã duyệt')
  assert.equal(reinspectionStatusLabel('Cancelled'), 'Đã hủy')
})
