import assert from 'node:assert/strict'
import { test } from 'node:test'
import { splitBatch } from './batch.ts'
import { moveStep } from './enternav.ts'
import { datePresets, sameRangeLastYear } from './filter.ts'
import { readPaste, type PasteColumn } from './pastetable.ts'
import { applySaved, describeFilter, filterKey, putSaved, readSaved, savedKey, writeSaved } from './savedfilters.ts'

test('Enter tới ô sau, Shift+Enter lùi; đang ghép dấu, ô nhiều dòng, nút thì không bắt phím', () => {
  const k = (x = {}) => ({ key: 'Enter', shiftKey: false, ...x })
  assert.equal(moveStep(k(), 'INPUT', 'text'), 1)
  assert.equal(moveStep(k({ shiftKey: true }), 'SELECT', 'select-one'), -1)
  for (const [e, tag, type] of [[k({ isComposing: true }), 'INPUT', 'text'], [k({ keyCode: 229 }), 'INPUT', 'text'], [k({ ctrlKey: true }), 'INPUT', 'text'], [k(), 'TEXTAREA', 'textarea'], [k(), 'BUTTON', 'button'], [k(), 'INPUT', 'checkbox'], [k({ key: 'a' }), 'INPUT', 'text']] as const)
    assert.equal(moveStep(e, tag, type), 0)
})

test('mốc ngày: niên độ lệch, quý và năm trước, cùng kỳ năm trước', () => {
  const at = Object.fromEntries(datePresets(new Date(2026, 1, 28), { from: '2025-04-01', to: '2026-03-31' }).map(p => [p.key, [p.from, p.to]]))
  assert.deepEqual([at.fiscal, at.year, at.lastquarter, at.lastyear], [['2025-04-01', '2026-02-28'], ['2026-01-01', '2026-02-28'], ['2025-10-01', '2025-12-31'], ['2025-01-01', '2025-12-31']])
  assert.ok(!datePresets(new Date(2026, 1, 28), { from: '2026-01-01', to: '2026-12-31' }).some(p => p.key === 'fiscal'), 'niên độ trùng năm dương lịch thì không lặp nút')
  assert.deepEqual(sameRangeLastYear({ from: '2024-02-01', to: '2024-02-29' }), { from: '2023-02-01', to: '2023-02-28' })
  assert.deepEqual(sameRangeLastYear({ from: '', to: '2026-03-31' }), { from: '', to: '2025-03-31' })
})

test('bộ lọc đã lưu: mốc tương đối đi theo tháng, điều kiện hết hiệu lực thì báo chứ không nới', () => {
  const mem = new Map<string, string>(), store = { getItem: (k: string) => mem.get(k) ?? null, setItem: (k: string, v: string) => { mem.set(k, v) } }
  const key = savedKey('u1', 'c1', 'vouchers'), march = datePresets(new Date(2026, 2, 10)), april = datePresets(new Date(2026, 3, 5))
  const month = march.find(p => p.key === 'month')!
  const f = describeFilter('Chờ duyệt', { q: 'điện', sel: { status: 'Submitted', type: '' }, chip: null, from: month.from, to: month.to }, march)
  writeSaved(store, key, putSaved(readSaved(store, key), f)); writeSaved(store, key, putSaved(readSaved(store, key), f))
  const [got, ...rest] = readSaved(store, key)
  assert.equal(rest.length, 0)
  assert.deepEqual(readSaved(store, savedKey('u2', 'c1', 'vouchers')), [], 'người khác không thấy')
  const selects = [{ key: 'status', label: 'Trạng thái', options: [{ value: 'Submitted' }] }]
  assert.deepEqual(applySaved(got, april, selects, []), { state: { q: 'điện', sel: { status: 'Submitted' }, chip: null, from: '2026-04-01', to: '2026-04-05', preset: 'month' } })
  assert.match((applySaved(got, april, [{ ...selects[0], options: [{ value: 'Draft' }] }], []) as { problem: string }).problem, /Trạng thái/)
})

const columns: PasteColumn[] = [{ key: 'item', label: 'Mã hàng', aliases: ['ma vat tu'], kind: 'code', codes: [{ id: 'a', code: '00123' }, { id: 'b', code: 'CU', isActive: false }] },
  { key: 'qty', label: 'Số lượng', kind: 'money' }, { key: 'vat', label: 'Thuế %', kind: 'rate' }, { key: 'note', label: 'Diễn giải', kind: 'text', optional: true }]

test('dán bảng: giữ số 0 đầu, đọc số kiểu Việt, phân biệt 0 với trống, lỗi đúng ô', () => {
  const r = readPaste('00123\t1.234,5\t8%\tgỗ, loại 1\n123\t0\t\t\nCU\t-5\tKCT\n00123\t=A1\tx\t\n00123\t\t10\t\n', columns)
  assert.equal(r.mapped, false)
  assert.deepEqual([r.rows[0].cells.item.value, r.rows[0].cells.qty.value, r.rows[0].cells.vat.value, r.rows[0].cells.note.value, r.rows[0].error], ['a', '1.234,5', '8', 'gỗ, loại 1', false])
  assert.deepEqual(r.rows.slice(1).map(x => Object.entries(x.cells).filter(([, c]) => c.error).map(([k]) => k)), [['item'], ['item', 'qty'], ['qty', 'vat'], ['qty']])
  assert.equal(r.rows[1].cells.qty.value, '0')
})

