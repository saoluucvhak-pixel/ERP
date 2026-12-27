import test from 'node:test'
import assert from 'node:assert/strict'
import { advanceQuestion, advancesParam, type InvoiceAdvance } from './invoiceAdvances.ts'
import { askErrors } from './ask.ts'

const a = (p: Partial<InvoiceAdvance>): InvoiceAdvance => ({ lineId: 'x', voucherNumber: 'BC1', postingDate: '2026-03-01', description: null, currency: 'USD', openForeign: '1500.5', openAmount: '37512500', suggested: '1000', ...p })

test('không có khoản ứng trước thì không hỏi', () => assert.equal(advanceQuestion([]), null))
test('điền sẵn số đề nghị, khoản không đề nghị để trống', () => {
  const q = advanceQuestion([a({}), a({ lineId: 'y', suggested: '0' })])!
  assert.deepEqual(q.fields!.map(f => f.initial), ['1.000', ''])
  assert.match(q.fields![0].label, /BC1 ngày 01\/03\/2026: còn 1\.500,5 USD \(37\.512\.500\)/)
})
test('không nhận số vượt phần còn mở hoặc số gõ sai', () => {
  const { fields } = advanceQuestion([a({})])!
  assert.deepEqual(askErrors(fields!, { x: '1.500,5' }), {})
  assert.deepEqual(askErrors(fields!, { x: '' }), {})
  assert.match(askErrors(fields!, { x: '1.500,6' }).x, /Không quá 1\.500,5 USD/)
  assert.match(askErrors(fields!, { x: '1,2,3' }).x, /không hợp lệ/)
})
test('gửi số thập phân chuẩn, bỏ ô trống và số 0', () => {
  assert.equal(advancesParam({ x: '1.000,25', y: '', z: '0', t: '500' }), 'x:1000.25,t:500')
  assert.equal(advancesParam({ x: '' }), '')
})
