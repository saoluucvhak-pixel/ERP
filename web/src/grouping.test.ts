import test from 'node:test'
import assert from 'node:assert/strict'
import { AMBIGUOUS_MARK, editGrouped, qtyOnBlur } from './money.ts'

test('Rời ô số lượng thì tách hàng nghìn, không đổi giá trị', () => {
  assert.equal(qtyOnBlur('1000000000'), '1.000.000.000')
  assert.equal(qtyOnBlur('1234,5'), '1.234,5')
  assert.equal(qtyOnBlur('1234.5'), '1.234,5')
  assert.equal(qtyOnBlur('25400,123456'), '25.400,123456', 'tỷ giá có tới sáu số lẻ')
  assert.equal(qtyOnBlur('-1500'), '-1.500', 'ô tăng, giảm nhận số âm')
  assert.equal(qtyOnBlur('1.000.000'), '1.000.000')
  for (const keep of ['', '12.34.5', '10%', 'abc', `1.500${AMBIGUOUS_MARK}`]) assert.equal(qtyOnBlur(keep), keep, keep)
})

test('Sửa số đã tách nhóm: bỏ dấu chấm cũ để không thành số sai nhóm hoặc bị hỏi lại', () => {
  assert.equal(editGrouped('1.500', '1.5007', 'insertText', '7'), '15007')
  assert.equal(editGrouped('1.500', '2.500', 'insertText', '2'), '2500')
  assert.equal(editGrouped('1.234.567', '1.234.56', 'deleteContentBackward', null), '123456')
  assert.equal(editGrouped('1.234,5', '1.234,56', 'insertText', '6'), '1234,56')
  assert.equal(editGrouped('-1.500', '-1.5000', 'insertText', '0'), '-15000')
})

test('Người dùng tự gõ dấu chấm, dán, hoặc số chưa tách nhóm thì giữ nguyên chữ để còn hỏi cách hiểu', () => {
  assert.equal(editGrouped('1.500', '1.500.', 'insertText', '.'), '1.500.')
  assert.equal(editGrouped('2.000', '1.500', 'insertFromPaste', null), '1.500')
  assert.equal(editGrouped('1.50', '1.500', 'insertText', '0'), '1.500')
  assert.equal(editGrouped('0.500', '0.5001', 'insertText', '1'), '0.5001')
})
