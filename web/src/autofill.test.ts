import test from 'node:test'
import assert from 'node:assert/strict'
import { fill, unfill } from './autofill.ts'
import { applyTerm, addTerms, unlinkContract, contractProblem, type OrderLineDraft } from './orderLines.ts'
import { addDeliverables, changeItem, dropOrderLinks, holdQuantity, orderProblem, pickOrderLine, setQuantity, type Deliverable, type StockLineDraft } from './stockLines.ts'
import { mulMoney } from './money.ts'

test('fill chỉ ghi vào ô trống hoặc ô do nguồn trước điền; unfill chỉ xóa phần tự điền', () => {
  const a = fill({ price: '', vat: '5' } as { price: string; vat: string; auto?: Partial<Record<'price' | 'vat', string>> }, { price: '100', vat: '8' })
  assert.deepEqual([a.price, a.vat], ['100', '5'])          // 5% do người dùng nhập, giữ nguyên
  assert.equal(fill(a, { price: '200' }).price, '200')       // đổi nguồn: giá cũ là tự điền nên đổi theo
  assert.deepEqual([unfill(a).price, unfill(a).vat], ['', '5'])
  assert.equal(unfill({ ...a, price: '120' }).price, '120')
})
test('mulMoney nhân chính xác bằng số nguyên lớn, làm tròn nửa lên', () => {
  assert.equal(mulMoney(['12.5', '900000'], 0), '11250000')
  assert.equal(mulMoney(['0.3333', '3'], 0), '1')
  assert.equal(mulMoney(['99999999999.9999', '99999999.99'], 2), '9999999998999990000')
  assert.equal(mulMoney(['x', '1'], 0), null)
})

const blank = (): OrderLineDraft => ({ itemId: '', qty: '', basis: 'Bdmt', price: '', vat: '' })
const t1 = { itemId: 'i1', itemCode: 'A', itemName: 'Hàng A', unit: 'kg', netPrice: '98000', taxRate: '8', remainingQty: '80' }
const t2 = { itemId: 'i2', itemCode: 'B', itemName: 'Hàng B', unit: 'kg', netPrice: '50000', taxRate: '0', remainingQty: '10' }
test('hợp đồng: chọn hàng thì điền giá sau chiết khấu và thuế; thuế 0 của hợp đồng không phân biệt được với không khai nên để người lập nhập', () => {
  const l = applyTerm(blank(), 'i1', [t1, t2])
  assert.deepEqual([l.itemId, l.price, l.vat], ['i1', '98.000', '8'])
  assert.deepEqual([applyTerm(l, 'i2', [t1, t2]).price, applyTerm(l, 'i2', [t1, t2]).vat], ['50.000', ''])
  assert.deepEqual(applyTerm({ ...l, price: '97.000' }, 'i2', [t1, t2]).price, '97.000')
})
test('bỏ liên kết hợp đồng hoặc đổi sang hợp đồng khác: giá và thuế của hợp đồng cũ không ở lại', () => {
  const l = applyTerm(blank(), 'i1', [t1])
  assert.deepEqual(unlinkContract([l]).map(x => [x.itemId, x.price, x.vat]), [['i1', '', '']])
})
test('thêm các dòng cam kết còn lại: điền lượng còn được đặt, không lặp hàng đã có, bỏ dòng hết lượng', () => {
  const r = addTerms([blank()], [t1, t2, { ...t2, itemId: 'i3', remainingQty: '0' }], blank)
  assert.deepEqual(r.map(x => [x.itemId, x.qty]), [['i1', '80'], ['i2', '10']])
  assert.equal(addTerms(r, [t1], blank).length, 2)
})
test('đặt vượt lượng còn lại (cộng mọi dòng cùng hàng) hoặc hàng ngoài hợp đồng thì báo trước khi gửi', () => {
  const l = (itemId: string, qty: string) => ({ ...blank(), itemId, qty })
  assert.equal(contractProblem([l('i1', '80')], [t1]), null)
  assert.match(contractProblem([l('i1', '50'), l('i1', '31')], [t1])!, /A.*81.*còn 80/)
  assert.match(contractProblem([l('zz', '1')], [t1])!, /không có trong hợp đồng/)
})

