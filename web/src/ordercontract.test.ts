import { test } from 'node:test'
import assert from 'node:assert/strict'
import { applyTerm, contractTermsProblem, orderCurrencyOf, type ContractTerm, type OrderLineDraft } from './orderLines.ts'
import { draftTotals } from './linetotals.ts'
import { orderEditLines } from './draftedit.ts'

const line = (p: Partial<OrderLineDraft>): OrderLineDraft => ({ itemId: 'i1', qty: '4', basis: 'Quantity', price: '100', vat: '', disc: '', ...p })
const term = (p: Partial<ContractTerm> = {}): ContractTerm => ({ itemId: 'i1', itemCode: 'A', itemName: 'Hàng A', unit: 'cái', netPrice: '90', taxRate: '0', remainingQty: '10', discountRate: '10', ...p })
const usd = { code: 'HDKB-1', currency: 'USD', effectiveDate: '2026-01-01', expirationDate: '2026-06-30' }

test('4 × 100 giảm 10% ra 360 trước thuế', () => {
  const t = draftTotals([{ quantity: '4', price: '100', discount: '10', tax: '0' }])
  assert.equal(t.net, '360')
})

test('kế thừa hợp đồng đã trừ chiết khấu: giá thuần 90, không giảm lần hai, 4 × 90 = 360', () => {
  const l = applyTerm(line({ disc: '10', price: '' }), 'i1', [term()])
  assert.equal(l.price, '90')
  assert.equal(l.disc, '')
  assert.equal(draftTotals([{ quantity: '4', price: '90', discount: l.disc || '0', tax: '0' }]).net, '360')
})

test('loại tiền: VND để trống; hợp đồng USD thì đơn USD', () => {
  assert.equal(orderCurrencyOf('VND'), null)
  assert.equal(orderCurrencyOf('USD'), 'USD')
})

test('đơn kế thừa: báo khác tiền, ngoài hiệu lực, giảm giá lần hai trước khi lưu', () => {
  assert.match(contractTermsProblem(usd, null, '2026-03-01', [line({})], [term()]) ?? '', /bằng USD, đơn đang ghi VND/)
  assert.match(contractTermsProblem(usd, 'USD', '2026-07-01', [line({})], [term()]) ?? '', /ngoài hiệu lực/)
  assert.match(contractTermsProblem(usd, 'USD', '2026-03-01', [line({ disc: '5' })], [term()]) ?? '', /Dòng 1: giá hợp đồng đã trừ chiết khấu/)
  assert.equal(contractTermsProblem(usd, 'USD', '2026-03-01', [line({ disc: '5' })], [term({ discountRate: '0' })]), null)
  assert.equal(contractTermsProblem({ ...usd, currency: 'VND' }, null, '2026-03-01', [line({})], [term()]), null)
})

test('mở lại đơn đã lưu: chiết khấu dòng lên ô nhập', () => {
  const [l] = orderEditLines([{ lineNo: 1, itemId: 'i1', quantity: '4', basis: 'Quantity', unitPrice: '100', vatRate: null, discountPercent: '10' }])
  assert.equal(l.disc, '10')
})
