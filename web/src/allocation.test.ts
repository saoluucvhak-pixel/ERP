import assert from 'node:assert/strict'
import { test } from 'node:test'
import { changeBody } from './allocation.ts'

test('Sửa thẻ đã ghi tăng: bắt buộc lý do, thay đổi thực tế bắt buộc ngày, sửa nhầm được bỏ trống ngày', () => {
  assert.throws(() => changeBody({ correction: false, effectiveFrom: '2026-02-01', reason: ' ' }), /lý do/)
  assert.throws(() => changeBody({ correction: false, effectiveFrom: '', reason: 'x' }), /ngày hiệu lực/)
  assert.deepEqual(changeBody({ correction: true, effectiveFrom: '', reason: ' Nhập thiếu ' }), { correction: true, effectiveFrom: null, reason: 'Nhập thiếu' })
})
