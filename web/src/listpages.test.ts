import { test } from 'node:test'
import assert from 'node:assert/strict'
import { afterParams, appendPage, cappedNote, dateRangeProblem, everyPage, pageState, type ListPage } from './listpages.ts'

const r = (id: string) => ({ id })

test('tải thêm theo vị trí dòng cuối: dòng mới chen vào, dòng rời bộ lọc giữa hai lần tải không làm sót, lặp (lỗi 4, 5)', () => {
  // Trang 1: E, D. Giữa hai lần tải: thêm F (mới nhất) và D rời bộ lọc. Máy chủ trả các dòng sau D: C, B; rồi A.
  let p: ListPage<{ id: string }> = { items: [r('E'), r('D')], total: 5, next: 'D' }
  assert.deepEqual(pageState(p), { hasMore: true, changed: false })
  p = appendPage(p, { items: [r('C'), r('B')], total: 5, next: 'B' })
  p = appendPage(p, { items: [r('A')], total: 5, next: null })
  assert.deepEqual(p.items.map(x => x.id), ['E', 'D', 'C', 'B', 'A'])
  // Tổng máy chủ đếm lúc này (E, F, C, B, A = 5) tình cờ bằng số dòng đã có; khi khác thì báo danh sách vừa đổi.
  assert.deepEqual(pageState(p), { hasMore: false, changed: false })
  assert.deepEqual(pageState({ ...p, total: 6 }), { hasMore: false, changed: true })
})

test('máy chủ chưa trả vị trí dòng cuối thì tải theo số dòng như cũ', () => {
  assert.deepEqual(pageState({ items: [r('a')], total: 2 }), { hasMore: true, changed: false })
  assert.deepEqual(afterParams(undefined, 100), { skip: '100' })
  assert.deepEqual(afterParams('xyz', 100), { after: 'xyz' })
  assert.deepEqual(pageState(null), { hasMore: false, changed: false })
})

test('đọc mọi trang theo vị trí dòng cuối, không lặp dòng', async () => {
  const pages: Record<string, ListPage<{ id: string }>> = { '': { items: [r('1'), r('2')], total: 3, next: 'k2' }, k2: { items: [r('3')], total: 3, next: null } }
  const asked: string[] = []
  const all = await everyPage(async after => { asked.push(after ?? ''); return pages[after ?? ''] })
  assert.deepEqual([all.map(x => x.id), asked], [['1', '2', '3'], ['', 'k2']])
  // Máy chủ cũ: hasMore và số thứ tự, trang sau lặp một dòng vì có dòng mới chen vào.
  const old = [{ items: [r('1'), r('2')], total: 4, hasMore: true }, { items: [r('2'), r('3')], total: 4, hasMore: false }]
  assert.deepEqual((await everyPage(async (_a, skip) => old[skip / 2])).map(x => x.id), ['1', '2', '3'])
})

test('báo danh sách bị cắt ở trần 5.000 (lỗi 17) và khoảng ngày ngược (lỗi 19)', () => {
  assert.equal(cappedNote(4999), null)
  assert.match(cappedNote(5000)!, /5\.000 dòng mới nhất/)
  assert.match(cappedNote(3, 3)!, /3 dòng/)
  assert.equal(dateRangeProblem('2026-03-01', '2026-03-31'), null)
  assert.equal(dateRangeProblem('', '2026-03-31'), null)
  assert.match(dateRangeProblem('2026-04-01', '2026-03-31')!, /Từ ngày đang sau Đến ngày/)
})
