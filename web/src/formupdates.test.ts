import test from 'node:test'
import assert from 'node:assert/strict'
import { changePart, rowUpdate, runNotice, type FormUpdate } from './formupdates.ts'

const u = (state: FormUpdate['state'], version = 1, inUse = 1): FormUpdate => ({ code: 'B09-DN-V27', name: 'Biến động vốn', state, version, status: 'Verified', inUse })
const def = (version: number, code = 'B09-DN-V27') => ({ code, version })

test('Báo mẫu cũ gắn vào đúng phiên bản mới nhất của mẫu, không gắn vào phiên bản đã bị thay', () => {
  assert.equal(rowUpdate([u('Newer', 2, 2)], def(2))?.state, 'Newer')
  assert.equal(rowUpdate([u('Newer', 2, 2)], def(1)), null)
  assert.equal(rowUpdate([u('Newer')], def(1, 'B02-DN')), null)
})

test('Màn chạy báo cáo: nhắc khi đang dùng bản cũ của phần mềm hoặc bản mới còn chờ xác minh', () => {
  assert.match(runNotice([u('Newer')], def(1)) ?? '', /có bản mới/)
  assert.match(runNotice([u('Pending', 2, 1)], def(1)) ?? '', /phiên bản 2.*chờ xác minh/)
  assert.equal(runNotice([u('Pending', 2, 1)], def(2)), null, 'đang xem chính bản mới')
  assert.equal(runNotice([u('Edited')], def(1)), null, 'mẫu công ty chủ động sửa thì không nhắc mỗi lần chạy')
  assert.equal(runNotice([], undefined), null)
})

test('Tên phần thay đổi: công thức nhiều cột kèm tên cột', () => {
  const c = { what: 'Formula', lineCode: 'V27A.3', lineName: '- Tăng khác', column: 'Cộng', before: 'a', after: 'b' } as const
  assert.equal(changePart(c), 'Công thức, cột Cộng')
  assert.equal(changePart({ ...c, column: null }), 'Công thức')
  assert.equal(changePart({ ...c, what: 'LineAdded', column: null }), 'Thêm chỉ tiêu')
})
