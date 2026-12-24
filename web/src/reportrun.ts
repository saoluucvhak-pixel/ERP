/** Kết quả chạy một mẫu báo cáo, dùng chung cho màn Báo cáo theo mẫu và bản in trọn bộ. */
export interface Contribution { source: string; amount: string }
export interface RunLine { lineNo: number; code: string; name: string; indent: number; bold: boolean; note: string | null; value: string | null; compareValue: string | null
  contributions: Contribution[]; error: string | null; values?: (string | null)[] | null; compareValues?: (string | null)[] | null }
export interface RunCheck { rule: string; message: string; left: string; right: string; passed: boolean; error: string | null; compareLeft: string | null; compareRight: string | null; comparePassed: boolean | null }
export interface Run { definitionId: string; code: string; version: number; name: string; legalReference: string | null; verified: boolean; companyName: string
  fromDate: string; toDate: string; compareFrom: string | null; compareTo: string | null; lines: RunLine[]; checks: RunCheck[]; columns?: string[] | null; resultHash: string; regime?: string | null; regimeNotes?: string[] | null }

/** Value column headers: one or the template's columns, each followed by its comparison column when a comparison period was run. */
export function valueHeaders(r: Run): string[] {
  const cols = r.columns?.length ? r.columns : ['Kỳ này']
  return r.compareFrom ? cols.flatMap(c => [c, r.columns?.length ? `${c} (kỳ so sánh)` : 'Kỳ so sánh']) : cols
}
export function cells(r: Run, l: RunLine): (string | null)[] {
  const cols = r.columns ?? []
  const now = cols.length ? (l.values ?? cols.map(() => null)) : [l.value]
  const then = cols.length ? (l.compareValues ?? cols.map(() => null)) : [l.compareValue]
  return r.compareFrom ? now.flatMap((v, i) => [v, then[i] ?? null]) : now
}
export const hasValue = (l: RunLine) => l.value !== null || (l.values ?? []).some(v => v !== null)
/** Báo cáo tình hình tài chính (B01 của các chế độ, cả bản giữa niên độ): số tại một ngày, không phải số của một kỳ. */
export const isAtDate = (code: string) => /^B01/i.test(code)
