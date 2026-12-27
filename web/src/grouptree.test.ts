import { test } from 'node:test'
import assert from 'node:assert/strict'
import { branchOf, effectiveDefaults, fitsKind, visibleTree } from './grouptree.ts'
import { filterRows } from './listrules.ts'
import type { GroupRow } from './groupdata.ts'

const g = (id: string, parentId: string | null, more: Partial<GroupRow> = {}): GroupRow => ({ id, domain: 'Item', code: id.toUpperCase(), name: `Nhóm ${id}`, parentId, level: 0, isActive: true, note: null, directMembers: 0, allMembers: 0, children: 0, ...more })
const tree = [g('go', null, { name: 'Gỗ nguyên liệu' }), g('keo', 'go', { name: 'Keo lá tràm' }), g('keo-a', 'keo'), g('dau', null, { name: 'Dầu, nhớt' })]
const ids = (l: { id: string }[]) => l.map(x => x.id)

test('nhánh gồm chính nhóm và mọi cấp con', () => {
  assert.deepEqual([...branchOf(tree, 'go')].sort(), ['go', 'keo', 'keo-a'])
  assert.deepEqual([...branchOf(tree, 'dau')], ['dau'])
})

test('thu gọn nhóm cha thì ẩn mọi cấp dưới, tìm không dấu thì hiện nhóm khớp cùng nhóm cha', () => {
  assert.deepEqual(ids(visibleTree(tree, new Set(['go']), '')), ['go', 'dau'])
  assert.deepEqual(ids(visibleTree(tree, new Set(['go']), 'la tram')), ['go', 'keo'])
  assert.deepEqual(ids(visibleTree(tree, new Set(), 'không có')), [])
})

test('mặc định thiếu thì lấy của nhóm cha gần nhất, bỏ qua nhóm đã ngừng', () => {
  const l = [g('a', null, { defaultVatRate: '8', item: { unit: 'kg', inventoryAccountId: 't1' } }), g('b', 'a', { isActive: false, item: { unit: 'bao' } }), g('c', 'b', { item: { inventoryAccountId: 't2' } })]
  const { value, from } = effectiveDefaults(Object.fromEntries(l.map(x => [x.id, x])), 'c')
  assert.equal(value.inventoryAccountId, 't2'); assert.equal(from.inventoryAccountId, 'C')
  assert.equal(value.unit, 'kg'); assert.equal(from.unit, 'A')
  assert.equal(value.vatRate, '8'); assert.equal(value.expenseAccountId, undefined)
})

test('nhóm tài sản: đúng loại hoặc dùng chung', () => {
  assert.equal(fitsKind({ assetKind: 'Tool' }, 'Tool'), true)
  assert.equal(fitsKind({ assetKind: 'Tool' }, 'Prepaid'), false)
  assert.equal(fitsKind({ assetKind: null }, 'Prepaid'), true)
  assert.equal(fitsKind({ assetKind: 'FixedAsset' }), true)
})

test('lọc danh sách: chữ không dấu, số tiền, ngày, ô chọn và nút lọc nhanh cùng phải khớp', () => {
  const rows = [{ n: 'Phân bón', a: 600, d: '2026-01-05', s: 'x' }, { n: 'Phân lân', a: 100, d: '2026-02-05', s: 'y' }, { n: 'Dầu', a: 900, d: null, s: 'x' }]
  const rules = { text: (r: typeof rows[0]) => r.n, amount: (r: typeof rows[0]) => r.a, date: (r: typeof rows[0]) => r.d, selects: { s: (r: typeof rows[0], v: string) => r.s === v }, chips: { big: (r: typeof rows[0]) => r.a > 500 } }
  const f = { q: '', sel: {}, chip: null, from: '', to: '' }
  const names = (p: object) => filterRows(rows, { ...f, ...p }, rules).map(r => r.n)
  assert.deepEqual(names({}), ['Phân bón', 'Phân lân', 'Dầu'])
  assert.deepEqual(names({ q: 'phan >500' }), ['Phân bón'])
  assert.deepEqual(names({ from: '2026-02-01', to: '2026-02-28' }), ['Phân lân'])
  assert.deepEqual(names({ sel: { s: 'x' }, chip: 'big' }), ['Phân bón', 'Dầu'])
})
