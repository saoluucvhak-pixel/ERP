import assert from 'node:assert/strict'
import test from 'node:test'
import { ticketFromHash } from './ticket.ts'

test('vé mở trực tiếp chỉ nhận đúng dạng #direct=<vé>', () => {
  assert.equal(ticketFromHash('#direct=1766480000.abc_-9.XyZ'), '1766480000.abc_-9.XyZ')
  assert.equal(ticketFromHash('#direct='), null)
  assert.equal(ticketFromHash('#/m?direct=1'), null)
  assert.equal(ticketFromHash('#direct=a<b>'), null)
  assert.equal(ticketFromHash('#direct=' + 'a'.repeat(201)), null)
})
