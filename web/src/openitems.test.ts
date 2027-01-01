import { test } from 'node:test'
import assert from 'node:assert/strict'
import { OpenItemsLoader, openKey, readyItems, type OpenQuery } from './openitems.ts'

/** ERP 25: khoản công nợ còn mở tải theo đủ bộ điều kiện (số giả). */
interface Item { id: string; open: string }
const deferred = <T>() => { let resolve!: (v: T) => void, reject!: (e: unknown) => void; const promise = new Promise<T>((a, b) => { resolve = a; reject = b }); return { promise, resolve, reject } }
const tick = () => new Promise(r => setImmediate(r))
const q = (p: Partial<OpenQuery> = {}): OpenQuery => ({ scope: 'advance-supplier', company: 'C1', accountId: '331', partnerId: 'NCC', asOf: '2026-03-31', ...p })

/** Máy chủ giả: 31/03 còn 100, 01/04 còn 50; ghi lại mọi lần gọi. */
function fake() {
  const calls: OpenQuery[] = []
  let fail = 0
  const fetcher = async (x: OpenQuery): Promise<Item[]> => {
    calls.push(x)
    if (fail > 0) { fail--; throw new Error('Mất kết nối') }
    return [{ id: `L-${x.company}`, open: x.asOf.endsWith('31') ? '100' : '50' }]
  }
  return { calls, fetcher, failNext: (n = 1) => { fail = n } }
}

test('đổi ngày 31/03 → 01/04 → 31/03: mỗi ngày tải riêng, hiện đúng số còn mở của ngày đó', async () => {
  const f = fake(), l = new OpenItemsLoader<Item>(f.fetcher, () => undefined)
  l.ensure(q()); await tick()
  assert.deepEqual(readyItems(l.get(q())).map(i => i.open), ['100'])
  const apr = q({ asOf: '2026-04-01' })
  assert.equal(l.get(apr), null)                                     // ngày mới chưa tải: không mượn số của ngày cũ
  l.ensure(apr)
  assert.equal(l.get(apr)?.status, 'loading')
  await tick()
  assert.deepEqual(readyItems(l.get(apr)).map(i => i.open), ['50'])
  assert.equal(f.calls.length, 2)
  l.ensure(q()); await tick()
  assert.deepEqual(readyItems(l.get(q())).map(i => i.open), ['100'])
})

test('lỗi mạng: trạng thái lỗi, không coi là hết nợ; Thử lại sau khi mạng hồi phục thì có số', async () => {
  const f = fake(), l = new OpenItemsLoader<Item>(f.fetcher, () => undefined)
  f.failNext()
  l.ensure(q()); await tick()
  const s = l.get(q())
  assert.equal(s?.status, 'error')
  assert.equal(s?.status === 'error' && s.error.message, 'Mất kết nối')
  assert.equal(l.verified(q(), () => true), null)
  l.ensure(q()); await tick()
  assert.equal(f.calls.length, 1)                                    // không tự gọi lại liên tục
  l.retry(q()); await tick()
  assert.deepEqual(readyItems(l.get(q())).map(i => i.open), ['100'])
})

test('đổi công ty hoặc loại nghiệp vụ là bộ điều kiện khác', async () => {
  const f = fake(), l = new OpenItemsLoader<Item>(f.fetcher, () => undefined)
  l.ensure(q()); await tick()
  assert.equal(l.get(q({ company: 'C2' })), null)
  assert.equal(l.get(q({ scope: 'advance-payroll' })), null)
  l.ensure(q({ company: 'C2' })); await tick()
  assert.equal(l.verified(q({ company: 'C2' }), i => i.id === 'L-C1'), null)
  assert.ok(l.verified(q({ company: 'C2' }), i => i.id === 'L-C2'))
})

test('hai phản hồi đảo thứ tự: chỉ nhận lần tải mới nhất', async () => {
  const slow = deferred<Item[]>(), fast = deferred<Item[]>()
  const queue = [slow, fast]
  const l = new OpenItemsLoader<Item>(async () => queue.shift()!.promise, () => undefined)
  l.ensure(q()); l.retry(q())
  fast.resolve([{ id: 'moi', open: '40' }]); await tick()
  slow.resolve([{ id: 'cu', open: '100' }]); await tick()
  assert.deepEqual(readyItems(l.get(q())).map(i => i.id), ['moi'])
  // Lỗi về muộn của lần cũ cũng không đè số mới.
  const late = deferred<Item[]>(), next = deferred<Item[]>()
  const order = [late, next]
  const l2 = new OpenItemsLoader<Item>(async () => order.shift()!.promise, () => undefined)
  l2.ensure(q()); l2.retry(q())
  late.reject(new Error('hết giờ')); await tick()
  assert.equal(l2.get(q())?.status, 'loading')
  next.resolve([{ id: 'moi', open: '40' }]); await tick()
  assert.equal(l2.get(q())?.status, 'ready')
})

test('bỏ danh sách (đóng hộp): phản hồi đang về bị bỏ, lần mở sau tải lại số mới', async () => {
  const d = deferred<Item[]>()
  let n = 0
  const l = new OpenItemsLoader<Item>(async () => (n++ === 0 ? d.promise : [{ id: 'x', open: '30' }]), () => undefined)
  l.ensure(q()); l.reset()
  d.resolve([{ id: 'x', open: '100' }]); await tick()
  assert.equal(l.get(q()), null)
  l.ensure(q()); await tick()
  assert.deepEqual(readyItems(l.get(q())).map(i => i.open), ['30'])
})

test('chưa đủ tài khoản, đối tượng hoặc ngày: không tải, không có trạng thái', async () => {
  const f = fake(), l = new OpenItemsLoader<Item>(f.fetcher, () => undefined)
  for (const x of [q({ accountId: '' }), q({ partnerId: '' }), q({ asOf: '' }), null]) { l.ensure(x); assert.equal(l.get(x), null); assert.equal(openKey(x), '') }
  await tick()
  assert.equal(f.calls.length, 0)
})

test('lựa chọn chỉ hợp lệ khi đúng danh sách đã tải và còn chứa khoản đó', async () => {
  const f = fake(), l = new OpenItemsLoader<Item>(f.fetcher, () => undefined)
  l.ensure(q())
  assert.equal(l.verified(q(), i => i.id === 'L-C1'), null)         // đang tải
  await tick()
  assert.ok(l.verified(q(), i => i.id === 'L-C1'))
  assert.equal(l.verified(q({ asOf: '2026-04-01' }), i => i.id === 'L-C1'), null)   // đổi ngày: chưa xác minh
  assert.equal(l.verified(q(), i => i.id === 'khac'), null)
})
