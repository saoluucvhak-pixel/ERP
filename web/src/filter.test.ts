import { test } from 'node:test'
import assert from 'node:assert/strict'
import { compareDecimal, datePresets, fold, inRange, matchesQuery, overlaps, parseAmount, parseQuery } from './filter.ts'

test('fold bỏ dấu và hoa thường', () => {
  assert.equal(fold('Khách Hàng Đại Hiệp'), 'khach hang dai hiep')
})

test('nhiều từ phải cùng có (và), không phụ thuộc dấu', () => {
  assert.ok(matchesQuery('CTR-SAL-2026-00001 Hợp đồng dăm gỗ Khách hàng A', null, 'dam go khach'))
  assert.ok(!matchesQuery('CTR-SAL-2026-00001 Hợp đồng dăm gỗ', null, 'dam giay'))
})

test('cụm trong ngoặc kép giữ nguyên thứ tự', () => {
  assert.ok(matchesQuery('Máy nghiền dăm', null, '"nghien dam"'))
  assert.ok(!matchesQuery('Máy nghiền dăm', null, '"dam nghien"'))
})

test('điều kiện số tiền với đơn vị k, tr, ty', () => {
  assert.deepEqual(parseAmount('>500tr'), { op: '>', value: '500000000' })
  assert.deepEqual(parseAmount('<=2ty'), { op: '<=', value: '2000000000' })
  assert.deepEqual(parseAmount('>=1,5tr'), { op: '>=', value: '1500000' })
  assert.equal(parseAmount('500tr'), null)
  assert.ok(matchesQuery('hợp đồng', 1_800_000_000, '>1ty hop dong'))
  assert.ok(!matchesQuery('hợp đồng', 900_000_000, '>1ty'))
  assert.ok(!matchesQuery('hợp đồng', null, '>1ty'), 'không có số tiền thì không khớp điều kiện số')
})

test('truy vấn rỗng khớp tất cả', () => {
  assert.ok(matchesQuery('bất kỳ', null, '   '))
  assert.deepEqual(parseQuery(''), { words: [], amounts: [] })
})

test('mốc ngày nhanh theo lịch địa phương (20/10/2026 là thứ Ba)', () => {
  const p = Object.fromEntries(datePresets(new Date(2026, 9, 20)).map(x => [x.key, x]))
  assert.deepEqual([p.today.from, p.today.to], ['2026-10-20', '2026-10-20'])
  assert.deepEqual([p.week.from, p.week.to], ['2026-10-19', '2026-10-20'])
  assert.deepEqual([p.month.from, p.month.to], ['2026-10-01', '2026-10-20'])
  assert.deepEqual([p.lastmonth.from, p.lastmonth.to], ['2026-09-01', '2026-09-30'])
  assert.deepEqual([p.quarter.from, p.quarter.to], ['2026-10-01', '2026-10-20'])
  assert.deepEqual([p.year.from, p.year.to], ['2026-01-01', '2026-10-20'])
  assert.deepEqual([p.all.from, p.all.to], ['', ''])
})

test('tháng trước của tháng Giêng là tháng 12 năm trước', () => {
  const p = Object.fromEntries(datePresets(new Date(2027, 0, 5)).map(x => [x.key, x]))
  assert.deepEqual([p.lastmonth.from, p.lastmonth.to], ['2026-12-01', '2026-12-31'])
})

test('inRange: gồm cả hai đầu, bỏ trống một đầu là không giới hạn', () => {
  const r = { from: '2026-10-01', to: '2026-10-20' }
  assert.ok(inRange(r, '2026-10-01') && inRange(r, '2026-10-20') && inRange(r, '2026-10-19T08:00:00Z'))
  assert.ok(!inRange(r, '2026-09-30') && !inRange(r, '2026-10-21') && !inRange(r, null))
  assert.ok(inRange({ from: '', to: '' }, '1999-01-01'))
  assert.ok(inRange({ from: '2026-10-01', to: '' }, '2030-01-01'))
})

test('overlaps: khoảng hiệu lực giao với khoảng lọc', () => {
  const r = { from: '2026-10-01', to: '2026-10-20' }
  assert.ok(overlaps(r, '2026-01-01', '2026-12-31'))
  assert.ok(overlaps(r, '2026-10-20', '2026-11-30'))
  assert.ok(!overlaps(r, '2026-10-21', '2026-11-30'))
  assert.ok(!overlaps(r, '2026-01-01', '2026-09-30'))
})

test('ô tìm theo số tiền: dấu chấm nhóm ba là ngăn nghìn như mọi ô tiền', () => {
  assert.deepEqual(parseAmount('>1.500'), { op: '>', value: '1500' })
  assert.deepEqual(parseAmount('>=1.500.000'), { op: '>=', value: '1500000' })
  assert.deepEqual(parseAmount('=1.234.567,5'), { op: '=', value: '1234567.5' })
  assert.deepEqual(parseAmount('<1.5tr'), { op: '<', value: '1500000' })
  assert.deepEqual(parseAmount('<1,125ty'), { op: '<', value: '1125000000' })
  assert.equal(parseAmount('>1.2.3'), null)
})

test('ngưỡng tiền chính xác: 1.001.000 đồng với 1.001tr (không qua số thực)', () => {
  for (const amount of ['1001000', 1001000]) {
    assert.ok(matchesQuery('x', amount, '=1.001tr'))
    assert.ok(matchesQuery('x', amount, '=1,001tr'))
    assert.ok(matchesQuery('x', amount, '<=1.001tr'))
    assert.ok(matchesQuery('x', amount, '>=1.001tr'))
    assert.ok(!matchesQuery('x', amount, '>1.001tr'))
    assert.ok(!matchesQuery('x', amount, '<1.001tr'))
  }
  assert.deepEqual(parseAmount('=1.001tr'), { op: '=', value: '1001000' })
  assert.deepEqual(parseAmount('=0,0015k'), { op: '=', value: '1.5' })
  assert.ok(matchesQuery('x', '1234567.5', '=1.234.567,5'))
  assert.ok(matchesQuery('x', '1234567.5000', '=1.234.567,5'), 'số 0 cuối không làm lệch')
  assert.ok(!matchesQuery('x', '1234567.4999', '>=1.234.567,5'))
})

test('ngưỡng tiền: mọi giá trị 0,001 đến 9,999 với k, tr, ty đều khớp dấu bằng', () => {
  const missed: string[] = []
  for (const [unit, mul] of [['k', 1_000n], ['tr', 1_000_000n], ['ty', 1_000_000_000n]] as const)
    for (let i = 1; i <= 9999; i++) {
      const typed = `${Math.floor(i / 1000)},${String(i % 1000).padStart(3, '0')}${unit}`, exact = (BigInt(i) * mul / 1000n).toString()
      if (!matchesQuery('x', exact, `=${typed}`)) missed.push(typed)
    }
  assert.deepEqual(missed, [])
})

test('so sánh chuỗi thập phân', () => {
  assert.equal(compareDecimal('0.1', '0.10'), 0)
  assert.equal(compareDecimal('-5', '0'), -1)
  assert.equal(compareDecimal('99999999999999999999.0001', '99999999999999999999'), 1)
  assert.equal(compareDecimal('abc', '1'), null)
})
