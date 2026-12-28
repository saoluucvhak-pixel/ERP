import { test } from 'node:test'
import assert from 'node:assert/strict'
import { pickOrderLine, setQuantity, type Deliverable, type StockLineDraft } from './stockLines.ts'

const blank = (): StockLineDraft => ({ itemId: '', quantity: '', amount: '', counterAccountId: '', orderLine: '' })
const d = (over: Partial<Deliverable>): Deliverable => ({
  orderId: 'o1', orderNumber: 'DHM2026-000001', orderLineNo: 1, partnerId: 'p1', itemId: 'i1', itemCode: 'DAM', itemName: 'Dăm', unit: 'tấn',
  ordered: '3', posted: '0', draft: '0', outstanding: '3', limit: '3', basis: 'Quantity', unitPrice: '333333.5', discountPercent: '10', currency: null, ...over,
})

test('số tạm tính của phiếu nhập làm tròn như hóa đơn: tròn tiền hàng, tròn chiết khấu rồi lấy hiệu (lỗi 14)', () => {
  // 3 × 333.333,5 = 1.000.000,5 → 1.000.001; chiết khấu 10% = 100.000,1 → 100.000; còn 900.001. Một phép nhân cả dòng ra 900.000,45 → 900.000, lệch hóa đơn 1 đồng.
  assert.equal(pickOrderLine(blank(), d({}), 'Receipt', 'GRNI').amount, '900.001')
  // 9.005 chiết khấu 10%: hóa đơn 9.005 − 901 = 8.104, cách cũ 8.104,5 → 8.105.
  const line = pickOrderLine(blank(), d({ unitPrice: '9005', outstanding: '1', limit: '1' }), 'Receipt', 'GRNI')
  assert.equal(line.amount, '8.104')
  assert.equal(setQuantity(line, '2', d({ unitPrice: '9005' }), 'Receipt').amount, '16.209')   // 18.010 − 1.801
})

test('không tạm tính cho phiếu xuất, đơn ngoại tệ hoặc giá theo BDMT', () => {
  assert.equal(pickOrderLine(blank(), d({}), 'Issue', 'COGS').amount, '')
  assert.equal(pickOrderLine(blank(), d({ currency: 'USD' }), 'Receipt', 'GRNI').amount, '')
  assert.equal(pickOrderLine(blank(), d({ basis: 'Bdmt' }), 'Receipt', 'GRNI').amount, '')
})
