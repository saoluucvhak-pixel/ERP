import { test } from 'node:test'
import assert from 'node:assert/strict'
import { exportFileName, loadEveryPage } from './exportfile.ts'

test('tên tệp có mã đơn vị, mã mẫu, kỳ, trạng thái; ký tự cấm được thay', () => {
  assert.equal(exportFileName('HAK', 'BCDPS_2026-01-01_2026-01-31'), 'HAK_BCDPS_2026-01-01_2026-01-31')
  assert.equal(exportFileName('A/B', 'So chi tiet: 111*', 'Bản nháp'), 'A_B_So_chi_tiet_111_Ban_nhap')
  assert.equal(exportFileName('', 'Đối chiếu đặc biệt'), 'Doi_chieu_dac_biet')
})

type Src = { ids: string[]; calls: number }
const source = (ids: string[]): Src => ({ ids, calls: 0 })
const pager = (s: Src, change?: (s: Src) => void) => async (skip: number, take: number) => {
  s.calls++
  const page = { items: s.ids.slice(skip, skip + take), total: s.ids.length }
  change?.(s)
  return page
}
const many = (n: number) => Array.from({ length: n }, (_, i) => `v${i}`)
const id = (x: string) => x

test('IN06: tải đủ mọi trang, không chỉ trang đang xem', async () => {
  assert.equal((await loadEveryPage(pager(source(many(125))), id, { size: 50 })).length, 125)
  assert.deepEqual(await loadEveryPage(pager(source([])), id, { size: 50 }), [])
})

test('IN06: dòng phát sinh giữa chừng thì bắt làm lại, không trộn hai tập dữ liệu', async () => {
  await assert.rejects(loadEveryPage(pager(source(many(125)), s => { if (s.calls === 1) s.ids.unshift('mới') }), id, { size: 50 }), /thay đổi/)
  await assert.rejects(loadEveryPage(pager(source(many(125)), s => { if (s.calls === 3) s.ids.push('mới') }), id, { size: 50 }), /thay đổi/)
  // Bớt một thêm một: tổng không đổi nhưng trang sau lặp dòng của trang trước.
  await assert.rejects(loadEveryPage(pager(source(many(125)), s => { if (s.calls === 1) { s.ids.unshift('mới'); s.ids.pop() } }), id, { size: 50 }), /thay đổi/)
})

test('IN06: số dòng khác số đang hiện trên màn thì bắt xem lại', async () => {
  await assert.rejects(loadEveryPage(pager(source(many(126))), id, { size: 200, expected: 125 }), /126.*125/)
})
