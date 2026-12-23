import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import test from 'node:test'
import { canStep, isTime, periodName, TAX_FORMS, taxPeriods, vnMoment } from './taxlib.ts'

test('kỳ khai: tháng, quý, năm đúng ngày đầu và ngày cuối', () => {
  const p = taxPeriods(2028, false)
  assert.equal(p.length, 16)
  assert.deepEqual([p[1].from, p[1].to], ['2028-02-01', '2028-02-29'])
  assert.deepEqual([p[14].label, p[14].from, p[14].to], ['Quý 3/2028', '2028-07-01', '2028-09-30'])
  assert.deepEqual(taxPeriods(2026, true).map(x => [x.from, x.to]), [['2026-01-01', '2026-12-31']])
  assert.equal(periodName('2026-07-01', '2026-09-30'), 'Quý 3/2026')
  assert.equal(periodName('2026-01-01', '2026-12-31'), 'Cả năm 2026')
})
test('từng bước cần đúng trạng thái và đúng quyền của bước đó', () => {
  const having = (...p: string[]) => (x: string) => p.includes(x)
  assert.ok(canStep('review', 'Draft', having('tax.review')))
  assert.ok(!canStep('review', 'Draft', having('tax.prepare', 'tax.approve', 'tax.result')))
  assert.ok(!canStep('review', 'Reviewed', having('tax.review')))
  assert.ok(canStep('return', 'Approved', having('tax.approve')) && !canStep('return', 'Submitted', having('tax.approve')))
  assert.ok(!canStep('save', 'Submitted', having('config.manage')) && canStep('submit', 'Approved', having('config.manage')))
  assert.ok(!canStep('export', 'Cancelled', having('tax.export')) && !canStep('supplement', 'Submitted', having('tax.prepare')))
  for (const s of ['save', 'review', 'approve', 'submit', 'export', 'ledger'] as const) assert.ok(!canStep(s, 'Draft', having('report.view')), s)
})
test('mã mẫu trên màn khớp danh mục của máy chủ', () => {
  const file = (n: string) => JSON.parse(readFileSync(new URL(`../../src/Hak.Application/Tax/Forms/${n}.json`, import.meta.url), 'utf8').replace(/^\uFEFF/, ''))
  for (const f of TAX_FORMS) for (const c of ['TT80', 'TT89']) { const d = file(`${f.code.replace('/', '-')}-${c}`); assert.equal(d.code, f.code); assert.equal(d.periodKinds.includes('Year'), f.yearly) }
})
test('thời điểm ghi kết quả theo giờ Việt Nam', () => {
  assert.equal(new Date(vnMoment('2026-07-20', '08:30')).toISOString(), '2026-07-20T01:30:00.000Z')
  assert.ok(isTime('23:59') && !isTime('24:00') && !isTime('8:30'))
})
