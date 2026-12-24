import { test } from 'node:test'
import assert from 'node:assert/strict'
import { similarNote } from './similar.ts'

test('cảnh báo nêu đủ mã, tên, lý do và mục ngừng dùng', () => {
  const note = similarNote([
    { id: '1', code: 'DH', name: 'Đại Hiệp', isActive: true, reason: 'SameName' },
    { id: '2', code: 'DH2', name: 'Đại Hiệpp', isActive: false, reason: 'CloseName' },
    { id: '3', code: 'X', name: 'Khác', isActive: true, reason: 'SameTaxCode' }])
  assert.ok(note.includes('DH – Đại Hiệp (trùng tên); DH2 – Đại Hiệpp (tên gần giống, ngừng dùng); X – Khác (trùng mã số thuế).'), note)
})
