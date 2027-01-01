import { test } from 'node:test'
import assert from 'node:assert/strict'
import { repairMaterials } from './repairmaterials.ts'

const mat = (p: Partial<{ itemId: string; qty: string; price: string }>) => ({ itemId: '', qty: '', price: '', ...p })

test('ERP 15 sửa chữa TSCĐ: dòng hai chưa chọn mã mà có 2 × 150.000 thì chặn, không gửi riêng dòng A', () => {
  const r = repairMaterials([mat({ itemId: 'A', qty: '1', price: '50000' }), mat({ qty: '2', price: '150000' })])
  assert.deepEqual(r.materials, [])
  assert.equal(r.problems.length, 1)
  assert.match(r.problems[0], /Vật tư dòng 2: chưa chọn mã vật tư \(dòng đã có số lượng 2, đơn giá 150\.000\)/)
})

test('ERP 15 sửa chữa TSCĐ: chỉ có đơn giá mà thiếu mã cũng chặn và đòi số lượng', () => {
  const r = repairMaterials([mat({ price: '150000' })])
  assert.equal(r.problems.length, 2)
  assert.match(r.problems[0], /chưa chọn mã vật tư \(dòng đã có đơn giá 150\.000\)/)
  assert.match(r.problems[1], /dòng 1: nhập số lượng/)
})

test('ERP 15 sửa chữa TSCĐ: chỉ bỏ dòng trống hoàn toàn (kể cả chỉ có khoảng trắng)', () => {
  const r = repairMaterials([mat({}), mat({ itemId: 'A', qty: '1', price: '50000' }), mat({ qty: '  ', price: ' ' })])
  assert.deepEqual(r.problems, [])
  assert.deepEqual(r.materials, [{ itemId: 'A', quantity: '1', unitPrice: '50000' }])
})

test('ERP 15 sửa chữa TSCĐ: đơn giá để trống vẫn là 0; số sai thì báo đúng dòng', () => {
  assert.deepEqual(repairMaterials([mat({ itemId: 'A', qty: '3' })]).materials, [{ itemId: 'A', quantity: '3', unitPrice: '0' }])
  const r = repairMaterials([mat({ itemId: 'A', qty: 'abc', price: '1x' }), mat({ itemId: 'B' })])
  assert.deepEqual(r.materials, [])
  assert.deepEqual(r.problems, ['Vật tư dòng 1: số lượng "abc" không hợp lệ.', 'Vật tư dòng 1: đơn giá "1x" không hợp lệ.', 'Vật tư dòng 2: nhập số lượng.'])
})
