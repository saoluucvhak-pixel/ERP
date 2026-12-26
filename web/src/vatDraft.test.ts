import test from 'node:test'
import assert from 'node:assert/strict'
import { applySuggestions } from './vatDraft.ts'

const s = (measure: string, vatRate: string | null, amount: string) => ({ measure, vatRate, notTaxed: vatRate == null, amount })
test('dự thảo GTGT: điền ô trống đúng chiều và thuế suất, giữ số đã gõ, thêm dòng còn thiếu, không thêm trùng', () => {
  const found = [s('OutputVat', '8.0000', '1600'), s('OutputVat', '10', '50'), s('OutputAmountBeforeVat', null, '700')]
  const lines = [{ code: 'A', label: 'x', amount: '', measure: 'OutputVat', rate: '8' }, { code: 'B', label: 'y', amount: '49', measure: 'OutputVat', rate: '10' }, { code: '', label: '', amount: '', measure: 'None', rate: '' }]
  const once = applySuggestions(lines, found, v => String(Number(v)))
  assert.deepEqual(once.map(l => [l.code, l.amount, l.measure]), [['A', '1600', 'OutputVat'], ['B', '49', 'OutputVat'], ['', '700', 'None']])
  assert.deepEqual(applySuggestions(once, found, v => String(Number(v))), once)
})

test('dự thảo GTGT: thuế suất gõ 8,5 hay 8.5 đều là 8,5%, không thành 85%', () => {
  for (const rate of ['8,5', '8.5']) assert.equal(applySuggestions([{ code: 'A', label: 'x', amount: '', measure: 'OutputVat', rate }], [s('OutputVat', '8.5', '1700')], v => v)[0].amount, '1700', rate)
  assert.equal(applySuggestions([{ code: 'A', label: 'x', amount: '', measure: 'OutputVat', rate: 'abc' }], [s('OutputVat', '8.5', '1700')], v => v)[0].amount, '')
})
