import assert from 'node:assert/strict'
import { test } from 'node:test'
import { groupSecret } from './totp.ts'

test('khóa xác thực chia nhóm 4 ký tự, không thừa dấu cách ở cuối', () => {
  assert.equal(groupSecret('ABCDEFGHIJ'), 'ABCD EFGH IJ')
  assert.equal(groupSecret('ABCDEFGH'), 'ABCD EFGH')
})
