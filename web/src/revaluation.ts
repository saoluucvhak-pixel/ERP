import { parseMoney } from './money.ts'

/** Hạch toán biên bản đánh giá lại TSCĐ (04-TSCĐ): lý do và tài khoản nhận chênh lệch giá trị còn lại. */
export type RevaluationReason = 'StateDecision' | 'OtherByLaw' | 'CapitalContribution' | 'Restructuring'
export interface RevaluationPreview { date: string; problems: string[]; notes: string[]; fingerprint: string
  rows: { assetId: string; code: string; name: string; method: string; oldCost: string; oldWear: string; newCost: string; newWear: string; netChange: string; scheduleStart: string; remainingMonths: number | null; remainingUnits: string | null; scheduleEnd: string | null }[]
  lines: { accountCode: string; accountName: string; side: 'D' | 'C'; amount: string; description: string }[] }

const EQUITY = 'Chênh lệch ghi vào tài khoản chênh lệch đánh giá lại tài sản (412).', INCOME = 'Chênh lệch tăng ghi vào thu nhập khác (711), chênh lệch giảm ghi vào chi phí khác (811).'
export const REASONS: { value: RevaluationReason; label: string; effect: string }[] = [
  { value: 'StateDecision', label: 'Theo quyết định của Nhà nước', effect: EQUITY }, { value: 'OtherByLaw', label: 'Trường hợp khác theo quy định của pháp luật', effect: EQUITY },
  { value: 'CapitalContribution', label: 'Góp vốn vào đơn vị khác', effect: INCOME }, { value: 'Restructuring', label: 'Chia, tách, hợp nhất, sáp nhập, chuyển đổi loại hình', effect: INCOME },
]
/** Phần còn lại người dùng gõ, theo ID tài sản; ô trống bỏ qua. Có ô không phải số dương thì trả null. */
export function remainingBody(typed: Record<string, string>): Record<string, string> | null {
  const kept = Object.entries(typed).filter(([, v]) => v.trim()).map(([id, v]) => [id, parseMoney(v)] as const)
  return kept.some(([, v]) => v === null || !/[1-9]/.test(v)) ? null : Object.fromEntries(kept) as Record<string, string>
}
