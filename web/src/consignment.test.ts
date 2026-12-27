import test from 'node:test'
import assert from 'node:assert/strict'
import { issuesInvoice, stepBody, type StepForm } from './consignment.ts'
import { roleHints } from './rolehints.ts'

const f: StepForm = { date: '2026-01-31', vatRate: '10', included: true, series: ' 1C26 ', no: ' 5 ', invoiceDate: '', dueDate: '', awaitIssue: true, accountId: 'A', customerId: '' }
test('mỗi việc của 01-BH chỉ gửi phần của việc đó', () => {
  assert.deepEqual(stepBody('CostOfSale', f, '10'), { step: 'CostOfSale', date: '2026-01-31', dueDate: null })
  assert.deepEqual(stepBody('Collection', f, null), { step: 'Collection', date: '2026-01-31', dueDate: null, accountId: 'A', customerId: null })
  assert.deepEqual(stepBody('Sale', f, '10'), { step: 'Sale', date: '2026-01-31', dueDate: null, vatRate: '10', vatIncluded: true, awaitIssue: true, invoiceDate: null })
  // Hóa đơn hoa hồng của đại lý là hóa đơn nhận về: luôn phải có số, không chờ phát hành.
  assert.deepEqual(stepBody('Commission', f, null), { step: 'Commission', date: '2026-01-31', dueDate: null, vatRate: null, vatIncluded: true, awaitIssue: false, invoiceSeries: '1C26', invoiceNo: '5', invoiceDate: null })
  assert.equal(issuesInvoice('Commission'), false)
})
test('gợi ý tài khoản cho ba vai trò đại lý', () => {
  const accounts = ['157', '641', '5111', '5113'].map(code => ({ id: code, code, name: code, isPostable: true }))
  assert.deepEqual(roleHints(['CONSIGNMENT_GOODS', 'CONSIGNMENT_COMMISSION', 'CONSIGNMENT_INCOME'], accounts), { CONSIGNMENT_GOODS: '157', CONSIGNMENT_COMMISSION: '641', CONSIGNMENT_INCOME: '5113' })
})
