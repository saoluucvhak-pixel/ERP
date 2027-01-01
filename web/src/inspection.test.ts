import { test } from 'node:test'
import assert from 'node:assert/strict'
import { ApiError, STALE_CODE } from './api.ts'
import { fillAllAccepted, inspectionPayload, keepTyped, loadError, type InspLoad } from './inspection.ts'

// Số thử: phiếu X có dòng 1 vật tư A nhận 100 kg.
const items = [{ id: 'a', code: 'A', name: 'Phụ gia A', unit: 'kg' }, { id: 'b', code: 'B', name: 'Phụ gia B', unit: 'kg' }]
const ready = (lines = [{ lineNo: 1, itemId: 'a', quantity: '100' }], rowVersion = 3): InspLoad => ({ state: 'ready', receiptId: 'X', rowVersion, lines, items })

test('R22 P0: lỗi tải dòng phiếu không thành danh sách rỗng gửi lên (lỗi cũ: lines=[] được lưu đạt 100%)', () => {
  const failed = loadError('X', new Error('offline'))
  const r = inspectionPayload(failed, 'X', {})
  assert.equal(r.ok, false)
  assert.match(r.ok ? '' : r.reason, /Không tải được dòng phiếu nhập: offline/)
  assert.equal(inspectionPayload({ state: 'loading', receiptId: 'X' }, 'X', { 1: '100' }).ok, false, 'đang tải')
  assert.equal(inspectionPayload(null, 'X', { 1: '100' }).ok, false, 'chưa tải lần nào')
})

test('R22 P0: thiếu quyền tách riêng với lỗi mạng; lời gọi của công ty cũ bỏ cả lần tải', () => {
  const f = loadError('X', new ApiError(403, 'FORBIDDEN', 'Không có quyền'))
  assert.equal(f.state === 'error' && f.forbidden, true)
  assert.throws(() => loadError('X', new ApiError(409, STALE_CODE, 'cũ')))
})

test('R22 P0: ô để trống, số sai, âm, vượt số nhận thì chưa lưu được; 0 và 80 gửi đúng như nhập', () => {
  const blank = inspectionPayload(ready(), 'X', { 1: '' })
  assert.equal(blank.ok, false)
  assert.match(blank.ok ? '' : blank.reason, /Dòng 1 chưa nhập số lượng đạt/)
  assert.equal(inspectionPayload(ready(), 'X', {}).ok, false, 'chưa chạm vào ô nào')
  assert.equal(inspectionPayload(ready(), 'X', { 1: 'abc' }).ok, false)
  assert.equal(inspectionPayload(ready(), 'X', { 1: '-1' }).ok, false)
  assert.equal(inspectionPayload(ready(), 'X', { 1: '100,5' }).ok, false)
  for (const [typed, sent] of [['0', '0'], ['80', '80'], ['100', '100'], ['99,5', '99.5']]) {
    const r = inspectionPayload(ready(), 'X', { 1: typed })
    assert.deepEqual(r, { ok: true, stockDocumentRowVersion: 3, lines: [{ stockLineNo: 1, acceptedQty: sent, itemId: 'a', receivedQty: '100' }] }, typed)
  }
})

test('R22 P0: phản hồi của phiếu khác (mở biên bản phiếu Y trong lúc phiếu X đang tải) không dùng để lưu', () => {
  assert.equal(inspectionPayload(ready(), 'Y', { 1: '100' }).ok, false)
  assert.equal(fillAllAccepted(ready(), 'Y'), null)
})

test('R22 P0: nhiều dòng phải nhập đủ; vật tư chưa đọc được đơn vị thì chưa lưu', () => {
  const two = ready([{ lineNo: 1, itemId: 'a', quantity: '100' }, { lineNo: 2, itemId: 'b', quantity: '40' }])
  const r = inspectionPayload(two, 'X', { 1: '100' })
  assert.match(r.ok ? '' : r.reason, /Dòng 2 chưa nhập/)
  assert.equal(inspectionPayload(two, 'X', { 1: '100', 2: '0' }).ok, true)
  const unknown: InspLoad = { ...two, items: [items[0]] } as InspLoad
  assert.match((r => r.ok ? '' : r.reason)(inspectionPayload(unknown, 'X', { 1: '100', 2: '40' })), /vật tư, đơn vị của dòng 2/)
  assert.equal(inspectionPayload(ready([]), 'X', {}).ok, false, 'phiếu không có dòng')
})

test('R22: "Điền đạt toàn bộ" chỉ điền khi đã xem đủ dòng của đúng phiếu; vẫn phải bấm Lưu', () => {
  assert.deepEqual(fillAllAccepted(ready(), 'X'), { 1: '100' })
  assert.equal(fillAllAccepted(loadError('X', new Error('x')), 'X'), null)
  assert.equal(fillAllAccepted({ state: 'loading', receiptId: 'X' }, 'X'), null)
})

test('R22: tải lại giữ số đã nhập của dòng còn nguyên, bỏ số của dòng đã đổi số nhận hoặc vật tư', () => {
  const before = ready([{ lineNo: 1, itemId: 'a', quantity: '100' }, { lineNo: 2, itemId: 'b', quantity: '40' }], 3)
  const after = ready([{ lineNo: 1, itemId: 'a', quantity: '100' }, { lineNo: 2, itemId: 'b', quantity: '30' }], 4)
  assert.deepEqual(keepTyped(before, after, { 1: '80', 2: '40' }), { 1: '80' })
  // Lần đầu tải lỗi rồi tải lại được: giữ số đã nhập (nếu có) cho các dòng hiện có.
  assert.deepEqual(keepTyped(loadError('X', new Error('x')), after, { 1: '80' }), { 1: '80' })
})

test('R22: số nhận có nhóm nghìn, lẻ thập phân: điền đạt toàn bộ rồi gửi đúng số nhận', () => {
  const big = ready([{ lineNo: 1, itemId: 'a', quantity: '1500.25' }])
  const all = fillAllAccepted(big, 'X')
  assert.deepEqual(all, { 1: '1.500,25' })
  const r = inspectionPayload(big, 'X', all!)
  assert.deepEqual(r.ok && r.lines[0].acceptedQty, '1500.25')
})
