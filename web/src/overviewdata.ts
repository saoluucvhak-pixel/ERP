export type Basis = 'Fiscal' | 'Calendar'
/** Số cộng của kỳ: `total` null khi có tháng chưa có số; `known` là tổng tạm của các tháng còn lại. */
export interface Figure { total: string | null; known: string; excluded: string[] }
export interface IncomeMonth { year: number; month: number; from: string; to: string; revenue: string | null; netSales: string | null; cost: string | null; grossProfit: string | null; profit: string | null
  state: 'Complete' | 'Incomplete' | 'NoTemplate'; form: string; templateVersion: number | null; templateVerified: boolean; missingLines: string[] }
export interface OverviewData {
  asOf: string; year: number; basis: Basis; from: string; fiscalStart: string | null
  cash: string; cashOnHand: string; bank: string; receivable: string; payable: string; inventory: string
  hasIncomeTemplate: boolean; incomeTemplateVerified: boolean; incomeComplete: boolean; incomeMissingLines: string[]; incomeForm: string; incomeDefinitionId: string | null
  income: IncomeMonth[]; totals: Record<'revenue' | 'netSales' | 'cost' | 'grossProfit' | 'profit', Figure>
  cashFlow: { year: number; month: number; inflow: string; outflow: string; closing: string }[]
  costBreakdown: { name: string; amount: Figure }[]
  inventoryTop: { code: string; name: string; unit: string; quantity: string; value: string }[]
  bestSellers: { code: string; name: string; quantity: string; value: string }[]
}

/** Nhãn tháng; khoảng xem qua hai năm dương lịch thì ghi cả năm. */
export function monthLabels(list: { year: number; month: number }[]): string[] {
  const many = new Set(list.map(m => m.year)).size > 1
  return list.map(m => (many ? `${m.month}/${String(m.year).slice(2)}` : `Th ${m.month}`))
}
export const monthState = (m: IncomeMonth) => m.state === 'NoTemplate' ? `chưa có mẫu ${m.form || 'B02'}` : m.state === 'Incomplete' ? `thiếu chỉ tiêu ${m.missingLines.join(', ')} của ${m.form}` : ''
const monthOf = (m: IncomeMonth) => `${String(m.month).padStart(2, '0')}/${m.year}`
/** Các tháng chưa đủ số, gộp những tháng liền nhau cùng lý do: "01/2026 – 12/2026 chưa có mẫu B02-DN". */
export const gapText = (months: IncomeMonth[]) => {
  const runs: { first: IncomeMonth; last: IncomeMonth; why: string }[] = []
  for (const m of months) {
    const run = runs[runs.length - 1], why = monthState(m)
    if (run && run.why === why && m.year * 12 + m.month === run.last.year * 12 + run.last.month + 1) run.last = m
    else runs.push({ first: m, last: m, why })
  }
  return runs.map(r => `${monthOf(r.first)}${r.first === r.last ? '' : ` – ${monthOf(r.last)}`} ${r.why}`).join('; ')
}
/** Dòng ghi chú cho số chưa đủ; rỗng khi đủ. */
export const partialNote = (f: Figure) => f.total !== null ? '' : f.excluded.length ? `chưa gồm ${f.excluded.join(', ')}` : 'chưa có số liệu'
/** Bảng xuất Excel theo tháng: ô thiếu để trống và ghi lý do; dòng cộng chỉ ghi khi đủ, tổng tạm nằm ở dòng riêng có nhãn. */
export function incomeRows(d: OverviewData): (string | null)[][] {
  const keys = ['revenue', 'netSales', 'cost', 'grossProfit', 'profit'] as const
  const rows: (string | null)[][] = d.income.map(m => [`${String(m.month).padStart(2, '0')}/${m.year}`, ...keys.map(k => m[k]), monthState(m) || (m.templateVerified ? '' : 'mẫu chưa xác minh')])
  rows.push(['Cộng', ...keys.map(k => d.totals[k].total), d.incomeComplete ? '' : 'ô trống: chưa đủ số để cộng'])
  if (!d.incomeComplete) rows.push(['Tổng tạm (chưa đủ)', ...keys.map(k => (d.totals[k].total === null ? d.totals[k].known : null)), 'chỉ gồm các tháng có số'])
  return rows
}
