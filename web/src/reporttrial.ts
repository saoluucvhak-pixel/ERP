import type { Period } from './api.ts'
import type { DefInput } from './reportdef.ts'
import type { Run } from './reportrun.ts'
import { formatDate } from './money.ts'

export interface ReportProblem { area: 'Header' | 'Columns' | 'Line' | 'Check'; index?: number | null; code?: string | null; message: string }
export interface ReportTrial { valid: boolean; problems: ReportProblem[]; run?: Run | null }

/** Dòng đang soạn nhưng bỏ trống hoàn toàn thì không gửi; dòng mới có công thức vẫn gửi để không mất lặng lẽ. */
const kept = (d: DefInput) => d.lines.map((line, index) => ({ line, index })).filter(({ line }) => line.code.trim() || line.name.trim() || line.formula?.trim())
/** Nội dung gửi máy chủ, dùng chung cho lưu nháp và chạy thử, nên thử đạt thì lưu cũng nhận đúng nội dung đó. */
export const definitionBody = (d: DefInput): DefInput => ({ ...d, lines: kept(d).map(x => x.line) })

/** Máy chủ đánh số theo danh sách đã gửi; quy về dòng đang hiện trên màn để báo đúng ô. */
export function placeProblems(d: DefInput, problems: readonly ReportProblem[]) {
  const rows = kept(d), lines = new Map<number, string[]>(), checks = new Map<number, string[]>(), general: string[] = []
  const add = (m: Map<number, string[]>, k: number, text: string) => m.set(k, [...m.get(k) ?? [], text])
  for (const p of problems) {
    const row = p.area === 'Line' && p.index != null ? rows[p.index]?.index : undefined
    if (row !== undefined) add(lines, row, p.message)
    else if (p.area === 'Check' && p.index != null) add(checks, p.index, p.message)
    else general.push(p.message)
  }
  return { lines, checks, general }
}

export interface TrialPeriod { value: string; label: string; from: string; to: string }
/** Kỳ để chạy thử: mỗi năm tài chính có dòng cả năm, rồi tới từng tháng; năm mới nhất đứng trước. */
export function trialPeriods(periods: readonly Period[]): TrialPeriod[] {
  const years = new Map<string, Period[]>()
  for (const p of periods) years.set(p.fiscalYearId, [...years.get(p.fiscalYearId) ?? [], p])
  const span = (label: string, from: string, to: string) => ({ value: `${from}|${to}`, label, from, to })
  return [...years.values()].map(y => [...y].sort((a, b) => a.startDate.localeCompare(b.startDate))).sort((a, b) => b[0].startDate.localeCompare(a[0].startDate)).flatMap(y => {
    const from = y[0].startDate, to = y[y.length - 1].endDate
    return [span(`Cả năm tài chính ${formatDate(from)} đến ${formatDate(to)}`, from, to), ...y.map(p => span(`Tháng ${formatDate(p.startDate).slice(3)}`, p.startDate, p.endDate))]
  })
}

/** Lỗi chỉ thấy khi có số liệu (vd chứng từ nhiều Nợ, nhiều Có) và quy tắc không khớp, gọi theo mã dòng. */
export function runTroubles(r: Run): string[] {
  return [...r.lines.filter(l => l.error).map(l => `Mã số ${l.code || `(dòng ${l.lineNo})`}: ${l.error}`),
    ...r.checks.filter(c => !c.passed || c.error).map(c => `Quy tắc ${c.rule}: ${c.error ?? 'hai vế không bằng nhau'}`)]
}
