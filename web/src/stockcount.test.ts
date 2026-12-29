import assert from 'node:assert/strict'
import { test } from 'node:test'
import { readPaste, type PasteColumn } from './pastetable.ts'
import { applyCount } from './stockcount.ts'

const items = [{ id: 'a', code: 'KEO', name: 'Keo', unit: 'kg' }, { id: 'b', code: 'DAM', name: 'Dăm', unit: 'tấn' }, { id: 'c', code: 'DAY', name: 'Dây', unit: 'cuộn' }]
const columns: PasteColumn[] = [{ key: 'item', label: 'Mã vật tư', kind: 'code', codes: items, unique: true }, { key: 'actual', label: 'Thực tế', kind: 'quantity' }, { key: 'value', label: 'Giá trị', kind: 'money', optional: true }]
const row = (itemId: string, bookQty: string, actual = '') => ({ ...items.map(i => ({ itemId: i.id, code: i.code, name: i.name, unit: i.unit })).find(i => i.itemId === itemId)!, bookQty, actual, surplusValue: '' })

test('dán kiểm kê: điền đúng vật tư, giữ số đã nhập của dòng khác, nhận số 0, vật tư chưa có tồn thành hàng thừa', () => {
  const { rows } = readPaste('DAM\t0\nDAY\t2,5\t50.000', columns)
  assert.ok(rows.every(r => !r.error))
  const next = applyCount([row('a', '10', '9'), row('b', '4')], rows, items)
  assert.deepEqual(next.map(r => [r.code, r.bookQty, r.actual, r.surplusValue]), [['KEO', '10', '9', ''], ['DAM', '4', '0', ''], ['DAY', '0', '2,5', '50.000']])
})

test('dán kiểm kê: một vật tư đếm hai dòng thì báo lỗi, không tự cộng và không lấy dòng sau', () => {
  const { rows } = readPaste('KEO\t3\nDAM\t1\nkeo\t4', columns)
  assert.deepEqual(rows.map(r => r.cells.item.error), [undefined, undefined, 'lặp lại dòng 1'])
  assert.deepEqual(rows.map(r => r.error), [false, false, true])
})

test('dán kiểm kê: "1.500" có hai cách hiểu, phải chọn rồi mới dùng', () => {
  assert.equal(readPaste('KEO\t1.500', columns).rows[0].error, true)
  assert.equal(readPaste('KEO\t1.500', columns, 'decimal').rows[0].cells.actual.value, '1,5')
})

test('dán kiểm kê: đổi số đếm mà không kèm giá trị thì bỏ giá trị hàng thừa của lượng cũ, cùng số đếm thì giữ', () => {
  const typed = (id: string, bookQty: string, actual: string, surplusValue: string) => ({ ...row(id, bookQty, actual), surplusValue, damaged: '', cause: '' })
  const { rows } = readPaste('KEO\t15\nDAM\t6', columns)
  const next = applyCount([typed('a', '10', '12', '200.000'), typed('b', '4', '6', '90.000'), typed('c', '1', '3', '40.000')], rows, items)
  assert.deepEqual(next.map(r => [r.code, r.actual, r.surplusValue]), [['KEO', '15', ''], ['DAM', '6', '90.000'], ['DAY', '3', '40.000']])
})
