import { test } from 'node:test'
import assert from 'node:assert/strict'
import { candidateView, pickedFrom } from './costcandidates.ts'
import { ResultGate, isSuperseded } from './fresh.ts'

const deferred = <T>() => { let resolve!: (v: T) => void; const promise = new Promise<T>(a => { resolve = a }); return { promise, resolve } }

test('bảng nguồn nguyên giá: chưa chọn tài khoản, đang tải, lỗi, trống thật và có dữ liệu là năm trạng thái khác nhau', () => {
  assert.equal(candidateView('', null, false), 'none')
  assert.equal(candidateView('A', null, false), 'loading')
  assert.equal(candidateView('A', null, true), 'error')
  assert.equal(candidateView('A', [], true), 'error')          // lỗi không bao giờ hiện thành "không có bút toán"
  assert.equal(candidateView('A', [], false), 'empty')
  assert.equal(candidateView('A', [{}], false), 'list')
})

test('chỉ gửi dòng đã chọn có trong danh sách của tài khoản đang chọn', () => {
  const picked = { a1: '100', b1: '200' }
  assert.deepEqual(pickedFrom(picked, [{ journalLineId: 'b1' }, { journalLineId: 'b2' }]), [['b1', '200']])
  assert.deepEqual(pickedFrom(picked, null), [])
  assert.deepEqual(pickedFrom({}, [{ journalLineId: 'b1' }]), [])
})

test('đổi tài khoản A → B: phản hồi A về sau B bị bỏ, bảng chỉ nhận số của B', async () => {
  const g = new ResultGate('A')
  const a = deferred<string[]>(), b = deferred<string[]>()
  const pa = g.load(() => a.promise)
  g.touch('B')
  const pb = g.load(() => b.promise)
  b.resolve(['b1']); assert.deepEqual(await pb, ['b1'])
  a.resolve(['a1']); await assert.rejects(pa, isSuperseded)
})

test('thử lại sau lỗi mạng cùng tài khoản thì nhận kết quả mới', async () => {
  const g = new ResultGate('A')
  await assert.rejects(g.load(async () => { throw new Error('mất mạng') }), /mất mạng/)
  assert.deepEqual(await g.load(async () => ['a1']), ['a1'])
})
