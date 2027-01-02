import { test } from 'node:test'
import assert from 'node:assert/strict'
import { chosenNow, exportFileName, loadEveryPage } from './exportfile.ts'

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

test('IN06: các dòng đã chọn được đọc lại; dòng mới phát sinh không chen vào, dòng đã đổi hoặc không còn thì nêu tên', () => {
  const was = [{ id: 'a', number: 'PKT01', rowVersion: 1 }, { id: 'b', number: 'PKT02', rowVersion: 3 }, { id: 'c', number: 'PKT03', rowVersion: 1 }]
  const same = chosenNow(was, [was[2], was[0], was[1]])
  assert.deepEqual([same.docs.map(d => d.id), same.problem], [['a', 'b', 'c'], null])
  const now = [{ ...was[0] }, { ...was[1], rowVersion: 4 }]
  const r = chosenNow(was, now)
  assert.deepEqual(r.docs.map(d => [d.id, d.rowVersion]), [['a', 1], ['b', 4]])
  assert.match(r.problem!, /PKT02/); assert.match(r.problem!, /PKT03/); assert.doesNotMatch(r.problem!, /PKT01/)
})

test('IN06: nhiều dòng đổi thì chỉ nêu vài số đầu và tổng số', () => {
  const was = Array.from({ length: 12 }, (_, i) => ({ id: `${i}`, number: `S${i}.`, rowVersion: 1 }))
  const p = chosenNow(was, was.map(d => ({ ...d, rowVersion: 2 }))).problem!
  assert.match(p, /S0\./); assert.doesNotMatch(p, /S11\./); assert.match(p, /12/)
})

test('ERP31: không ghép hai phiên bản có cùng mã và số dòng', async () => {
  let call = 0
  await assert.rejects(loadEveryPage(async skip => ({
    total: 2, items: [{ id: String(skip), value: ++call === 1 ? 100 : 200 }],
  }), x => x.id, { size: 1 }), /thay đổi/)
})

test('ERP32: mốc dữ liệu thay đổi chặn cả A/B/A/B dù hai lần đọc từng trang giống nhau', async () => {
  let calls = 0
  await assert.rejects(loadEveryPage(async skip => ({
    total: 2, items: [{ id: String(skip), amount: ++calls % 2 ? 100 : 200 }],
  }), x => x.id, { size: 1, version: async () => String(calls) }), /thay đổi/)
  assert.equal(calls, 4)
})

test('ERP32: giữ đủ 5.001 dòng khi mốc không đổi và từ chối khi không nhận được mốc', async () => {
  const rows = many(5001)
  const result = await loadEveryPage(pager(source(rows)), id, { size: 500, expected: rows.length, version: async () => 'v1' })
  assert.equal(result.length, 5001)
  await assert.rejects(loadEveryPage(pager(source(rows)), id, { version: async () => '' }), /thay đổi/)
})
