import { test } from 'node:test'
import assert from 'node:assert/strict'
import { ApiError, STALE_CODE } from './api.ts'
import { balanceOf, part, partNote } from './dashboardparts.ts'

const tb = { rows: [{ accountId: '111', closingDebit: '800000', closingCredit: '0' }] }

test('R14 P1 TK 111: bảng cân đối đã tải thì có số dư; tài khoản không có dòng thì số dư đúng là 0', () => {
  assert.equal(balanceOf({ state: 'ready', value: tb }, '111'), '800000')
  assert.equal(balanceOf({ state: 'ready', value: tb }, '112'), '0')
})

test('R14 P1 TK 111: mất kết nối, thiếu quyền hay chưa tải thì không hiện 0', () => {
  assert.equal(balanceOf(part<typeof tb>({ status: 'rejected', reason: new TypeError('Failed to fetch') }), '111'), null)
  assert.equal(balanceOf(part<typeof tb>({ status: 'rejected', reason: new ApiError(403, 'FORBIDDEN', 'Không đủ quyền') }), '111'), null)
  assert.equal(balanceOf(null, '111'), null)
})

test('R14: tách đang tải, thiếu quyền, lỗi và có số', () => {
  assert.deepEqual(part({ status: 'rejected', reason: new ApiError(403, 'FORBIDDEN', 'x') }), { state: 'forbidden' })
  assert.deepEqual(part({ status: 'rejected', reason: new TypeError('offline') }), { state: 'error', message: 'offline' })
  assert.deepEqual(part({ status: 'fulfilled', value: [] }), { state: 'ready', value: [] })
  assert.match(partNote(null, 'số dư')!, /Đang tải/)
  assert.match(partNote({ state: 'forbidden' }, 'số dư')!, /quyền/)
  assert.match(partNote({ state: 'error', message: 'offline' }, 'số dư')!, /Không tải được số dư: offline/)
  assert.equal(partNote({ state: 'ready', value: 0 }, 'số dư'), null)
})

test('R14: lời gọi của ngữ cảnh cũ (đổi công ty) bỏ cả lần tải, không thành lỗi của khối', () => {
  assert.throws(() => part({ status: 'rejected', reason: new ApiError(0, STALE_CODE, 'cũ') }))
})

test('R22 P1 Tổng quan: /periods lỗi, thiếu quyền, đang tải thì không hiện 0/0 kỳ như số thật', async () => {
  const { periodSummary } = await import('./dashboardparts.ts')
  const err = periodSummary({ state: 'error', message: 'Mất kết nối.' }, '2027-01-01')
  assert.deepEqual(err, { ready: false, note: 'Không tải được kỳ kế toán: Mất kết nối. Bấm "Tải lại" để thử lại.', retry: true })
  assert.deepEqual(periodSummary({ state: 'forbidden' }, '2027-01-01'), { ready: false, note: 'Không có quyền xem kỳ kế toán.', retry: false })
  assert.deepEqual(periodSummary(null, '2027-01-01'), { ready: false, note: 'Đang tải kỳ kế toán…', retry: false })
  const ps = [{ id: 'p1', periodNo: 1, startDate: '2027-01-01', endDate: '2027-01-31', status: 'Open' }, { id: 'p2', periodNo: 2, startDate: '2027-02-01', endDate: '2027-02-28', status: 'Locked' }]
  const ok = periodSummary({ state: 'ready', value: ps }, '2027-01-15')
  assert.equal(ok.ready && ok.current?.id, 'p1')
  assert.equal(ok.ready && `${ok.open.length}/${ok.total}`, '1/2')
  const none = periodSummary({ state: 'ready', value: [] }, '2027-01-15')
  assert.equal(none.ready && none.total, 0, 'đã tải thật sự không có kỳ thì 0 là số thật')
})
