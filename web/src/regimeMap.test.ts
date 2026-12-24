import { test } from 'node:test'
import assert from 'node:assert/strict'
import { editOf, fromInput, mapErrors, needsReview, splitLeft, toMap, type ProposalRow } from './regimeMap.ts'

const row = (sourceCode: string, targetCode: string | null, balance = '0'): ProposalRow => ({ sourceCode, sourceName: `TK ${sourceCode}`, targetCode, targetName: null, used: true, balance, note: null, review: false })

test('gửi mã đích viết hoa, ô trống là ngừng dùng', () => {
  const rows = [editOf(row('2112', '212')), editOf(row('611', null))]
  rows[0].targetCode = ' 212a '
  assert.deepEqual(toMap(rows), [{ sourceCode: '2112', targetCode: '212A', splits: null }, { sourceCode: '611', targetCode: null, splits: null }])
})

test('chỉ hiện sẵn dòng cần xem, đã đổi hoặc đã tách', () => {
  const same = editOf(row('1121', '1121')), renamed = editOf(row('2112', '212')), flagged = editOf({ ...row('155', '155'), review: true }), split = editOf(row('4111', '4111', '-10'))
  split.splits = [{ targetCode: '41112', amount: '-4', partnerCode: '' }]
  assert.deepEqual([same, renamed, flagged, split].map(needsReview), [false, true, true, true])
})

test('phần chưa tách còn ở mã đích, tính đúng cho cả số dư Có', () => {
  const e = editOf(row('4111', '41111', '-1000'))
  e.splits = [{ targetCode: '41112', amount: '-400', partnerCode: '' }]
  assert.equal(splitLeft(e), '-600')
  assert.deepEqual(toMap([e])[0].splits, [{ targetCode: '41112', amount: '-400', partnerCode: null }])
})

test('nêu đúng dòng thiếu mã đích khi còn số dư và số tách sai', () => {
  const a = editOf(row('811', null, '5')), b = editOf(row('4111', '41111', '-1000')), c = editOf(row('611', null))
  b.splits = [{ targetCode: '', amount: 'abc', partnerCode: '' }]
  assert.deepEqual(mapErrors([a, b, c]).map(e => e.sourceCode), ['811', '4111', '4111'])
  assert.equal(splitLeft(b), null)
})

test('mở lại hồ sơ nháp giữ mã đích và phần tách đã lưu', () => {
  const rows = fromInput([row('4111', '41111', '-1000'), row('111', '111')], [{ sourceCode: '4111', targetCode: '41118', splits: [{ targetCode: '41112', amount: '-400', partnerCode: 'KH1' }] }])
  assert.equal(rows[0].targetCode, '41118')
  assert.deepEqual(rows[0].splits, [{ targetCode: '41112', amount: '-400', partnerCode: 'KH1' }])
  assert.equal(rows[1].targetCode, '111')   // tài khoản mở thêm sau khi lưu nháp: lấy theo gợi ý
})
