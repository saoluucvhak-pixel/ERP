import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import test from 'node:test'
import type { FormDefinition } from './formcalc.ts'
import { blankTyped, excelNumber, fileDifferences, fileFields, fileTyped, fromTyped, isBlankLine, isEditable, readFileLines, toTyped, type FormSetup } from './recordinput.ts'

const forms = JSON.parse(readFileSync(new URL('../../src/Hak.Application/Forms/forms.json', import.meta.url), 'utf8')) as FormDefinition[]
const form = (no: string) => forms.find(f => f.no === no)!
const setup: FormSetup = { forms, decimals: 0, functionalCurrency: 'VND', currencies: ['USD'], partners: [], employees: [{ id: 'e1', code: 'NV01', name: 'Người thử một' }, { id: 'e2', code: 'NV02', name: 'Người thử hai' }], items: [{ id: 'i1', code: 'VT01', name: 'Vật tư thử', unit: 'kg' }], assets: [], cashAccounts: [] }

test('ô gõ tay: số Việt Nam đổi đúng hai chiều, ô sai được nêu tên, ô trống không thành 0', () => {
  const def = form('07-TT'), typed = toTyped(def.lines, { name: 'Vàng thử', unit: 'chỉ', quantity: '1.125', price: '9250000', amount: null })
  assert.equal(typed.quantity, '1,125'); assert.equal(typed.price, '9.250.000'); assert.equal(typed.amount, '')
  assert.deepEqual(fromTyped(def.lines, typed), { row: { name: 'Vàng thử', unit: 'chỉ', quantity: '1.125', price: '9250000' }, bad: [] })
  assert.deepEqual(fromTyped(def.lines, { ...typed, quantity: '12a' }).bad, ['Số lượng'])
  assert.ok(isBlankLine(def.lines, blankTyped(def.lines))); assert.ok(!isBlankLine(def.lines, typed))
})

test('mọi mẫu có dòng: đọc lại được tệp mẫu của chính nó, không cột nào bị nhận nhầm', () => {
  for (const def of forms.filter(f => f.lines.length)) {
    const names = fileFields(def).map(f => f.label), read = readFileLines([names, names.map(() => 'x')], def, setup)
    assert.deepEqual(read?.fields.map(f => f.label), names, def.no); assert.deepEqual([read.missing, read.unknown], [[], []], def.no)
    assert.ok(def.lines.some(isEditable), def.no)
  }
})

test('tệp Excel tiền thưởng: tìm nhân viên theo mã, dừng ở dòng Cộng, báo mã lạ và số sai', () => {
  const def = form('02-LĐTL'), file = readFileLines([['Bảng thưởng'], ['STT', 'Mã nhân viên', 'Xếp loại', 'Tiền thưởng'], ['1', 'NV01', 'A', '1.500.000'], ['2', 'NV99', 'B', 'abc'], ['', '', '', ''], ['Cộng', '', '', '9']], def, setup)!
  assert.equal(file.rows.length, 2); assert.deepEqual(file.unknown, ['STT']); assert.deepEqual(file.missing, [])
  assert.equal(file.rows[0].cells.employee.value, 'e1'); assert.equal(fromTyped(def.lines, fileTyped(def, file.rows[0])).row.amount, '1500000')
  assert.ok(file.rows[1].error && file.rows[1].cells.employee.error && file.rows[1].cells.amount.error)
  assert.equal(readFileLines([['a', 'b'], ['1', '2']], def, setup), null)
})

test('ô số của tệp .xlsx giữ phần thập phân; chữ có dấu chấm hai cách hiểu thì phải chọn', () => {
  const def = form('07-TT'), head = ['Tên, loại, quy cách, phẩm chất', 'Đơn vị tính', 'Số lượng', 'Thành tiền']
  const cell = (q: string, dots?: 'thousand' | 'decimal') => readFileLines([head, ['Vàng thử', 'chỉ', q, '100']], def, setup, { dots })!.rows[0]
  assert.equal(excelNumber('35.125'), '35,125')
  assert.equal(fromTyped(def.lines, fileTyped(def, cell(excelNumber('35.125')))).row.quantity, '35.125')
  assert.ok(cell('35.125').cells.quantity.dotted)
  assert.equal(fromTyped(def.lines, fileTyped(def, cell('35.125', 'thousand'))).row.quantity, '35125'); assert.equal(fromTyped(def.lines, fileTyped(def, cell('35.125', 'decimal'))).row.quantity, '35.125')
})

test('cột duy nhất trùng dòng thì báo; số tính khác số của tệp thì nêu cả hai', () => {
  const pay = form('03-LĐTL'), twice = readFileLines([['Nhân viên', 'Hệ số lương'], ['NV01', '2'], ['NV01', '3']], pay, setup)!
  assert.match(twice.rows[1].cells.employee.error!, /trùng dòng 2/)
  const def = form('06-VT'), file = readFileLines([['Tên, quy cách, phẩm chất', 'Số lượng', 'Đơn giá', 'Thành tiền'], ['Củi thử', '2', '1.000.000', '1.900.000']], def, setup)!
  const diff = fileDifferences(def, file, {}, 0)
  if (def.formulas.find(f => f.set === 'amount')?.keep) assert.deepEqual(diff, []); else { assert.equal(diff.length, 1); assert.match(diff[0], /1\.900\.000.*2\.000\.000/) }
})
