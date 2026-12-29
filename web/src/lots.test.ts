import assert from 'node:assert/strict'
import { test } from 'node:test'
import { formatLots, lotTotal, parseDay, parseLots } from './lots.ts'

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
