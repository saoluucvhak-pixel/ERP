import assert from 'node:assert/strict'
import { test } from 'node:test'
import { marks } from './highlight.ts'
import { QUICK_KINDS, quickGroups, quickSub, type QuickResult } from './quicksearch.ts'
import { CATALOG, didYouMean, editDistance, frequentIds, keepRecent, search } from './searchcatalog.ts'

// Đợt 4 tìm kiếm (28/12/2026): tìm nhanh Ctrl+K.

const ids = (q: string) => search(CATALOG, q).map(i => i.id)

test('lỗi 12: số hiệu tài khoản có từ khóa và chỉ khớp từ đầu', () => {
  assert.equal(ids('511')[0], 'ban-hang')
  assert.equal(ids('632')[0], 'ban-hang')
  assert.equal(ids('1331')[0], 'vat')
  assert.equal(ids('xnt')[0], 'nxt')
  assert.ok(!ids('331').includes('vat'), '331 không còn ra Thuế GTGT qua 1331, 3331')
  assert.ok(ids('331').includes('sct-cn'), '331 vẫn ra sổ công nợ có từ khóa 331')
  assert.ok(ids('133').includes('vat'))
})

test('gõ sai một chữ thì gợi ý chữ gần đúng; số không sửa; gõ đúng thì không gợi ý', () => {
  assert.equal(editDistance('phieu', 'pheiu'), 1)
  assert.equal(editDistance('khau', 'khau'), 0)
  assert.ok(editDistance('abc', 'xyzw') > 2)
  const g = didYouMean(CATALOG, 'phieu thuu')
  assert.ok(g && g.query === 'phieu thu' && g.items[0].id === 'pt', JSON.stringify(g?.query))
  assert.equal(didYouMean(CATALOG, 'so cia')?.items[0]?.id, 'socai')
  assert.equal(didYouMean(CATALOG, 'phieu thu'), null, 'đã ra kết quả thì không gợi ý')
  assert.equal(didYouMean(CATALOG, '99999'), null)
  assert.equal(didYouMean(CATALOG, 'zzzzqqq'), null)
})

test('mục hay dùng: mở từ 3 lần, nhiều nhất trước, theo công ty', () => {
  const mem = new Map<string, string>(), store = { getItem: (k: string) => mem.get(k) ?? null, setItem: (k: string, v: string) => { mem.set(k, v) } }
  for (const [id, n] of [['pt', 4], ['cdps', 3], ['b01', 2]] as const) for (let i = 0; i < n; i++) keepRecent(store, 'c1', id)
  assert.deepEqual(frequentIds(store, 'c1'), ['pt', 'cdps'])
  assert.deepEqual(frequentIds(store, 'c2'), [])
  mem.set('hak.search.count.c3', 'hỏng')
  assert.deepEqual(frequentIds(store, 'c3'), [], 'bộ nhớ hỏng thì coi như chưa có')
})

test('tô đậm chữ khớp không phân biệt dấu, giữ chữ gốc', () => {
  assert.deepEqual(marks('Dăm gỗ keo', 'dam keo'), [{ text: 'Dăm', hit: true }, { text: ' gỗ ', hit: false }, { text: 'keo', hit: true }])
  assert.deepEqual(marks('ĐẠI HIỆP', 'dai'), [{ text: 'ĐẠI', hit: true }, { text: ' HIỆP', hit: false }])
  assert.deepEqual(marks('abc', 'x'), [{ text: 'abc', hit: false }], 'từ một chữ không tô')
  assert.deepEqual(marks('', 'abc'), [])
})

test('dữ liệu máy chủ: chỉ nhóm có dòng và người dùng mở được màn đích; mở đúng hồ sơ', () => {
  const r: QuickResult = { query: 'dai', vouchers: { items: [{ id: 'v1', code: 'PT-1', name: 'Thu' }], total: 9 }, invoices: { items: [], total: 0 }, partners: { items: [{ id: 'p1', code: 'KH01', name: 'Đại Hiệp' }], total: 1 }, accounts: null }
  assert.deepEqual(quickGroups(r, () => true).map(g => g.kind), ['vouchers', 'partners'])
  assert.deepEqual(quickGroups(r, s => s !== 'vouchers').map(g => g.kind), ['partners'])
  assert.deepEqual(quickGroups(null, () => true), [])
  assert.deepEqual(QUICK_KINDS.invoices.open({ id: 'i1', code: '1C26/1', name: 'x', kind: 'Purchase' }, '2026-12-28'), { screen: 'trade', kind: 'Purchase', intent: { open: { type: 'invoice', id: 'i1' } } })
  assert.deepEqual(QUICK_KINDS.accounts.open({ id: 'a1', code: '131', name: 'Phải thu' }, '2026-12-28').intent, { ledger: { accountId: 'a1', from: '2026-01-01', to: '2026-12-28' } })
  assert.deepEqual(QUICK_KINDS.partners.open({ id: 'p1', code: 'KH01', name: 'x' }, '2026-12-28').intent, { open: { type: 'partner', id: 'p1' }, search: 'KH01' })
  assert.equal(QUICK_KINDS.invoices.all, undefined, 'hóa đơn chia hai chiều mua, bán nên không có "Xem tất cả"')
  assert.deepEqual(QUICK_KINDS.requests.open({ id: 'r1', code: 'DNMH001', name: 'Mua dăm' }, '2026-12-29'), { screen: 'procurement', intent: { open: { type: 'purchaseRequest', id: 'r1' }, section: 'requests' } })
  const withRequests: QuickResult = { query: 'dam', vouchers: { items: [{ id: 'v1', code: 'PT-1', name: 'Thu' }], total: 1 }, requests: { items: [{ id: 'r1', code: 'DNMH001', name: 'Mua dăm' }], total: 1 }, items: { items: [{ id: 'i1', code: 'KEO', name: 'Dăm keo' }], total: 1 } }
  assert.deepEqual(quickGroups(withRequests, () => true).map(g => g.kind), ['vouchers', 'requests', 'items'], 'đề nghị mua hàng đứng sau chứng từ, hóa đơn')
  // Dòng phụ của đề nghị: ngày và trạng thái tiếng Việt, không hiện mã trạng thái tiếng Anh.
  assert.equal(quickSub('requests', { id: 'r1', code: 'DNMH001', name: 'Mua dăm', note: '12/03/2026', kind: 'Submitted' }), '12/03/2026 · Chờ duyệt')
  assert.equal(quickSub('requests', { id: 'r1', code: 'DNMH001', name: 'Mua dăm', note: '12/03/2026', kind: 'Cancelled' }), '12/03/2026 · Đã hủy')
  assert.equal(quickSub('vouchers', { id: 'v1', code: 'PT-1', name: 'Thu', note: '01/03/2026' }), '01/03/2026')
})
