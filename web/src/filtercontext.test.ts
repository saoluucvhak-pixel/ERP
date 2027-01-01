import assert from 'node:assert/strict'
import { test } from 'node:test'
import { createContextCache, type ContextSource, type PeriodLike } from './filtercontext.ts'

// Niên độ lệch năm dương lịch: 01/07/2026–30/06/2027, hai kỳ nửa năm.
const year: PeriodLike[] = [
  { fiscalYearId: 'FY27', startDate: '2026-07-01', endDate: '2026-12-31' },
  { fiscalYearId: 'FY27', startDate: '2027-01-01', endDate: '2027-06-30' },
]

function source(over: Partial<ContextSource> & { failFirst?: number } = {}) {
  let periodCalls = 0, meCalls = 0
  const failFirst = over.failFirst ?? 0
  const src: ContextSource = {
    owner: 'u1', company: 'c1', canSeePeriods: true, today: '2027-01-01',
    me: async () => { meCalls++; return { id: 'u1' } },
    periods: async () => { periodCalls++; if (periodCalls <= failFirst) throw new Error('mất mạng'); return year },
    ...over,
  }
  return { src, calls: () => ({ me: meCalls, periods: periodCalls }) }
}

test('ERP 16–21 (20): /periods lỗi tạm thời không bị giữ thành "không có niên độ" suốt phiên; lần sau cùng công ty tải lại được', async () => {
  const cache = createContextCache()
  const { src, calls } = source({ failFirst: 1 })
  const first = await cache.get(src)
  assert.equal(first.fiscal, null)
  assert.equal(first.periodsFailed, true)
  const second = await cache.get(src)
  assert.deepEqual(second.fiscal, { from: '2026-07-01', to: '2027-06-30' })
  assert.equal(second.periodsFailed, false)
  assert.equal(calls().periods, 2)
})

test('ERP 16–21 (20): không có quyền xem kỳ khác với có quyền mà chưa mở niên độ', async () => {
  const cache = createContextCache()
  const noAccess = await cache.get(source({ canSeePeriods: false }).src)
  assert.deepEqual([noAccess.fiscal, noAccess.noPeriodAccess, noAccess.periodsFailed], [null, true, false])
  const empty = await createContextCache().get(source({ periods: async () => [] }).src)
  assert.deepEqual([empty.fiscal, empty.noPeriodAccess, empty.periodsFailed], [null, false, false])
})

test('ERP 16–21 (20): kết quả tốt được giữ, không gọi lại API mỗi lần mở thanh lọc', async () => {
  const cache = createContextCache()
  const { src, calls } = source()
  await cache.get(src); await cache.get(src); await cache.get(src)
  assert.deepEqual(calls(), { me: 1, periods: 1 })
})

test('ERP 16–21 (20): đổi người, công ty, quyền hoặc ngày thì tải lại; tạo năm tài chính mới thì xóa bộ nhớ', async () => {
  const cache = createContextCache()
  const { src, calls } = source()
  await cache.get(src)
  await cache.get({ ...src, company: 'c2' })
  await cache.get({ ...src, owner: 'u2' })
  await cache.get({ ...src, today: '2027-07-01' })
  await cache.get({ ...src, canSeePeriods: false })
  assert.equal(calls().periods, 4)
  cache.clear()
  await cache.get(src)
  assert.equal(calls().periods, 5)
})

test('ERP 16–21 (20): /me lỗi thì không giữ lời hứa lỗi, lần sau thử lại', async () => {
  const cache = createContextCache()
  let n = 0
  const { src } = source({ me: async () => { if (++n === 1) throw new Error('401'); return { id: 'u1' } } })
  await assert.rejects(cache.get(src))
  assert.equal((await cache.get(src)).user, 'u1')
})
