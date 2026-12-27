import { test } from 'node:test'
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { releaseKept, runForm, totalOf, type FormDefinition, type Row } from './formcalc.ts'

const json = <T>(path: string) => JSON.parse(readFileSync(new URL(path, import.meta.url), 'utf8').replace(/^\uFEFF/, '')) as T
const forms = json<FormDefinition[]>('../../src/Hak.Application/Forms/forms.json'), form = (no: string) => forms.find(f => f.no === no)!
interface Case { name: string; form: string; decimals: number; header: Row; lines: Row[]; expectHeader: Row; expectLines: Row[] }

test('phép tính trên màn ra cùng số với máy chủ trên bộ ca dùng chung', () => {
  const cases = json<Case[]>('../../tests/form-cases.json')
  assert.ok(cases.length >= 11)
  for (const c of cases) {
    const before = JSON.stringify([c.header, c.lines]), r = runForm(form(c.form), c.header, c.lines, c.decimals)
    for (const [k, v] of Object.entries(c.expectHeader)) assert.equal(r.header[k] ?? null, v, `${c.name}: ${k}`)
    c.expectLines.forEach((l, i) => { for (const [k, v] of Object.entries(l)) assert.equal(r.lines[i][k] ?? null, v, `${c.name}: dòng ${i + 1}, ${k}`) })
    assert.equal(JSON.stringify([c.header, c.lines]), before, c.name)
  }
})

test('tổng bỏ ô trống, không có số nào thì trống', () => {
  assert.equal(totalOf([{ a: '0.1' }, { a: null }, { a: '0.2' }], 'a'), '0.3'); assert.equal(totalOf([{ a: '' }], 'a'), null)
})

test('mở lại thẻ quầy hàng: tiền bán đúng bằng số tính thì tính lại khi sửa, số gõ tay thì giữ', () => {
  const f = form('02-BH'), head = { price: '1000' }, stored = [{ sold: '3', soldAmount: '3000' }, { sold: '2', soldAmount: '1500' }], open = releaseKept(f, head, stored, 0)
  assert.deepEqual(open.map(l => l.soldAmount), [null, '1500'])
  assert.deepEqual(runForm(f, head, [{ ...open[0], sold: '5' }, open[1]], 0).lines.map(l => l.soldAmount), ['5000', '1500'])
})
