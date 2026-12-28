import type { Account } from './api.ts'

export interface RuleStep { sequence: number; description: string; sourcePrefixes: string; targetAccountCode: string; debitTargetAccountCode: string | null; resultGroup?: string | null }
export interface RuleSet { id: string; code: string; version: number; status: string; effectiveFrom: string; effectiveTo: string | null; description: string | null; fingerprint: string; steps: RuleStep[] }
export interface StepForm { description: string; sourcePrefixes: string; targetId: string; debitTargetId: string; /** Nhóm trong báo cáo kết quả theo bộ phận; trống là chưa phân loại. */ group: string }
export interface SetForm { code: string; from: string; to: string; note: string; steps: StepForm[] }
export const EMPTY_STEP: StepForm = { description: '', sourcePrefixes: '', targetId: '', debitTargetId: '', group: '' }
/** Nhóm của tài khoản nguồn trong báo cáo kết quả theo bộ phận (chỉ báo cáo quản trị, không đổi bút toán kết chuyển). */
export const RESULT_GROUP_VI: Record<string, string> = { Revenue: 'Doanh thu', Deduction: 'Giảm trừ doanh thu', OtherIncome: 'Thu nhập khác', Expense: 'Chi phí', OtherExpense: 'Chi phí khác' }
export const RULE_STATUS_VI: Record<string, string> = { Draft: 'Nháp', Active: 'Đang hiệu lực', Retired: 'Đã thay thế' }

/** Các bước xác định kết quả dùng chung cho mẫu thương mại và mẫu sản xuất. */
const RESULT_STEPS = [
  { description: 'Kết chuyển các khoản giảm trừ doanh thu (chiết khấu thương mại, giảm giá, hàng bán bị trả lại) sang doanh thu', sourcePrefixes: '521', target: '511', group: 'Deduction' },
  { description: 'Kết chuyển doanh thu và thu nhập', sourcePrefixes: '511,515,711', target: '911', group: 'Revenue' },
  { description: 'Kết chuyển giá vốn và chi phí', sourcePrefixes: '632,635,641,642,811,821', target: '911', group: 'Expense' },
  { description: 'Kết chuyển lãi / lỗ', sourcePrefixes: '911', target: '4212' },
]

/** Mẫu gợi ý cho form bước kết chuyển. Chỉ điền sẵn form — người dùng chọn lại tài khoản theo chế độ đang áp dụng rồi mới lưu, không tự kích hoạt. */
export const TEMPLATES: { key: string; label: string; steps: { description: string; sourcePrefixes: string; target: string; debitTarget?: string; group?: string }[] }[] = [
  { key: 'standard', label: 'Kết chuyển xác định kết quả kinh doanh (mã TK theo hệ thống TT200 quen thuộc)', steps: RESULT_STEPS },
  { key: 'production', label: 'Doanh nghiệp sản xuất: chuyển 621, 622, 627 sang 154 rồi xác định kết quả (TT99, TT200)', steps: [
    { description: 'Chuyển chi phí sản xuất sang dở dang', sourcePrefixes: '621,622,627', target: '154' }, ...RESULT_STEPS ] },
  { key: 'tt133', label: 'Kết chuyển xác định kết quả kinh doanh (mã TK theo TT133)', steps: [
    { description: 'Kết chuyển doanh thu và thu nhập', sourcePrefixes: '511,515,711', target: '911', group: 'Revenue' },
    { description: 'Kết chuyển giá vốn và chi phí', sourcePrefixes: '632,635,642,811,821', target: '911', group: 'Expense' },
    { description: 'Kết chuyển lãi / lỗ', sourcePrefixes: '911', target: '4212' } ] },
  { key: 'fx', label: 'Kết chuyển chênh lệch tỷ giá đánh giá lại (lãi thuần về 515, lỗ thuần về 635); năm theo TT99 không cần vì đã ghi thẳng 515, 635', steps: [
    { description: 'Kết chuyển chênh lệch tỷ giá đánh giá lại cuối kỳ', sourcePrefixes: '413', target: '515', debitTarget: '635' } ] },
]

const usable = (accounts: readonly Account[], code?: string | null) => (code ? accounts.find(a => a.code === code && a.isPostable && a.isActive)?.id : undefined) ?? ''
type StepText = { description: string; sourcePrefixes: string; target?: string | null; debitTarget?: string | null; group?: string | null }
/** Dựng dòng nhập từ mã tài khoản. Mã không còn dùng để ghi sổ được thì để trống và trả tên ở `missing`, người lập phải chọn lại. */
export function stepForms(accounts: readonly Account[], steps: readonly StepText[]): { steps: StepForm[]; missing: string[] } {
  const codes = steps.flatMap(s => [s.target, s.debitTarget]).filter((c): c is string => !!c)
  return { steps: steps.map(s => ({ description: s.description, sourcePrefixes: s.sourcePrefixes, targetId: usable(accounts, s.target), debitTargetId: usable(accounts, s.debitTarget), group: s.group ?? '' })),
    missing: [...new Set(codes)].filter(c => !usable(accounts, c)) }
}
export const copySteps = (accounts: readonly Account[], set: RuleSet) =>
  stepForms(accounts, set.steps.map(s => ({ description: s.description, sourcePrefixes: s.sourcePrefixes, target: s.targetAccountCode, debitTarget: s.debitTargetAccountCode, group: s.resultGroup })))

export const canSaveSet = (f: SetForm) => f.code.trim() !== '' && f.from !== '' && (!f.to || f.to >= f.from) && f.steps.length > 0 && f.steps.every(s => s.description.trim() && s.sourcePrefixes.trim() && s.targetId)
export const setBody = (accounts: readonly Account[], f: SetForm) => ({ code: f.code.trim(), effectiveFrom: f.from, effectiveTo: f.to || null, description: f.note.trim() || null,
  steps: f.steps.map(s => ({ description: s.description.trim(), sourcePrefixes: s.sourcePrefixes.trim(), targetAccountCode: accounts.find(a => a.id === s.targetId)?.code, debitTargetAccountCode: accounts.find(a => a.id === s.debitTargetId)?.code ?? null, resultGroup: s.group || null })) })
