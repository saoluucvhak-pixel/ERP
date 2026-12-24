import assert from 'node:assert/strict'
import { test } from 'node:test'
import { overdueTotals } from './overdue.ts'

test('thông báo nợ: cộng riêng từng loại tiền, thuế của hóa đơn ngoại tệ cộng vào tiền hạch toán', () => {
  assert.deepEqual(overdueTotals([
    { open: '500', currency: null, openForeign: null, openFunctionalPart: '0' },
    { open: '26080', currency: 'USD', openForeign: '1000.5', openFunctionalPart: '80' },
    { open: '26000', currency: 'USD', openForeign: '1000', openFunctionalPart: '0' },
    { open: '90', currency: 'EUR', openForeign: '0', openFunctionalPart: '90' },
  ]), { functional: '670', foreign: [{ currency: 'USD', amount: '2000.5' }] })
})