test('dán bảng có tiêu đề: theo tên cột dù đổi thứ tự; thiếu cột bắt buộc thì báo; 100 dòng giữ thứ tự', () => {
  const r = readPaste('Số lượng\tMã vật tư\n2\t00123\n', columns)
  assert.deepEqual([r.mapped, r.rows[0].cells.item.value, r.rows[0].cells.qty.value, r.missing], [true, 'a', '2', []])
  assert.deepEqual(readPaste('Mã hàng\tDiễn giải\n00123\tx', columns).missing, ['Số lượng'])
  const many = readPaste(Array.from({ length: 100 }, (_, i) => `00123\t${[4, 50, 99].includes(i) ? 'sai' : i + 1}\t\t`).join('\n'), columns).rows
  assert.deepEqual([many.length, many.filter(x => x.error).map(x => x.no), many[41].cells.qty.value], [100, [5, 51, 100], '42'])
})

test('lệnh hàng loạt: tách chứng từ đi được và loại ra theo trạng thái trước khi chạy', () => {
  const d = (id: string, status: string) => ({ id, number: id, status, rowVersion: 1, postingDate: '2026-03-01', totalDebit: '1' })
  const r = splitBatch([d('1', 'Draft'), d('2', 'Submitted'), d('3', 'Posted'), d('4', 'Posted'), d('5', 'Approved')], ['approve', 'post'])
  assert.deepEqual([r.go.map(x => x.id), r.out], [['2', '5'], [{ status: 'Draft', count: 1 }, { status: 'Posted', count: 2 }]])
})

test('dán số lượng "1.500": chặn cho tới khi chọn cách hiểu cho cả bảng; ô số tiền giữ nghĩa ngăn nghìn', () => {
  const cols: PasteColumn[] = [{ key: 'qty', label: 'Số lượng', kind: 'quantity' }, { key: 'rate', label: 'Thuế %', kind: 'rate' }, { key: 'amount', label: 'Số tiền', kind: 'money' }]
  const read = (dots?: 'thousand' | 'decimal') => readPaste('1.500\t8.125%\t1.500\n2,5\t8\t2.000', cols, dots).rows
  assert.deepEqual(read().map(r => r.error), [true, false])
  assert.match(read()[0].cells.qty.error!, /hai cách hiểu/); assert.equal(read()[0].cells.amount.value, '1.500')
  assert.equal(read('thousand')[0].cells.qty.value, '1.500'); assert.equal(read('decimal')[0].cells.qty.value, '1,5')
  assert.equal(read('decimal')[0].cells.rate.value, '8,125'); assert.equal(read('decimal')[1].cells.qty.value, '2,5')
  assert.ok(read('decimal').every(r => !r.error))
})

test('bộ lọc đã lưu có điều kiện mà màn không còn ô chọn thì không áp, báo rõ; khóa hợp lệ ngoài ô chọn vẫn áp (lỗi 9)', () => {
  const april = [{ key: 'month', from: '2026-04-01', to: '2026-04-30' }]
  const saved = { name: 'Của tôi', q: '', sel: { status: 'Draft', group: 'g-cu' }, chip: null, preset: 'month', from: '', to: '' }
  const selects = [{ key: 'status', label: 'Trạng thái', options: [{ value: 'Draft' }] }]
  assert.match((applySaved(saved, april, selects, []) as { problem: string }).problem, /"group"/)
  assert.deepEqual(applySaved({ ...saved, sel: { status: 'Draft', account: 'a1' } }, april, selects, [], ['account']),
    { state: { q: '', sel: { status: 'Draft', account: 'a1' }, chip: null, from: '2026-04-01', to: '2026-04-30', preset: 'month' } })
  assert.match((applySaved({ ...saved, sel: { status: 'Draft' }, chip: 'cu' }, april, selects, [{ key: 'moi' }]) as { problem: string }).problem, /lọc nhanh/)
})

test('bộ lọc nhớ trên máy tách theo người dùng và công ty; chưa biết người dùng thì không nhớ (lỗi 6)', () => {
  assert.equal(filterKey('u1', 'c1', 'orders'), 'hak.filter.u1.c1.orders')
  assert.notEqual(filterKey('u1', 'c1', 'orders'), filterKey('u2', 'c1', 'orders'))
  assert.notEqual(filterKey('u1', 'c1', 'orders'), filterKey('u1', 'c2', 'orders'))
  assert.equal(filterKey(null, 'c1', 'orders'), null)
  assert.equal(filterKey('u1', null, 'orders'), null)
})
