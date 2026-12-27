import test from 'node:test'
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { planTable, STANDARD } from './printlayout.ts'
import { columnLabel } from './tablehead.ts'
import { depreciationColumns, formLine, formNote, formNumber, materialColumns, totalRow, VOUCHER_FORMS, voucherForm, type FormTable } from './voucherforms.ts'

const tables = (no: string) => { const f = voucherForm(no); return [...f.parts, ...(f.tail?.parts ?? [])].filter((p): p is FormTable => typeof p !== 'string') }

test('đủ 33 mẫu của Phụ lục I, không trùng số hiệu; máy chủ khai cùng danh sách', () => {
  const range = (group: string, n: number) => Array.from({ length: n }, (_, i) => `${String(i + 1).padStart(2, '0')}-${group}`)
  const want = [...range('LĐTL', 8), ...range('VT', 7), ...range('BH', 2), ...range('TT', 9).flatMap(x => (x === '08-TT' ? ['08a-TT', '08b-TT'] : [x])), ...range('TSCĐ', 6)]
  assert.deepEqual(VOUCHER_FORMS.map(f => f.no).sort(), want.sort())
  const server = readFileSync(new URL('../../src/Hak.Application/Printing/PrintTemplateService.cs', import.meta.url), 'utf8')
  const listed = [...server.matchAll(/^ {8}\("(\d\d[ab]?-[^"]+)", "/gm)].map(m => m[1])
  assert.deepEqual([...listed, '01-TT', '02-TT', '01-VT', '02-VT'].sort(), want.sort())
})

test('ký hiệu cột không trùng, dòng cộng và dòng có sẵn không dài hơn số cột, ô chữ của dòng cộng chỉ là nhãn hoặc x', () => {
  for (const f of VOUCHER_FORMS) for (const t of tables(f.no)) {
    const letters = t.columns.map(c => c.letter)
    assert.equal(new Set(letters).size, letters.length, f.no); assert.ok(letters.every(Boolean), f.no)
    assert.ok((t.total?.length ?? 0) <= t.columns.length, f.no)
    if (Array.isArray(t.blank)) assert.ok(t.blank.every(r => r.length <= t.columns.length), f.no)
    for (const v of t.total ?? []) assert.match(v ?? 'x', /^(x|Cộng:?)$/, f.no)
  }
})

test('mỗi mẫu in vừa một phần cột trên khổ A4, chữ từ 9 pt', () => {
  for (const f of VOUCHER_FORMS) for (const t of tables(f.no)) {
    const plan = planTable(t.columns.map(c => ({ header: columnLabel(c), numeric: c.numeric })), Array.isArray(t.blank) ? t.blank.map(r => r.map(v => v ?? '')) : [], { ...STANDARD, orientation: f.wide ? 'landscape' : 'auto' })
    assert.equal(plan.parts.length, 1, f.no); assert.ok(plan.fontSize >= 9, f.no)
  }
})

test('không mẫu nào nhắc tới Công báo', () => assert.doesNotMatch(JSON.stringify(VOUCHER_FORMS), /công báo/i))

test('tách dòng mẫu: chỗ trống cuối dòng kéo hết dòng, ngày in theo ngày tháng năm, giá trị trống coi như chưa có', () => {
  assert.deepEqual(formLine('Số tiền: {a} (Viết bằng chữ): {b}', { a: '5 đồng' }), [{ text: 'Số tiền: ' }, { text: '', value: '5 đồng' }, { text: ' (Viết bằng chữ): ' }, { text: '', blank: 'dài' }])
  assert.deepEqual(formLine('số {a} ngày {b:ngay} của {c}', { a: ' ', b: '2026-03-05', c: null }), [{ text: 'số ' }, { text: '', blank: 'ngắn' }, { text: ' ngày ' }, { text: '', value: '05 tháng 03 năm 2026' }, { text: ' của ' }, { text: '', blank: 'dài' }])
  assert.equal(formLine('ngày {b:ngay}', {})[1].blank, 'ngày')
  assert.deepEqual(formLine('Chúng tôi gồm:', {}), [{ text: 'Chúng tôi gồm:' }])
})

test('dòng cộng chỉ cộng cột mà mọi dòng đều có số', () => {
  const [t] = tables('06-VT')
  assert.deepEqual(totalRow(t, t.columns, [['1', 'A', null, 'kg', '2', '10', '20'], ['2', 'B', null, 'kg', '1', '5', '5']]), [null, 'Cộng', 'x', 'x', 'x', 'x', '25'])
  assert.equal(totalRow(t, t.columns, [['1', 'A', null, 'kg', '2', '10', '20'], ['2', 'B', null, 'kg', '1', null, null]])![6], null)
  assert.equal(totalRow(t, t.columns, [])![6], null)
})

test('ký hiệu mẫu chỉ in khi năm theo Thông tư 99 và công ty giữ ô ký của mẫu', () => {
  assert.equal(formNumber('01-TT', 'TT99', false)![0], 'Mẫu số 01-TT'); assert.equal(formNote('01-TT', 'TT99', false), '')
  for (const [regime, own] of [['TT133', false], [null, false], ['TT99', true]] as const) { assert.equal(formNumber('01-TT', regime, own), null); assert.match(formNote('01-TT', regime, own), /^Mẫu (in nội bộ|của công ty)/) }
})

test('cột của bảng phân bổ theo tài khoản công ty', () => {
  assert.deepEqual(materialColumns([{ code: '1521', prepaid: false }, { code: '2421', prepaid: true }]).map(c => [c.letter, columnLabel(c), c.group ?? '']), [['A', 'STT', ''], ['B', 'Đối tượng sử dụng (Ghi Nợ các TK)', ''], ['1', 'Giá hạch toán', 'Tài khoản 1521'], ['2', 'Giá thực tế', 'Tài khoản 1521'], ['3', 'Tài khoản 2421', '']])
  const dep = depreciationColumns([{ code: '6274', name: 'Xưởng 1' }, { code: '6274', name: 'Xưởng 2' }, { code: '6424', name: 'Văn phòng' }]).slice(5)
  assert.deepEqual(dep.map(c => [c.letter, columnLabel(c), c.group ?? '']), [['4', 'Xưởng 1', 'TK 6274'], ['5', 'Xưởng 2', 'TK 6274'], ['6', 'TK 6424 Văn phòng', '']])
})
