import { test } from 'node:test'
import assert from 'node:assert/strict'
import { cardKinds, isCardKind } from './allocation.ts'

test('Ô Loại: đủ ba loại; thẻ lập từ đề nghị giữ đúng lớp của đề nghị', () => {
  assert.deepEqual(cardKinds().map(k => k.value), ['FixedAsset', 'Tool', 'Prepaid'])
  assert.deepEqual(cardKinds('FixedAsset').map(k => k.value), ['FixedAsset'])
  assert.deepEqual(cardKinds('Tool').map(k => k.value), ['Tool', 'Prepaid'])
  assert.equal(isCardKind(''), false)
})
