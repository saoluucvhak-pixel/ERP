import test from 'node:test'
import assert from 'node:assert/strict'
import { remainingSteps, runBatch, unfinished, type BatchDoc, type BatchStep } from './batch.ts'

const NEXT: Record<BatchStep, string> = { submit: 'Submitted', approve: 'Approved', post: 'Posted' }
/** Máy chủ giả: trạng thái thật, từ chối sai trạng thái / phiên bản như máy chủ. */
function server(ids: string[]) {
  const db = new Map<string, BatchDoc>(ids.map(id => [id, { id, number: id, status: 'Submitted', rowVersion: 1 }]))
  const calls: string[] = []
  let fail: (id: string, s: BatchStep) => 'before' | 'after' | undefined = () => undefined
  const api = {
    step: async (d: BatchDoc, s: BatchStep) => {
      calls.push(`${s} ${d.id}`)
      const f = fail(d.id, s)
      if (f === 'before') throw new Error(`lỗi ${d.id}`)
      const x = db.get(d.id)!
      if (x.rowVersion !== d.rowVersion) throw new Error('phiên bản cũ')
      const n = { ...x, status: NEXT[s], rowVersion: x.rowVersion + 1 }; db.set(d.id, n)
      if (f === 'after') throw new Error('mất kết nối')
      return n
    },
    read: async (id: string) => db.get(id)!, expired: () => false,
  }
  return { db, api, calls, failWhen: (f: typeof fail) => { fail = f } }
}

test('LT29: A ghi xong, B duyệt xong ghi lỗi, C mất phản hồi sau khi ghi; làm tiếp chỉ gửi bước ghi của B', async () => {
  const s = server(['A', 'B', 'C'])
  s.failWhen((id, st) => (st === 'post' && id === 'B' ? 'before' : st === 'post' && id === 'C' ? 'after' : undefined))
  const rows = await runBatch([...s.db.values()], ['approve', 'post'], s.api)
  assert.deepEqual(rows.map(r => [r.id, r.state, r.status]), [['A', 'done', 'Posted'], ['B', 'failed', 'Approved'], ['C', 'done', 'Posted']])
  const left = unfinished(rows)
  assert.deepEqual(left.map(r => r.id), ['B'])
  s.failWhen(() => undefined); s.calls.length = 0
  const again = await runBatch(await Promise.all(left.map(r => s.api.read(r.id))), left[0].steps, s.api)
  assert.deepEqual(s.calls, ['post B'])
  assert.equal(again[0].state, 'done')
})

test('lô trên tám lỗi giữ đủ mọi dòng; hết phiên thì phần còn lại là chưa chạy; không gửi duyệt lại chứng từ đã duyệt', async () => {
  const ids = Array.from({ length: 12 }, (_, i) => `V${i}`), s = server(ids)
  s.failWhen(() => 'before')
  assert.equal((await runBatch([...s.db.values()], ['approve'], s.api)).filter(r => r.state === 'failed' && r.error).length, 12)
  let n = 0
  const rows = await runBatch([...s.db.values()], ['approve'], { ...s.api, step: async d => ({ ...d, status: 'Approved' }), expired: () => n++ >= 2 })
  assert.deepEqual([rows.filter(r => r.state === 'done').length, rows.filter(r => r.state === 'waiting').length], [2, 10])
  assert.deepEqual(remainingSteps('Approved', ['approve', 'post']), ['post'])
  assert.deepEqual(remainingSteps('Posted', ['approve', 'post']), [])
  assert.equal(remainingSteps('Reversed', ['approve']), null)
  assert.equal(remainingSteps('Draft', ['approve', 'post']), null)
})

test('không đọc lại được trạng thái thì ghi là chưa rõ, không kết luận thất bại', async () => {
  const s = server(['A']); s.failWhen(() => 'after')
  const [r] = await runBatch([...s.db.values()], ['approve'], { ...s.api, read: async () => { throw new Error('mất kết nối') } })
  assert.equal(r.state, 'unknown')
})
