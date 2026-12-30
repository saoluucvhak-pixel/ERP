import test from 'node:test'
import assert from 'node:assert/strict'
import { priceConfirmation, type PriceWarning } from './priceWarnings.ts'

const w = (p: Partial<PriceWarning>): PriceWarning => ({ kind: 'Price', lineNo: 1, receiptNumber: 'PN1', itemCode: null, receiptValue: '500000', difference: '50000', inventoryPart: '30000', cogsPart: '20000',
  quantityInStock: '6', receiptQuantity: '10', issuedAfterDate: '0', destinations: [], ...p })

test('không có gì phải xác nhận thì không hỏi', () => assert.equal(priceConfirmation([], '2026-03-03'), null))
test('chênh giá: nêu phần vào tồn kho và giá vốn', () => {
  const c = priceConfirmation([w({})], '2026-03-03')!
  assert.match(c.title, /Giá hóa đơn khác/); assert.match(c.note, /tồn kho 30\.000 \(còn 6\/10\), giá vốn 20\.000/); assert.doesNotMatch(c.note, /chưa có hóa đơn/)
})
test('dòng phiếu nháp ngoài hóa đơn: nói rõ giá trị 0 hoặc giá tạm', () => {
  const c = priceConfirmation([w({ kind: 'UninvoicedLine', lineNo: 2, itemCode: 'PHU', receiptQuantity: '4', receiptValue: '0' }), w({ kind: 'UninvoicedLine', lineNo: 3, itemCode: 'KEO', receiptQuantity: '1', receiptValue: '7000' })], '2026-03-03')!
  assert.match(c.title, /còn dòng chưa có hóa đơn/); assert.equal(c.ok, 'Ghi sổ cả phiếu')
  assert.match(c.note, /dòng 2 \(PHU\): 4 chưa có hóa đơn, vào kho với giá trị 0/); assert.match(c.note, /dòng 3 \(KEO\).*giá tạm 7\.000/); assert.doesNotMatch(c.note, /chênh 0/)
})
test('hàng đã chuyển kho: nêu phần chênh vào từng kho', () => {
  const at = (warehouseCode: string, moved: boolean) => ({ warehouseCode, quantity: '4', amount: '15000', moved })
  assert.match(priceConfirmation([w({ warehouses: [at('KHO1', false), at('KHO2', true)] })], '2026-03-03')!.note, /kho KHO1 15\.000 \(còn 4\), kho KHO2 15\.000/)
  assert.doesNotMatch(priceConfirmation([w({ warehouses: [at('KHO1', false)] })], '2026-03-03')!.note, /hàng đã chuyển/)
})
test('hàng đã vào lệnh sản xuất: nêu số lệnh, nói rõ giá thành các lệnh không đổi', () => {
  const note = priceConfirmation([w({ destinations: [{ accountCode: '154', name: 'Chi phí SXKD dở dang', quantity: '4', orders: 'LSX-1 (đã chốt giá thành)' }] })], '2026-03-03')!.note
  assert.match(note, /154 Chi phí SXKD dở dang 4 \(lệnh sản xuất LSX-1 \(đã chốt giá thành\)\)/); assert.match(note, /giá thành các lệnh không đổi/)
  assert.doesNotMatch(priceConfirmation([w({ destinations: [{ accountCode: '632', name: 'Giá vốn', quantity: '4' }] })], '2026-03-03')!.note, /lệnh sản xuất/)
})
test('hàng đã xuất theo nơi nhận: nêu từng tài khoản và lý do vào giá vốn', () => {
  const note = priceConfirmation([w({ issuedTo: [{ accountCode: '154', amount: '15000' }, { accountCode: '632', amount: '5000', note: 'giá thành đã chốt, lệnh LSX-2' }],
    destinations: [{ accountCode: '154', name: 'Chi phí SXKD dở dang', quantity: '4', orders: 'LSX-1, LSX-2 (đã chốt giá thành)' }] })], '2026-03-03')!.note
  assert.match(note, /hàng đã xuất 20\.000 \(154 15\.000; 632 5\.000, giá thành đã chốt, lệnh LSX-2\)/); assert.doesNotMatch(note, /giá thành các lệnh không đổi/)
})
