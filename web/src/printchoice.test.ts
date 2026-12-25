import { test } from 'node:test'
import assert from 'node:assert/strict'
import { choiceOf, FONT_SIZES, mergeChoice } from './printchoice.ts'
import { STANDARD } from './printlayout.ts'

test('tùy chọn riêng chỉ đè ô đã chọn, phần còn lại theo mẫu công ty', () => {
  const company = { ...STANDARD, footer: 'Lưu kế toán', copies: 2, logoId: 'x' }
  assert.deepEqual(mergeChoice(company, choiceOf({ paper: 'A5' })), { ...company, paper: 'A5' })
  assert.deepEqual(mergeChoice(company, choiceOf({})), company)
})

test('cỡ chữ máy chủ trả về khớp danh sách chọn', () => {
  assert.equal(choiceOf({ fontSize: '11.0' }).fontSize, '11')
  assert.ok(FONT_SIZES.includes(choiceOf({ fontSize: '9.50' }).fontSize!))
})
