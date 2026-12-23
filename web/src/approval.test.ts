import assert from 'node:assert/strict'
import { test } from 'node:test'
import { notPreparer, setDistinctApprover, who, Who } from './approval.ts'

test('nhãn người duyệt theo quy trình của công ty', () => {
  assert.equal(who(), 'người khác')
  setDistinctApprover(false)
  assert.equal(who(), 'người có quyền'); assert.equal(Who(), 'Người có quyền'); assert.match(notPreparer(), /có thể là người lập/)
  setDistinctApprover(true)
  assert.equal(notPreparer(), 'người khác người lập')
})
