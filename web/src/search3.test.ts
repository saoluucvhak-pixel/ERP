import assert from 'node:assert/strict'
import { test } from 'node:test'
import { datePresets, describeQuery, matchesQuery, needsExplaining, parseQuery } from './filter.ts'
import { applySaved, defaultSaved, describeFilter, duplicateSaved, putSaved, renameSaved, setDefaultSaved, togglePinned, type SavedFilter } from './savedfilters.ts'
import { retriable } from './retry.ts'
import { ApiError } from './api.ts'

// Đợt 3 tìm kiếm, bộ lọc (28/12/2026). Ca ô tìm dùng chung với máy chủ nằm ở tests/search-cases.json; ở đây là phần chỉ có trên giao diện.

test('OR gắn chặt hơn các từ đứng cạnh nhau: "hiep keo OR dam" là hiep và (keo hoặc dam)', () => {
  const p = parseQuery('hiep keo OR dam')
  assert.equal(describeQuery(p.node), 'có "hiep" và (có "keo" hoặc có "dam")')
  assert.ok(matchesQuery('Đại Hiệp dăm', null, 'hiep keo OR dam'))
  assert.ok(!matchesQuery('Hoàng Anh dăm', null, 'hiep keo OR dam'))
})

test('diễn giải bằng lời: NOT, số tiền, trường trên cùng một dòng', () => {
  assert.equal(describeQuery(parseQuery('-(keo OR dam) >=5tr').node), 'không (có "keo" hoặc có "dam") và số tiền ≥ 5.000.000')
  assert.equal(describeQuery(parseQuery('tk:131 kh:"dai hiep"', ['tk', 'kh']).node), 'tài khoản 131… và đối tượng có "dai hiep" (trên cùng một dòng)')
  assert.equal(describeQuery(parseQuery('>1tr <2tr').node), 'số tiền > 1.000.000 và số tiền < 2.000.000 (cùng một số tiền)')
  assert.equal(describeQuery(parseQuery('tk:tien vt:keo so:12', ['tk', 'vt', 'so']).node), 'tài khoản có "tien" và vật tư có "keo" và số chứng từ có "12" (trên cùng một dòng)')
  assert.ok(!needsExplaining(parseQuery('dai hiep').node))
  assert.ok(needsExplaining(parseQuery('dai OR hiep').node))
})

test('trường danh sách không nhận thì báo lỗi rõ, không lặng lẽ ra rỗng', () => {
  assert.match(parseQuery('tk:131').errors[0], /không lọc theo tài khoản \(tk:\)/)
  assert.ok(!matchesQuery('131 Phải thu', null, 'tk:131'))
  assert.match(parseQuery('kh:', ['kh']).errors[0], /chưa có giá trị/)
  assert.deepEqual(parseQuery('kh: "Đại Hiệp"', ['kh']).errors, [], 'kh: cách một khoảng trắng vẫn nhận giá trị phía sau')
  assert.match(parseQuery('(keo').errors.join(' '), /Thiếu dấu đóng ngoặc/)
  assert.match(parseQuery('keo)').errors.join(' '), /Thừa dấu đóng ngoặc/)
})

test('lọc theo trường trên danh sách máy (dòng truyền trường của mình)', () => {
  const lines = [{ tk: ['131 Phải thu'], kh: ['KH02 Hoàng Anh'] }, { tk: ['511 Doanh thu'], kh: ['KH01 Đại Hiệp'] }]
  assert.ok(!matchesQuery('PT1', null, 'tk:131 kh:KH01', { lines, allow: ['tk', 'kh'] }))
  assert.ok(matchesQuery('PT1', null, 'tk:131 kh:KH02', { lines, allow: ['tk', 'kh'] }))
})

