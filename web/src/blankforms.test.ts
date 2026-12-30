import { test } from 'node:test'
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { BLANK_FORMS, blanksOf, templateKind } from './blankforms.ts'
import type { PrintData } from './printdata.ts'
import { planTable, STANDARD } from './printlayout.ts'
import { columnLabel } from './tablehead.ts'
import type { FormLine } from './voucherform.ts'

const data: PrintData = { type: 'voucher', id: '', factsFrozen: true, legacy: false, capturedAt: null, functionalCurrency: 'VND', functionalCurrencyName: 'Đồng', functionalCurrencyDecimals: 0, money: null, attachedCount: null, stockLines: null, valuesHidden: false, layout: STANDARD, layoutName: '', logo: null, personal: false,
  regime: 'TT99', debitAccounts: [], creditAccounts: [], facts: { company: { name: 'Công ty', taxCode: null, address: null }, partners: {}, payer: null, warehouses: {}, items: {}, accounts: {} } } as unknown as PrintData
const forms = Object.keys(BLANK_FORMS).map(no => ({ key: no, f: BLANK_FORMS[no](data) }))
const text = (l: FormLine) => (typeof l === 'string' ? l : `${l.label}: ${l.value}`)

test('đủ 33 mẫu của Phụ lục I; máy chủ khai cùng danh sách, mỗi mẫu có đúng một nút in trống', () => {
  const range = (group: string, n: number) => Array.from({ length: n }, (_, i) => `${String(i + 1).padStart(2, '0')}-${group}`)
  const want = [...range('LĐTL', 8), ...range('VT', 7), ...range('BH', 2), ...range('TT', 9).flatMap(x => (x === '08-TT' ? ['08a-TT', '08b-TT'] : [x])), ...range('TSCĐ', 6)]
  assert.equal(want.length, 33); assert.deepEqual(Object.keys(BLANK_FORMS), want); for (const { key, f } of forms) assert.equal(f.no, key)
  const server = readFileSync(new URL('../../src/Hak.Application/Printing/PrintTemplateService.cs', import.meta.url), 'utf8')
  const kinds = [...[...server.matchAll(/^ {8}\("(\d\d[ab]?-[^"]+)", "/gm)].map(m => m[1]), 'cash', 'stock']
  assert.deepEqual(kinds.flatMap(blanksOf).sort(), [...want].sort()); assert.equal(templateKind('02-VT'), 'stock')
})

test('mẫu trống không có số liệu, dấu NHÁP hay số 0; chỉ giữ chữ của mẫu', () => {
  for (const { key, f } of forms) {
    assert.equal(f.blank, true, key); assert.equal(f.stamp, undefined, key)
    const all = [f.date, ...[...f.refs, ...f.lines, ...f.after, ...(f.tail ?? [])].map(text)]
    for (const l of all) assert.doesNotMatch(l, /undefined|null|NaN|2026|Không đồng|(^|\s)0(\s|$)/, `${key}: ${l}`)
    for (const t of f.tables) for (const r of t.totals ?? []) for (const v of r) assert.match(v ?? 'x', /^(x|Cộng.*)$/, key)
    assert.doesNotMatch(JSON.stringify(f), /công báo/i, key); assert.ok(f.signers.length > 0, key)
  }
})

test('ký hiệu cột không trùng, mọi dòng đủ ô; bảng vừa một phần cột trên A4, chữ từ 9 pt', () => {
  for (const { key, f } of forms) for (const t of f.tables) {
    const letters = t.columns.map(c => c.letter)
    if (letters.some(Boolean)) { assert.ok(letters.every(Boolean), key); assert.equal(new Set(letters).size, letters.length, key) }
    for (const r of [...t.rows, ...(t.totals ?? [])]) assert.equal(r.length, t.columns.length, key)
    const plan = planTable(t.columns.map(c => ({ header: columnLabel(c), numeric: c.numeric })), t.rows.map(r => r.map(v => v ?? '')), { ...STANDARD, orientation: 'auto' })
    assert.equal(plan.parts.length, 1, key); assert.ok(plan.fontSize >= 9, key)
  }
})

test('mẫu theo bản gốc: cột 14 của bảng lương để mở, mức thưởng gồm ba cột, bốn dòng khấu hao', () => {
  const pick = (no: string) => BLANK_FORMS[no](data).tables[0]
  assert.equal(pick('01-LĐTL').columns.map(c => c.letter).join(' '), 'A B 1 2 3 4 5 6 7 8 9 10 11 12 13 14 15 16 17 C')
  assert.deepEqual(pick('02-LĐTL').columns.filter(c => c.group === 'Mức thưởng').map(c => c.letter), ['1', '2', 'D'])
  assert.deepEqual(pick('06-TSCĐ').rows.map(r => r[0]), ['1', '2', '3', '4']); assert.equal(pick('06-TSCĐ').columns.length, 15)
  assert.deepEqual(pick('08b-TT').rows[5].slice(0, 4), ['III', 'Chênh lệch (III = I - II)', 'x', 'x'])
})
