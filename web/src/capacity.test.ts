import assert from 'node:assert/strict'
import { test } from 'node:test'
import { readCapacity } from './capacity.ts'

test('công suất: mặc định 100% thì không tách; dưới 100% gửi đúng một cách khai', () => {
  assert.equal(readCapacity('percent', '100', ''), null)
  assert.equal(readCapacity('percent', '', ''), null)
  assert.deepEqual(readCapacity('percent', '62,5', '20.000.000'), { fixedOverhead: '20000000', capacityPercent: '62.5', normalOutput: null })
  assert.deepEqual(readCapacity('output', '1600', '20.000.000'), { fixedOverhead: '20000000', capacityPercent: null, normalOutput: '1600' })
})

test('công suất: gõ sai hoặc bỏ trống sản lượng bình thường thì báo lỗi', () => {
  assert.throws(() => readCapacity('percent', 'abc', ''), /Công suất/)
  assert.throws(() => readCapacity('percent', '60', '1,2,3'), /cố định/)
  assert.throws(() => readCapacity('output', '', '100'), /sản lượng/)
  assert.deepEqual(readCapacity('percent', '60', ''), { fixedOverhead: '0', capacityPercent: '60', normalOutput: null })   // máy chủ từ chối: thiếu chi phí cố định
})
