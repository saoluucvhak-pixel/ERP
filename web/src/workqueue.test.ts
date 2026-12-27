import test from 'node:test'
import assert from 'node:assert/strict'
import { currentWork, loadWorkQueue } from './workqueue.ts'

const reply = (count: number) => new Response(JSON.stringify([{ screen: 'orders', kind: 'Sales', count, hint: 'thử' }]))

test('số việc chờ: đổi công ty thì xóa số cũ ngay, kết quả về muộn của công ty cũ bị bỏ', async () => {
  const old = globalThis.fetch
  const waiting: ((r: Response) => void)[] = []
  globalThis.fetch = () => new Promise<Response>(r => { waiting.push(r) })
  try {
    const a = loadWorkQueue('phiên|A'); waiting[0](reply(5)); await a
    assert.equal(currentWork()['orders:Sales'].count, 5)
    const again = loadWorkQueue('phiên|A')
    assert.equal(currentWork()['orders:Sales'].count, 5, 'tải lại cùng công ty thì giữ số đang hiện')
    const b = loadWorkQueue('phiên|B')
    assert.deepEqual(currentWork(), {})
    waiting[2](reply(7)); await b
    waiting[1](reply(99)); await again
    assert.equal(currentWork()['orders:Sales'].count, 7)
    await loadWorkQueue('')
    assert.deepEqual(currentWork(), {}); assert.equal(waiting.length, 3)
  } finally { globalThis.fetch = old }
})
