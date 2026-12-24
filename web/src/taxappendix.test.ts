import assert from 'node:assert/strict'
import { test } from 'node:test'
import { appendixCell, appendixRows, type AppendixSection } from './taxappendix.ts'

const col = (code: string, kind: string, total: string | null = null) => ({ code, label: code, kind, total, note: null })
const section: AppendixSection = { title: 'T', blank: null, lines: [], columns: [col('06', 'count'), col('07', 'text'), col('10', 'flag'), col('12', 'money', '26'), col('17', 'money', '31')],
  rows: [{ '06': 1, '07': 'A', '10': true, '12': '1500000', '17': null }, { '06': 2, '07': 'B', '10': false, '12': '0', '17': null }], totals: { '26': '1500000', '31': null } }

test('ô chưa có số để trống, số 0 vẫn hiện 0', () => {
  const [, , flag, income, charity] = section.columns
  assert.deepEqual([appendixCell(income, '0'), appendixCell(charity, null), appendixCell(income, '1500000'), appendixCell(flag, true), appendixCell(flag, false)], ['0', '', '1.500.000', 'x', ''])
})
test('dòng xuất có dòng tổng, tổng chưa có số là trống', () => {
  assert.deepEqual(appendixRows(section), [['1', 'A', 'x', '1500000', null], ['2', 'B', null, '0', null], [null, 'Tổng', null, '1500000', null]])
})
test('bảng không có dòng thì không xuất dòng tổng đơn độc; phần chỉ tiêu xuất theo mã', () => {
  assert.deepEqual(appendixRows({ ...section, rows: [] }), [])
  assert.deepEqual(appendixRows({ ...section, columns: [], lines: [{ code: '04', label: 'DT', amount: null, note: 'n' }] }), [['[04]', 'DT', null, 'n']])
})