test('ngày nhanh: hôm qua, tuần trước (thứ Hai đến Chủ nhật), 7 và 30 ngày gồm hôm nay, cả tháng', () => {
  const p = Object.fromEntries(datePresets(new Date(2026, 11, 28)).map(x => [x.key, [x.from, x.to]]))   // thứ Hai 28/12/2026
  assert.deepEqual(p.yesterday, ['2026-12-27', '2026-12-27'])
  assert.deepEqual(p.lastweek, ['2026-12-21', '2026-12-27'])
  assert.deepEqual(p.last7, ['2026-12-22', '2026-12-28'])
  assert.deepEqual(p.last30, ['2026-11-29', '2026-12-28'])
  assert.deepEqual(p.month, ['2026-12-01', '2026-12-28'], '"Tháng này" giữ đầu tháng đến hôm nay')
  assert.deepEqual(p.fullmonth, ['2026-12-01', '2026-12-31'])
  const jan1 = Object.fromEntries(datePresets(new Date(2027, 0, 1)).map(x => [x.key, [x.from, x.to]]))   // thứ Sáu, qua năm
  assert.deepEqual([jan1.yesterday, jan1.lastweek, jan1.fullmonth], [['2026-12-31', '2026-12-31'], ['2026-12-21', '2026-12-27'], ['2027-01-01', '2027-01-31']])
  const feb = Object.fromEntries(datePresets(new Date(2028, 1, 10)).map(x => [x.key, [x.from, x.to]]))
  assert.deepEqual(feb.fullmonth, ['2028-02-01', '2028-02-29'], 'năm nhuận')
})

test('lưu bộ lọc nhớ đúng mốc vừa bấm khi hai mốc trùng khoảng (thứ Hai: hôm nay và tuần này)', () => {
  const monday = datePresets(new Date(2026, 11, 28)), today = monday.find(x => x.key === 'today')!
  const state = { q: '', sel: {}, chip: null, from: today.from, to: today.to }
  assert.equal(describeFilter('a', { ...state, preset: 'week' }, monday).preset, 'week')
  assert.equal(describeFilter('a', state, monday).preset, 'today')
  assert.equal(describeFilter('a', { ...state, preset: 'last30' }, monday).preset, 'today', 'mốc đã bấm nhưng khoảng đã sửa tay thì không theo mốc đó')
  const tuesday = datePresets(new Date(2026, 11, 29))
  const f = describeFilter('Tuần', { ...state, preset: 'week' }, monday)
  assert.deepEqual(applySaved(f, tuesday, [], []), { state: { q: '', sel: {}, chip: null, from: '2026-12-28', to: '2026-12-29', preset: 'week' } })
})

const saved = (name: string, extra: Partial<SavedFilter> = {}): SavedFilter => ({ name, q: name, sel: {}, chip: null, preset: null, from: '', to: '', ...extra })

test('quản lý bộ lọc đã lưu: đổi tên không trùng, nhân bản, ghim, một mặc định', () => {
  let list = [saved('A'), saved('B')]
  assert.deepEqual(renameSaved(list, 'A', ' B '), { problem: 'Đã có bộ lọc tên "B". Chọn tên khác.' })
  assert.deepEqual(renameSaved(list, 'A', '  '), { problem: 'Tên bộ lọc không được để trống.' })
  list = renameSaved(list, 'A', 'C') as SavedFilter[]
  assert.deepEqual(list.map(x => x.name), ['C', 'B'])
  list = togglePinned(setDefaultSaved(list, 'C'), 'C')
  const one = duplicateSaved(list, 'C'), two = duplicateSaved(one.list, 'C')
  assert.deepEqual([one.name, two.name], ['C (bản sao)', 'C (bản sao 2)'])
  assert.equal(two.list.find(x => x.name === 'C (bản sao)')!.q, 'A', 'bản sao giữ điều kiện')
  assert.ok(!two.list.find(x => x.name === 'C (bản sao)')!.pinned && !two.list.find(x => x.name === 'C (bản sao)')!.isDefault, 'bản sao không ghim, không mặc định')
  list = setDefaultSaved(two.list, 'B')
  assert.deepEqual(list.filter(x => x.isDefault).map(x => x.name), ['B'], 'chỉ một mặc định')
  assert.equal(defaultSaved(list)!.name, 'B')
  assert.equal(defaultSaved(setDefaultSaved(list, null)), null)
  const again = putSaved(list, saved('C', { q: 'mới' })).find(x => x.name === 'C')!
  assert.deepEqual([again.q, again.pinned], ['mới', true], 'lưu đè giữ ghim')
})

test('nút thử lại chỉ cho lỗi mạng, máy chủ bận; lỗi dữ liệu nhập, quyền thì không', () => {
  assert.ok(retriable(new TypeError('Failed to fetch')))
  assert.ok(retriable(new ApiError(503, 'UNAVAILABLE', 'bận')))
  assert.ok(retriable(new ApiError(0, 'NETWORK', 'mất mạng')))
  assert.ok(!retriable(new ApiError(400, 'VALIDATION_FAILED', 'tk: không lọc được')))
  assert.ok(!retriable(new ApiError(403, 'FORBIDDEN', 'thiếu quyền')))
})
