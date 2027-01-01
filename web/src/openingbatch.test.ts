import assert from 'node:assert/strict'
import test from 'node:test'
import { batchBody, emptyForm, formProblem, parseTotals } from './openingbatch.ts'

test('ERP-23: tổng kiểm soát dán từ Excel: tab hoặc chấm phẩy, bỏ dòng tiêu đề, số có phân cách nghìn', () => {
  const r = parseTotals('Mã TK\tDư Nợ\tDư Có\ncash\t10.000.000\t\nEQUITY;;10000000\n\nINV\tabc\t0')
  assert.deepEqual(r.rows, [{ accountCode: 'CASH', debit: '10000000', credit: '0' }, { accountCode: 'EQUITY', debit: '0', credit: '10000000' }])
  assert.deepEqual(r.errors, ['Dòng 5: số tiền của TK INV không đọc được.'])
})

test('ERP-23: đợt có tồn kho phải có TK trung gian và kho; xác nhận không có số đầu kỳ phải có lý do', () => {
  const f = { ...emptyForm('2026-01-01'), code: 'B1', sourceSystem: 'Phần mềm cũ', modules: ['GL', 'STOCK'] }
  assert.match(formProblem(f) ?? '', /TK trung gian/)
  assert.equal(formProblem({ ...f, clearingAccountCode: 'OPEN', warehouseCodes: ['K1'] }), null)
  assert.match(formProblem({ ...f, noOpening: true, noOpeningReason: '' }) ?? '', /lý do/)
})

test('ERP-23: gửi đợt không có số đầu kỳ thì bỏ tổng kiểm soát, kho; bỏ phân hệ tồn kho thì bỏ TK trung gian', () => {
  const f = { ...emptyForm('2026-01-01'), code: ' b1 ', sourceSystem: 'X', modules: ['GL'], clearingAccountCode: 'OPEN', warehouseCodes: ['K1'], totals: [{ accountCode: 'cash', debit: '5', credit: '' }, { accountCode: ' ', debit: '', credit: '' }] }
  const body = batchBody(f)
  assert.equal(body.clearingAccountCode, null)
  assert.deepEqual(body.warehouseCodes, [])
  assert.deepEqual(body.totals, [{ accountCode: 'CASH', debit: '5', credit: '0' }])
  const none = batchBody({ ...f, noOpening: true, noOpeningReason: ' Công ty mới ' })
  assert.deepEqual([none.modules, none.totals, none.noOpeningReason], [[], [], 'Công ty mới'])
})
