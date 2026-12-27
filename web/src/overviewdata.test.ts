import assert from 'node:assert/strict'
import test from 'node:test'
import { gapText, incomeRows, monthLabels, partialNote, type IncomeMonth, type OverviewData } from './overviewdata.ts'

const month = (m: number, v: string | null, state: IncomeMonth['state'] = 'Complete'): IncomeMonth => ({ year: 2027, month: m, from: '', to: '', revenue: v, netSales: v, cost: v === null ? null : '0', grossProfit: v, profit: v,
  state, form: 'B02-DNN', templateVersion: 1, templateVerified: true, missingLines: [] })
const fig = (total: string | null, known: string, excluded: string[] = []) => ({ total, known, excluded })

test('Tổng quan: nhãn tháng có năm khi niên độ vắt qua hai năm', () => {
  assert.deepEqual(monthLabels([{ year: 2027, month: 12 }, { year: 2028, month: 1 }]), ['12/27', '1/28'])
  assert.deepEqual(monthLabels([{ year: 2027, month: 1 }]), ['Th 1'])
})
test('Tổng quan: tháng thiếu mẫu vẫn có dòng, dòng cộng để trống và tổng tạm có nhãn riêng', () => {
  const gap = fig(null, '100', ['02/2027'])
  const d = { income: [month(1, '40'), month(2, null, 'NoTemplate'), month(3, '60')], incomeComplete: false, totals: { revenue: gap, netSales: gap, cost: gap, grossProfit: gap, profit: gap } } as unknown as OverviewData
  const rows = incomeRows(d)
  assert.deepEqual(rows[1], ['02/2027', null, null, null, null, null, 'chưa có mẫu B02-DNN'])
  assert.equal(rows[3][1], null)
  assert.deepEqual(rows[4].slice(0, 2), ['Tổng tạm (chưa đủ)', '100'])
  assert.equal(partialNote(gap), 'chưa gồm 02/2027')
  assert.equal(partialNote(fig('0', '0')), '')
})
test('Tổng quan: các tháng liền nhau thiếu cùng lý do gộp thành một khoảng', () => {
  const none = (m: number) => month(m, null, 'NoTemplate')
  assert.equal(gapText([1, 2, 3].map(none)), '01/2027 – 03/2027 chưa có mẫu B02-DNN')
  assert.equal(gapText([none(1), none(3)]), '01/2027 chưa có mẫu B02-DNN; 03/2027 chưa có mẫu B02-DNN')
  assert.equal(gapText([none(1), { ...month(2, null, 'Incomplete'), missingLines: ['20'] }]), '01/2027 chưa có mẫu B02-DNN; 02/2027 thiếu chỉ tiêu 20 của B02-DNN')
})
