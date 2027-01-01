import assert from 'node:assert/strict'
import { test } from 'node:test'
import { readPaste, type PasteColumn } from './pastetable.ts'
import { applyCount, countLines, keepSurplus, surplusState, typeSurplus, type CountRow } from './stockcount.ts'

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

test('dán kiểm kê (R14, một quy tắc với gõ tay): đổi số đếm mà không kèm giá trị thì giữ giá trị nhưng phải xác nhận lại; cùng lượng thừa thì dùng tiếp', () => {
  const typed = (id: string, bookQty: string, actual: string, surplusValue: string) => typeSurplus({ ...row(id, bookQty, actual), surplusValue: '', damaged: '', cause: '' }, surplusValue)
  const { rows } = readPaste('KEO\t15\nDAM\t6', columns)
  const next = applyCount([typed('a', '10', '12', '200.000'), typed('b', '4', '6', '90.000'), typed('c', '1', '3', '40.000')], rows, items)
  assert.deepEqual(next.map(r => [r.code, r.actual, r.surplusValue, surplusState(r)]), [['KEO', '15', '200.000', 'changed'], ['DAM', '6', '90.000', 'ok'], ['DAY', '3', '40.000', 'ok']])
  assert.throws(() => countLines(next), /KEO: giá trị hàng thừa 200\.000 nhập cho lượng thừa 2, nay lượng thừa là 5/)
})

const base: CountRow = { itemId: 'A', code: 'A', name: 'A', unit: 'kg', bookQty: '10', actual: '12', surplusValue: '', damaged: '', cause: '' }
const sent = (r: CountRow) => countLines([r])[0].surplusValue
const paste = (r: CountRow, actual: string, value = '') => applyCount([r], [{ cells: { item: { value: 'A' }, actual: { value: actual }, ...(value ? { value: { value } } : {}) } } as never], [])[0]

test('R14 P1 kiểm kê 12 → 14 → 10: gõ tay và dán Excel cùng kết quả; chênh lệch không dương thì không gửi giá trị thừa', () => {
  const at12 = typeSurplus(base, '200.000')
  assert.equal(sent(at12), '200000')
  for (const at14 of [{ ...at12, actual: '14' }, paste(at12, '14')]) {
    assert.equal(surplusState(at14), 'changed')
    assert.throws(() => countLines([at14]), /nay lượng thừa là 4/, 'lượng thừa đổi thì phải xác nhận lại tổng tiền')
    assert.equal(sent(keepSurplus(at14)), '200000', 'xác nhận giữ tổng tiền cho lượng thừa mới')
    assert.equal(sent(typeSurplus(at14, '400.000')), '400000', 'hoặc nhập lại')
  }
  for (const at10 of [{ ...at12, actual: '14' }, paste(at12, '14')].map(r => ({ ...r, actual: '10' }))) {
    assert.equal(surplusState(at10), 'none'); assert.equal(sent(at10), null, 'tồn 10, đếm 10: không gửi 200.000')
  }
  assert.equal(sent(paste(at12, '10')), null)
  assert.equal(sent({ ...at12, actual: '9' }), null, 'thiếu thì không có giá trị thừa')
})

test('R14 kiểm kê: đổi cách viết cùng số lượng không làm mất hay bắt xác nhận lại giá nhập tay', () => {
  const at12 = typeSurplus(base, '200.000')
  for (const actual of ['12,000', '12,0', ' 12 ']) assert.equal(sent({ ...at12, actual }), '200000', actual)
  assert.equal(sent(paste(at12, '12')), '200000')
  assert.equal(sent({ ...at12, actual: '14' }.actual === '14' ? { ...at12, actual: '12' } : at12), '200000', 'quay lại đúng lượng cũ thì dùng lại giá trị')
})

test('R14 kiểm kê: thừa mà chưa nhập giá trị thì để máy chủ tính theo đơn giá sổ; dán có giá trị là giá trị của lượng mới', () => {
  assert.equal(surplusState(base), 'book'); assert.equal(sent(base), null)
  const p = paste(typeSurplus(base, '200.000'), '14', '350.000')
  assert.deepEqual([surplusState(p), sent(p)], ['ok', '350000'])
})
