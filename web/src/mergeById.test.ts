import test from 'node:test'
import assert from 'node:assert/strict'
import { mergeById } from './mergeById.ts'

test('nối trang: có dòng mới chen vào đầu danh sách giữa hai lần tải thì không lặp, dòng trùng lấy bản mới', () => {
  const p1 = [{ id: '3', s: 'cũ' }, { id: '2', s: 'cũ' }], p2 = [{ id: '2', s: 'mới' }, { id: '1', s: 'mới' }]
  assert.deepEqual(mergeById(p1, p2), [{ id: '3', s: 'cũ' }, { id: '2', s: 'mới' }, { id: '1', s: 'mới' }])
})
