import { test } from 'node:test'
import assert from 'node:assert/strict'
import { ResultGate, isSuperseded } from './fresh.ts'

const deferred = <T>() => { let resolve!: (v: T) => void, reject!: (e: unknown) => void; const promise = new Promise<T>((a, b) => { resolve = a; reject = b }); return { promise, resolve, reject } }

test('kết quả về khi điều kiện chưa đổi thì được nhận', async () => {
  const g = new ResultGate('A')
  assert.equal(await g.load(async () => 1), 1)
})

test('phản hồi của điều kiện cũ bị bỏ, kể cả chuỗi A → B → A', async () => {
  const g = new ResultGate('A')
  const slow = deferred<string>()
  const p = g.load(() => slow.promise)
  g.touch('B'); g.touch('A')
  slow.resolve('số liệu cũ')
  await assert.rejects(p, isSuperseded)
})

test('hai lần tải cùng điều kiện: chỉ nhận lần gọi sau, dù lần trước về muộn hơn', async () => {
  const g = new ResultGate('A')
  const first = deferred<number>(), second = deferred<number>()
  const p1 = g.load(() => first.promise), p2 = g.load(() => second.promise)
  second.resolve(2); assert.equal(await p2, 2)
  first.resolve(1); await assert.rejects(p1, isSuperseded)
})

test('lỗi của lần tải đã bị thay thế không được hiện như lỗi hiện tại; lỗi của lần tải hiện tại giữ nguyên', async () => {
  const g = new ResultGate('A')
  const slow = deferred<number>()
  const old = g.load(() => slow.promise)
  g.touch('B'); slow.reject(new Error('lỗi cũ'))
  await assert.rejects(old, isSuperseded)
  await assert.rejects(g.load(async () => { throw new Error('lỗi mới') }), /lỗi mới/)
})

test('touch với đúng khóa đang dùng không làm mất lần tải đang chạy (React StrictMode chạy effect hai lần)', async () => {
  const g = new ResultGate('A')
  const slow = deferred<number>()
  const p = g.load(() => slow.promise)
  g.touch('A'); slow.resolve(7)
  assert.equal(await p, 7)
})