const d1: Deliverable = { orderId: 'o1', orderNumber: 'DMH-1', orderLineNo: 1, partnerId: 'p1', itemId: 'i1', itemCode: 'A', itemName: 'Hàng A', unit: 'kg', ordered: '80', posted: '30', draft: '0', outstanding: '50', limit: '54', basis: 'Quantity', unitPrice: '1000', discountPercent: '10', currency: null }
const sb = (): StockLineDraft => ({ itemId: '', quantity: '', amount: '', counterAccountId: '', orderLine: '' })
test('phiếu nhập theo đơn: điền vật tư, lượng còn nhận, tài khoản và giá trị tạm tính; sửa lượng thì giá trị tạm tính đổi theo', () => {
  const l = pickOrderLine(sb(), d1, 'Receipt', 'grni')
  assert.deepEqual([l.orderLine, l.itemId, l.quantity, l.counterAccountId, l.amount], ['o1:1', 'i1', '50', 'grni', '45.000'])
  assert.equal(setQuantity(l, '20', d1, 'Receipt').amount, '18.000')
  assert.equal(setQuantity({ ...l, amount: '44.000' }, '20', d1, 'Receipt').amount, '44.000')
  assert.equal(pickOrderLine(sb(), d1, 'Issue', 'cogs').amount, '')
  assert.equal(pickOrderLine(sb(), { ...d1, currency: 'USD' }, 'Receipt', '').amount, '')
  assert.equal(pickOrderLine(sb(), { ...d1, basis: 'Bdmt' }, 'Receipt', '').amount, '')
})
test('đổi vật tư, loại phiếu hoặc đối tượng: liên kết đơn và số tự điền không ở lại', () => {
  const l = pickOrderLine(sb(), d1, 'Receipt', 'grni')
  assert.deepEqual([changeItem(l, 'i2', [d1]).orderLine, changeItem(l, 'i2', [d1]).quantity], ['', ''])
  assert.equal(changeItem(l, 'i1', [d1]).orderLine, 'o1:1')
  assert.deepEqual(dropOrderLinks([l, { ...sb(), itemId: 'x', quantity: '3' }]).map(x => [x.orderLine, x.itemId, x.quantity]), [['', 'i1', ''], ['', 'x', '3']])
})
test('không gửi được khi liên kết không còn hiệu lực, chưa tải xong, hoặc tổng vượt giới hạn dung sai', () => {
  const l = pickOrderLine(sb(), d1, 'Receipt', 'grni')
  assert.equal(orderProblem([l], [d1], true), null)
  assert.match(orderProblem([l], [], true)!, /không còn nhận hoặc giao được/)
  assert.match(orderProblem([l], [d1], false)!, /đang tải/)
  assert.match(orderProblem([l, { ...l, quantity: '5' }], [d1], true)!, /DMH-1.*55.*54/)
})
test('thêm nhiều dòng đơn: bỏ dòng trống, không lặp', () => {
  const r = addDeliverables([sb()], [d1, { ...d1, orderLineNo: 2, outstanding: '0', limit: '4' }], 'Issue', 'cogs', sb)
  assert.deepEqual(r.map(x => x.orderLine), ['o1:1'])
  assert.equal(addDeliverables(r, [d1], 'Issue', 'cogs', sb).length, 1)
})

test('xuất phần đang giữ: điền phần còn giữ, không quá phần đơn còn phải giao', () => {
  const d = { outstanding: '6' } as Deliverable
  assert.equal(holdQuantity(d, '4'), '4')
  assert.equal(holdQuantity(d, '10'), '6')
  assert.equal(holdQuantity(d, '6'), '6')
})
