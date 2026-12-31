import assert from 'node:assert/strict'
import { test } from 'node:test'
import { fillLots, formatLots, lineLots, lotOptionsText, lotPlaceholder, lotTotal, parseDay, parseLots, tracksLots, typedQuantity } from './lots.ts'

test('lô: mã, số lượng, ngày sản xuất, hạn dùng; trống là để máy chủ tự chọn', () => {
  assert.deepEqual(parseLots('', false), { lots: [] })
  const r = parseLots('A01: 60: 01/01/2026: 01/03/2027; B02: 40,5', false)
  assert.ok('lots' in r)
  assert.deepEqual(r.lots, [{ code: 'A01', quantity: '60', manufacturedDate: '2026-01-01', expiryDate: '2027-03-01' }, { code: 'B02', quantity: '40.5', manufacturedDate: null, expiryDate: null }])
  assert.equal(lotTotal(r.lots), 100.5)
  assert.equal(formatLots(r.lots, false), 'A01: 60: 01/01/2026: 01/03/2027; B02: 40,5')
})

test('lô sai dạng, trùng mã, ngày sai thì báo rõ', () => {
  assert.ok('error' in parseLots('A01', false))
  assert.ok('error' in parseLots('A01: 0', false))
  assert.ok('error' in parseLots('A01: 1; a01: 2', false))
  assert.match((parseLots('A01: 1: 31/02/2026', false) as { error: string }).error, /ngày sản xuất/)
  assert.equal(parseDay('2026-12-31'), '2026-12-31')
  assert.equal(parseDay('1/2/2026'), '2026-02-01')
  assert.equal(parseDay('32/1/2026'), null)
})

test('số sê-ri: mỗi số một đơn vị, không trùng', () => {
  const r = parseLots('S1, S2\nS3', true)
  assert.ok('lots' in r)
  assert.deepEqual(r.lots.map(l => [l.code, l.quantity]), [['S1', '1'], ['S2', '1'], ['S3', '1']])
  assert.equal(formatLots(r.lots, true), 'S1, S2, S3')
  assert.ok('error' in parseLots('S1, s1', true))
})

test('ô lô ở màn khác: vật tư thường không gửi gì, gõ sai báo kèm tên dòng, tổng phải bằng số lượng', () => {
  const lot = { tracksLot: true }, serial = { tracksSerial: true }
  assert.equal(lineLots('A01: 5', {}, '5', 'issue', 'Dòng 1'), null)                 // vật tư thường: bỏ qua ô, không đổi gì
  assert.equal(lineLots('', null, '5', 'return', 'Dòng 1'), null)
  assert.equal(tracksLots(lot) && tracksLots(serial) && !tracksLots({}), true)
  assert.deepEqual(lineLots('A01: 3; B02: 2', lot, '5', 'issue', 'Dòng 1'), [{ code: 'A01', quantity: '3', manufacturedDate: null, expiryDate: null }, { code: 'B02', quantity: '2', manufacturedDate: null, expiryDate: null }])
  assert.throws(() => lineLots('A01: 3', lot, '5', 'issue', 'Dòng 1'), /Dòng 1: tổng theo lô là 3, khác số lượng 5/)
  assert.throws(() => lineLots('A01: ba', lot, '3', 'issue', 'Dòng 2'), /Dòng 2: Lô A01: số lượng không hợp lệ/)   // gõ sai không coi là trống
  assert.equal(lineLots('', lot, '5', 'issue', 'Dòng 1'), null)                      // lô để trống: lúc ghi sổ tự chọn lô hạn gần nhất
  assert.equal(lineLots('', lot, '5', 'return', 'Dòng 1'), null)                     // trả hàng để trống: máy chủ lấy theo chứng từ gốc
  assert.throws(() => lineLots('', serial, '2', 'issue', 'Dòng 1'), /ghi số sê-ri/)  // xuất theo số sê-ri: bắt buộc
  assert.throws(() => lineLots('', lot, '2', 'receipt', 'Thành phẩm'), /mã lô/)       // nhập thành phẩm theo lô: bắt buộc
  assert.deepEqual(lineLots('S1, S2', serial, '2', 'issue', 'Dòng 1')?.map(l => l.code), ['S1', 'S2'])
  assert.throws(() => lineLots('S1', serial, '2', 'issue', 'Dòng 1'), /khác số lượng 2/)
  assert.deepEqual(lineLots('L9: 2,5', lot, null, 'receipt', 'Phế liệu')?.map(l => l.quantity), ['2.5'])   // chưa biết số lượng thì máy chủ kiểm tổng
})

test('gợi ý lô còn trả được: hiện dạng chữ, điền lần lượt đến đủ số lượng', () => {
  const options = [{ code: 'A', quantity: '3' }, { code: 'B', quantity: '2.5' }]
  assert.equal(lotOptionsText(options, false), 'A (3), B (2,5)')
  assert.equal(fillLots(options, '4', false), 'A: 3; B: 1')
  assert.equal(fillLots(options, '2', false), 'A: 2')
  assert.equal(fillLots(options, null, false), 'A: 3; B: 2,5')
  assert.equal(fillLots(options, '9', false), 'A: 3; B: 2,5')                       // thiếu thì lấy hết phần có, máy chủ báo
  const serials = [{ code: 'S1', quantity: '1' }, { code: 'S2', quantity: '1' }, { code: 'S3', quantity: '1' }]
  assert.equal(lotOptionsText(serials, true), 'S1, S2, S3')
  assert.equal(fillLots(serials, '2', true), 'S1, S2')
  assert.match(lotPlaceholder(false, 'receipt'), /L01: 60/)
  assert.equal(lotPlaceholder(true, 'return'), 'S001, S002')
  assert.equal(typedQuantity('1.200'), '1200')
  assert.equal(typedQuantity('ba'), null)
  assert.equal(typedQuantity(''), null)
})
