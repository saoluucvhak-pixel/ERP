import test from 'node:test'
import assert from 'node:assert/strict'
import { fxExport, type FxExplanation, type FxExplainRow } from './fxreport.ts'

const row = (p: Partial<FxExplainRow>): FxExplainRow => ({ kind: 'Receipt', journalLineId: null, accountCode: '131', partnerCode: 'KH', originNumber: 'HD1', date: '2026-01-05', dueDate: null, currency: 'USD', foreign: '40', bookRate: '25000', before: '1000000', rate: '25200', after: '1008000', discount: '0', difference: '8000', reversal: false, voucherId: null, voucherNumber: 'BC1', note: null, ...p })
const base: FxExplanation = { from: '2026-01-01', to: '2026-01-31', functionalCurrency: 'VND', rows: [row({}), row({ currency: 'EUR', foreign: '60', difference: '-6000' })], totals: [], realizedGain: '8000', realizedLoss: '6000', unrealizedGain: '0', unrealizedLoss: '0', net: '2000',
  excluded: [], revaluedAtEnd: true, missing: [], roundings: [], checks: [{ name: 'Đã thực hiện', accounts: ['515'], explained: '2000', ledger: '2000', difference: '0', other: '0', otherEntries: [], closed: '0' }], sources: [] }

test('Dòng cộng chỉ cộng chênh lệch, không cộng nguyên tệ khác loại', () => {
  const o = fxExport(base), at = (h: string) => o.columns.findIndex(c => c.header === h)
  assert.equal(o.totals[0][at('Chênh lệch')], '2000'); assert.equal(o.totals[0][at('Nguyên tệ')], null); assert.deepEqual(o.warnings, [])
  assert.deepEqual(o.sections.map(s => s.name), ['Đối chiếu sổ cái'])
})
test('Lệch sổ hoặc còn khoản chưa đánh giá thì cảnh báo ở cả tệp và bản in', () => {
  const o = fxExport({ ...base, checks: [{ ...base.checks[0], difference: '5' }], missing: [{ accountCode: '131', partnerCode: 'B', originNumber: 'HD2', currency: 'EUR', foreign: '100', book: '2700000' }] })
  assert.equal(o.warnings.length, 2); assert.match(o.warnings[0], /lệch 5/); assert.match(o.warnings[1], /1 khoản/)
})
