import { test } from 'node:test'
import assert from 'node:assert/strict'
import { ApiError, STALE_CODE } from './api.ts'
import { catalogError, catalogItems, catalogOf, noLotItems } from './lotcatalog.ts'

test('R22 P1: danh mục lỗi trong khi báo cáo lô có dòng thì không kết luận chưa theo dõi lô (lỗi cũ: lỗi tải thành danh mục rỗng)', () => {
  const failed = catalogError(new Error('offline'))
  assert.equal(noLotItems(failed, 1), false)
  assert.equal(noLotItems(failed, 0), false, 'kể cả báo cáo trống: chưa biết danh mục')
  assert.match(failed.state === 'error' ? failed.message : '', /Không tải được danh mục vật tư: offline/)
  assert.deepEqual(catalogItems(failed), [])
})

test('R22 P1: thiếu quyền tách với lỗi mạng; đang tải cũng không kết luận; lời gọi của công ty cũ bị bỏ', () => {
  const f = catalogError(new ApiError(403, 'FORBIDDEN', 'x'))
  assert.equal(f.state === 'error' && f.forbidden, true)
  assert.equal(noLotItems({ state: 'loading' }, 0), false)
  assert.throws(() => catalogError(new ApiError(409, STALE_CODE, 'cũ')))
})

test('R22 P1: danh mục tải xong, không có vật tư theo dõi lô, báo cáo lô trống: mới nói chưa có; còn chờ báo cáo thì chưa nói', () => {
  const none = catalogOf([{ id: 'a', code: 'A', name: 'A' }])
  assert.equal(noLotItems(none, 0), true)
  assert.equal(noLotItems(none, null), false)
  assert.equal(noLotItems(none, 2), false, 'báo cáo lô có dòng thì vẫn hiện bảng')
  const some = catalogOf([{ id: 'a', code: 'A', name: 'A', tracksLot: true }, { id: 'b', code: 'B', name: 'B' }])
  assert.deepEqual(catalogItems(some).map(i => i.id), ['a'])
  assert.equal(noLotItems(some, 0), false, 'có vật tư theo dõi lô, tồn trống: bảng nói không có lô')
})
