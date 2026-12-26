import { test } from 'node:test'
import assert from 'node:assert/strict'
import { cardKindOf } from './allocation.ts'

test('mỗi thẻ thuộc đúng một tab; thẻ cũ chưa xác nhận loại ở tab Công cụ dụng cụ', () => {
  assert.equal(cardKindOf({ class: 'FixedAsset' }), 'FixedAsset')
  assert.equal(cardKindOf({ class: 'Tool', kind: 'Prepaid' }), 'Prepaid')
  assert.equal(cardKindOf({ class: 'Tool', kind: 'Tool' }), 'Tool')
  assert.equal(cardKindOf({ class: 'Tool', kind: null }), 'Tool')
})
