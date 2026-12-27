import test from 'node:test'
import assert from 'node:assert/strict'
import { REASONS, remainingBody } from './revaluation.ts'
import { roleHints } from './rolehints.ts'

test('phần còn lại sau đánh giá lại: bỏ ô trống, đọc số kiểu Việt Nam, từ chối số 0 và chữ', () => {
  assert.deepEqual(remainingBody({ a: '', b: '24', c: '1.250,5' }), { b: '24', c: '1250.5' })
  for (const bad of ['0', '-3', 'abc']) assert.equal(remainingBody({ a: bad }), null, bad)
})
test('bốn lý do đánh giá lại nêu đúng tài khoản nhận chênh lệch, vai trò có gợi ý tài khoản', () => {
  assert.deepEqual(REASONS.map(r => /412/.test(r.effect)), [true, true, false, false])
  const accounts = ['412', '711', '811'].map(code => ({ id: code, code, name: code, isPostable: true }))
  assert.deepEqual(roleHints(['ASSET_REVALUATION', 'ASSET_REVALUATION_GAIN', 'ASSET_REVALUATION_LOSS'], accounts), { ASSET_REVALUATION: '412', ASSET_REVALUATION_GAIN: '711', ASSET_REVALUATION_LOSS: '811' })
})
