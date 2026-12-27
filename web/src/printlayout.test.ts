import test from 'node:test'
import assert from 'node:assert/strict'
import { MIN_FONT, STANDARD, cssText, moneyUnit, pageName, planTable, usableWidth } from './printlayout.ts'

const money = (n: number) => Array.from({ length: n }, (_, i) => ({ header: `Số ${i + 1}`, numeric: true }))
const row = (n: number) => ['CT0001', 'Bán hàng cho khách', ...Array.from({ length: n }, () => '1.234.567.890.123')]
const keys = [{ header: 'Số CT' }, { header: 'Diễn giải' }]

test('Bảng ít cột in khổ dọc, đúng cỡ chữ của mẫu', () =>
  assert.deepEqual(planTable([...keys, ...money(2)], [row(2)]), { orientation: 'portrait', fontSize: 10.5, parts: [[0, 1, 2, 3]] }))

test('Bảng rộng chuyển khổ ngang trước khi thu nhỏ chữ', () => {
  const p = planTable([...keys, ...money(5)], [row(5)])
  assert.equal(p.orientation, 'landscape'); assert.equal(p.parts.length, 1); assert.ok(p.fontSize >= MIN_FONT)
})

test('Quá rộng thì tách nhóm cột, lặp cột khóa, đủ mọi cột đúng một lần, chữ không dưới 9 pt', () => {
  const n = 16, p = planTable([...keys, ...money(n)], [row(n)])
  assert.ok(p.parts.length >= 2); assert.equal(p.fontSize, MIN_FONT)
  for (const part of p.parts) assert.deepEqual(part.slice(0, 2), [0, 1])
  assert.deepEqual(p.parts.flatMap(x => x.slice(2)), Array.from({ length: n }, (_, i) => i + 2))
})

test('Có cột ngắt định sẵn thì tách đúng ở đó; một phần không đủ chỗ thì tách như thường', () => {
  assert.deepEqual(planTable([...keys, ...money(14)], [row(14)], STANDARD, 9).parts.map(x => x.length), [9, 9])
  const far = planTable([...keys, ...money(16)], [row(16)], STANDARD, 17); assert.deepEqual(far.parts, planTable([...keys, ...money(16)], [row(16)]).parts)
  assert.equal(planTable([...keys, ...money(2)], [row(2)], STANDARD, 3).parts.length, 1)
})

test('Mẫu ấn định khổ dọc thì giữ khổ dọc, tách cột nếu cần', () => {
  const p = planTable([...keys, ...money(8)], [row(8)], { ...STANDARD, orientation: 'portrait' })
  assert.equal(p.orientation, 'portrait'); assert.ok(p.parts.length > 1)
})

test('Khổ A3 rộng hơn A4; một cột quá dài vẫn có một phần riêng', () => {
  assert.ok(usableWidth('A3', 'landscape') > usableWidth('A4', 'landscape')); assert.equal(pageName('A3', 'landscape'), 'a3-landscape')
  assert.deepEqual(planTable([{ header: 'x'.repeat(400) }], []).parts, [[0]])
})

test('Đơn vị đọc số tiền theo loại tiền; chữ ở lề không phá CSS', () => {
  assert.equal(moneyUnit('VND', 'Việt Nam Đồng'), 'đồng'); assert.equal(moneyUnit('USD', 'Đô la Mỹ'), 'Đô la Mỹ'); assert.equal(moneyUnit('USD', null), 'USD')
  assert.equal(cssText('a"} body{x\\'), '"a } body{x "')
})
