import { test } from 'node:test'
import assert from 'node:assert/strict'
import { DEP_STATUS_VI, dependencyRows, type DependencyBoard } from './perioddeps.ts'

test('dòng xuất Excel của bảng phụ thuộc giữ thứ tự, trạng thái tiếng Việt và lý do chạy lại', () => {
  const board: DependencyBoard = { periodId: 'p', periodNo: 3, from: '2026-03-01', to: '2026-03-31', periodStatus: 'Open', steps: [
    { order: 2, code: 'DEPRECIATION', title: 'Khấu hao', status: 'Stale', amount: '2000000', voucherNumber: 'KH0001', voucherId: 'v', ranAt: null, ranBy: null, changedAfter: 1, changedExample: 'PC0005', dependsOn: [], rerunBecause: [], detail: 'Tăng nguyên giá sau lần chạy', screen: 'depreciation', permission: 'voucher.post', canAct: true },
    { order: 5, code: 'OVERHEAD', title: 'Chia chi phí chung', status: 'Rerun', amount: null, voucherNumber: null, voucherId: null, ranAt: null, ranBy: null, changedAfter: 0, changedExample: null, dependsOn: ['Khấu hao'], rerunBecause: ['Khấu hao'], detail: '', screen: 'production', permission: 'voucher.create', canAct: false },
  ] }
  const rows = dependencyRows(board)
  assert.deepEqual(rows.map(r => [r[0], r[2], r[3], r[7], r[8]]), [['2', DEP_STATUS_VI.Stale, '2000000', '1', ''], ['5', 'Phải chạy lại', null, '', 'Khấu hao']])
})
