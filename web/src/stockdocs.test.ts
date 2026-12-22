import { test } from 'node:test'
import assert from 'node:assert/strict'
import { allStockDocs, countStockDocs } from './stockdocs.ts'

const server = (n: number, calls: string[]) => async <T,>(path: string) => {
  calls.push(path)
  const q = new URLSearchParams(path.split('?')[1]), skip = Number(q.get('skip')), take = Number(q.get('take'))
  const items = Array.from({ length: n }, (_, i) => ({ id: String(n - i) })).slice(skip, skip + take)   // mới nhất trước, như máy chủ
  return { items, total: n, hasMore: skip + items.length < n } as T
}

test('allStockDocs lấy đủ phiếu khi vượt 1.000, cũ nhất trước, bộ lọc gửi lên máy chủ', async () => {
  const calls: string[] = []
  const docs = await allStockDocs({ type: 'Issue', status: 'Posted', partnerId: 'p1' }, server(1203, calls))
  assert.equal(docs.length, 1203); assert.equal(docs[0].id, '1'); assert.equal(docs[1202].id, '1203')
  assert.equal(calls.length, 3)
  assert.ok(calls.every(c => c.startsWith('/stock-documents/page?type=Issue&status=Posted&partnerId=p1&')))
})

test('allStockDocs rỗng và countStockDocs chỉ hỏi tổng số', async () => {
  assert.deepEqual(await allStockDocs({ status: 'Draft' }, server(0, [])), [])
  const calls: string[] = []
  assert.equal(await countStockDocs({ status: 'Draft' }, server(1203, calls)), 1203)
  assert.deepEqual(calls, ['/stock-documents/page?status=Draft&skip=0&take=1'])
})
