import { describe, expect, it } from 'vitest'
import { incomeRows, monthLabels, partialNote, type IncomeMonth, type OverviewData } from './overviewdata'

const month = (m: number, v: string | null, state: IncomeMonth['state'] = 'Complete'): IncomeMonth => ({ year: 2027, month: m, from: '', to: '', revenue: v, netSales: v, cost: v === null ? null : '0', grossProfit: v, profit: v,
  state, form: 'B02-DNN', templateVersion: 1, templateVerified: true, missingLines: [] })
const fig = (total: string | null, known: string, excluded: string[] = []) => ({ total, known, excluded })

describe('số liệu Tổng quan', () => {
  it('nhãn tháng có năm khi niên độ vắt qua hai năm', () => {
    expect(monthLabels([{ year: 2027, month: 12 }, { year: 2028, month: 1 }])).toEqual(['12/27', '1/28'])
    expect(monthLabels([{ year: 2027, month: 1 }])).toEqual(['Th 1'])
  })
  it('tháng thiếu mẫu vẫn có dòng, dòng cộng để trống và tổng tạm có nhãn riêng', () => {
    const gap = fig(null, '100', ['02/2027'])
    const d = { income: [month(1, '40'), month(2, null, 'NoTemplate'), month(3, '60')], incomeComplete: false, totals: { revenue: gap, netSales: gap, cost: gap, grossProfit: gap, profit: gap } } as unknown as OverviewData
    const rows = incomeRows(d)
    expect(rows[1]).toEqual(['02/2027', null, null, null, null, null, 'chưa có mẫu B02-DNN'])
    expect(rows[3][1]).toBeNull()
    expect(rows[4].slice(0, 2)).toEqual(['Tổng tạm (chưa đủ)', '100'])
    expect(partialNote(gap)).toBe('chưa gồm 02/2027')
    expect(partialNote(fig('0', '0'))).toBe('')
  })
})
