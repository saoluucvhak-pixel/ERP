import test from 'node:test'
import assert from 'node:assert/strict'
import { checkLinks, confirmationsOf } from './closecheck.ts'

const p = { id: 'P3', startDate: '2026-03-01', endDate: '2026-03-31' }
test('Mở từ bảng kiểm mang theo đúng kỳ và trạng thái đã đếm', () => {
  assert.deepEqual(checkLinks('VOUCHERS_PENDING', 'vouchers', p), [{ label: 'Mở', screen: 'vouchers', kind: undefined, intent: { list: { status: 'Submitted,Approved', from: '2026-03-01', to: '2026-03-31' } } }])
  assert.deepEqual(checkLinks('STOCK_DRAFT', 'stock', p)[0].intent, { stockTab: 'docs', list: { status: 'Draft', from: '2026-03-01', to: '2026-03-31' } })
  assert.equal(checkLinks('COSTING_PENDING', 'stock', p)[0].intent?.periodId, 'P3')
  assert.equal(checkLinks('BANK_UNMATCHED', 'bank', p)[0].intent?.list?.to, '2026-03-31')
})
test('Hóa đơn nháp đếm chung hai chiều nên có nút riêng cho bán và mua', () => {
  assert.equal(checkLinks('ADVANCE_OVERDUE', 'advances', p)[0].intent?.list?.status, 'overdue')
  assert.deepEqual(checkLinks('INVOICE_DRAFT', 'trade', p).map(l => [l.kind, l.intent?.list?.status]), [['Sales', 'Draft'], ['Purchase', 'Draft']])
})
test('Bảng hàng đại lý ghi một vế mở đúng tab 01-BH ở phân hệ bán', () => assert.deepEqual(checkLinks('CONSIGNMENT_HALF', 'forms', p).map(l => [l.kind, l.intent?.tab]), [['Sales', '01-BH']]))
test('Mục lạ vẫn mở được màn mà máy chủ chỉ định', () => assert.deepEqual(checkLinks('MOI', 'einvoice', p)[0].screen, 'einvoice'))
test('Khóa sổ: chỉ mục cần xác nhận đòi lý do, khoảng trắng không tính là lý do', () => {
  const items = [{ code: 'A', severity: 'Confirm' }, { code: 'B', severity: 'Confirm' }, { code: 'C', severity: 'Blocking' }, { code: 'D', severity: 'CarryOver' }]
  assert.deepEqual(confirmationsOf(items, { A: ' đã xem ', B: '  ', C: 'x' }), { ready: [{ code: 'A', reason: 'đã xem' }], missing: ['B'] })
})
test('Chuyển lãi, lỗ năm trước làm ngay ở khung trên cùng màn, không có nút mở lại chính màn này', () => assert.deepEqual(checkLinks('YEAR_RESULT', 'periods', p), []))
