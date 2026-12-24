import assert from 'node:assert/strict'
import { test } from 'node:test'
import { choices } from './active.ts'
import { invoiceEditLines, keptOf, orderEditLines, stockEditLines } from './draftedit.ts'
import { lineInput, sourceCandidates, type InvoiceSource } from './invoiceLines.ts'

test('sửa đơn giữ chiết khấu và diễn giải của dòng, đổi vật tư thì bỏ', () => {
  const [l] = orderEditLines([{ lineNo: 1, itemId: 'a', quantity: '1500.5', basis: 'Quantity', unitPrice: '200000', vatRate: '8.5', discountPercent: '2.5', description: 'loại 1' }])
  assert.deepEqual([l.qty, l.price, l.vat], ['1.500,5', '200.000', '8,5'])
  assert.deepEqual(keptOf(l), { discountPercent: '2.5', description: 'loại 1' })
  assert.deepEqual(keptOf({ ...l, itemId: 'b' }), { discountPercent: null, description: null })
})

test('phiếu kho: sửa giữ liên kết đơn, nhân bản thì không mang theo', () => {
  const saved = [{ lineNo: 2, itemId: 'b', quantity: '3', amount: '0', orderId: null, orderLineNo: null }, { lineNo: 1, itemId: 'a', quantity: '6', amount: '600', counterAccountId: 'x', orderId: 'o', orderLineNo: 4, description: 'ghi chú' }]
  assert.deepEqual(stockEditLines(saved).map(l => [l.itemId, l.orderLine, l.note]), [['a', 'o:4', 'ghi chú'], ['b', '', null]])
  assert.deepEqual(stockEditLines(saved, true).map(l => l.orderLine), ['', ''])
})

test('hóa đơn nháp gắn lại đúng nguồn, gửi lại đúng số; nguồn mất thì bị chặn chứ không thành dòng dịch vụ', () => {
  const stock = { stockDocumentId: 'd', stockDocumentNumber: 'PN1', postingDate: '2026-03-01', isDraft: false, lineNo: 2, itemCode: 'A', itemName: 'A', unit: 'kg', quantity: '10', invoicedQuantity: '4', remainingQuantity: '6', canSplit: true } as InvoiceSource
  const cs = sourceCandidates([stock], [])
  const saved = { lineNo: 1, stockDocumentId: 'd', stockLineNo: 2, stockQuantity: '3', basis: 'Quantity', basisQuantity: '3', unitPrice: '100000', accountId: 'inv', vatRate: '10', discountPercent: null, discountAmount: '5000', description: 'x' }
  const ls = invoiceEditLines([saved], cs)
  assert.equal(ls[0].candidate, cs[0].key)
  assert.deepEqual(lineInput(ls[0], 0, ls, cs), { unitPrice: '100000', vatRate: '10', description: 'x', discountPercent: null, discountAmount: '5000', stockDocumentId: 'd', stockLineNo: 2, stockQuantity: '3', basis: 'Quantity' })
  const lost = invoiceEditLines([saved], [])
  assert.throws(() => lineInput(lost[0], 0, lost, []), /không còn lập được/)
})

test('mục ngừng dùng chỉ còn hiện khi đang được chọn', () => {
  const list = [{ id: 'a' }, { id: 'b', isActive: false }, { id: 'c', isActive: true }]
  assert.deepEqual(choices(list).map(x => x.id), ['a', 'c'])
  assert.deepEqual(choices(list, 'b').map(x => x.id), ['a', 'b', 'c'])
})
