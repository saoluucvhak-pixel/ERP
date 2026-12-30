/** Lập và tính bảng lương trên HAK: kiểu dữ liệu và phần chuyển giữa ô nhập với yêu cầu gửi máy chủ. Máy chủ là nơi tính. */
import { formatMoney, parseMoney } from './money.ts'

export const EXPENSE_GROUPS: Record<string, string> = {
  General: 'Chung', DirectLabor: 'Nhân công trực tiếp', FactoryOverhead: 'Quản lý phân xưởng', Production: 'Sản xuất (không tách)', Selling: 'Bán hàng', Admin: 'Quản lý doanh nghiệp', Construction: 'Công trình, ban quản lý dự án',
}
/** Nhóm chi phí gắn được với đối tượng giá thành, công trình, hay không gắn gì. */
export const targetOf = (group: string): 'object' | 'project' | null => ['Production', 'DirectLabor', 'FactoryOverhead'].includes(group) ? 'object' : group === 'Construction' ? 'project' : null
export const TAX_METHODS: Record<string, string> = { Unknown: 'Chưa tính được', Progressive: 'Lũy tiến từng phần', Flat: 'Khấu trừ một mức', NonResident: 'Không cư trú', BelowThreshold: 'Dưới mức khấu trừ', Adjusted: 'Kế toán điều chỉnh' }
export const RUN_STATUS: Record<string, string> = { Draft: 'Nháp', Confirmed: 'Đã xác nhận', Cancelled: 'Đã hủy' }

// ---------------- tham số ----------------

export const POLICY_FIELDS = [
  ['employeeSocialPercent', 'Người lao động đóng BHXH (%)', 'rate'], ['employeeHealthPercent', 'Người lao động đóng BHYT (%)', 'rate'], ['employeeUnemploymentPercent', 'Người lao động đóng BHTN (%)', 'rate'],
  ['employerSocialPercent', 'Doanh nghiệp đóng BHXH (%)', 'rate'], ['employerHealthPercent', 'Doanh nghiệp đóng BHYT (%)', 'rate'], ['employerUnemploymentPercent', 'Doanh nghiệp đóng BHTN (%)', 'rate'], ['employerUnionPercent', 'Kinh phí công đoàn (%)', 'rate'],
  ['socialHealthCap', 'Mức trần lương đóng BHXH, BHYT một tháng', 'money'], ['unemploymentCap', 'Mức trần lương đóng BHTN một tháng', 'money'],
  ['flatTaxPercent', 'Thuế suất người cư trú không có hợp đồng từ 3 tháng (%)', 'rate'], ['flatTaxThreshold', 'Khấu trừ khi mỗi lần trả từ', 'money'], ['nonResidentTaxPercent', 'Thuế suất người không cư trú (%)', 'rate'],
  ['hoursPerDay', 'Số giờ làm việc một ngày', 'rate'], ['overtimeWeekdayPercent', 'Làm thêm ngày thường (% lương giờ)', 'rate'], ['overtimeWeekendPercent', 'Làm thêm ngày nghỉ hằng tuần (% lương giờ)', 'rate'], ['overtimeHolidayPercent', 'Làm thêm ngày lễ, tết (% lương giờ)', 'rate'],
  ['nightExtraPercent', 'Trả thêm cho giờ làm đêm (% lương giờ)', 'rate'], ['overtimeMonthlyLimit', 'Số giờ làm thêm tối đa một tháng', 'rate'], ['overtimeYearlyLimit', 'Số giờ làm thêm tối đa một năm', 'rate'],
] as const
export type PolicyNumber = typeof POLICY_FIELDS[number][0]
export type Policy = Record<PolicyNumber, string> & { id: string; effectiveFrom: string; overtimeExemption: string; legalBasis: string; overtimeBasis: string; voidedAt: string | null; voidReason: string | null }
export const EXEMPTIONS: Record<string, string> = {
  Whole: 'Toàn bộ tiền làm thêm giờ, làm đêm trong mức giờ luật cho phép', PremiumOnly: 'Chỉ phần trả cao hơn giờ làm việc bình thường',
}
/** Lời dẫn khi chọn cách miễn thuế; người khai quyết định theo văn bản áp dụng cho kỳ lương. */
export const EXEMPTION_NOTE = 'Từ kỳ tính thuế năm 2026, khoản 8 Điều 4 Luật 109/2025/QH15 và Điều 26 Nghị định 253/2026/NĐ-CP miễn thuế toàn bộ tiền làm thêm giờ, làm đêm trong mức giờ của pháp luật lao động. Quy định trước đó chỉ miễn phần trả cao hơn giờ bình thường.'

export type PolicyDraft = Record<PolicyNumber | 'effectiveFrom' | 'overtimeExemption' | 'legalBasis' | 'overtimeBasis', string>
/** Khai mới bắt đầu từ các số công ty đã khai lần trước; chưa khai lần nào thì để trống, phần mềm không tự đặt mức pháp lý. */
export const policyDraft = (last: Policy | undefined): PolicyDraft => ({
  ...Object.fromEntries(POLICY_FIELDS.map(([k]) => [k, last ? formatMoney(last[k]) : ''])) as Record<PolicyNumber, string>,
  effectiveFrom: '', overtimeExemption: last?.overtimeExemption ?? '', legalBasis: '', overtimeBasis: last?.overtimeBasis ?? '',
})
export function policyBody(d: PolicyDraft): { body?: Record<string, unknown>; error?: string } {
  if (!d.effectiveFrom) return { error: 'Chọn ngày hiệu lực.' }
  const body: Record<string, unknown> = { effectiveFrom: d.effectiveFrom, overtimeExemption: d.overtimeExemption, legalBasis: d.legalBasis.trim(), overtimeBasis: d.overtimeBasis.trim() }
  for (const [key, label] of POLICY_FIELDS) { const v = parseMoney(d[key]); if (v === null) return { error: `${label}: nhập số hợp lệ.` }; body[key] = v }
  if (!d.overtimeExemption) return { error: 'Chọn phần tiền làm thêm giờ được miễn thuế.' }
  if (!d.legalBasis.trim() || !d.overtimeBasis.trim()) return { error: 'Ghi căn cứ pháp lý.' }
  return { body }
}

// ---------------- hồ sơ lương ----------------

export interface Compensation { employeeId: string; effectiveFrom: string; effectiveTo: string | null; agreedSalary: string; insuranceSalary: string; taxableAllowance: string; exemptAllowance: string; exemptBasis: string | null; allowanceByDays: boolean
  joinsSocialHealth: boolean; joinsUnemployment: boolean; expenseGroup: string; costObjectId: string | null; constructionProjectId: string | null
  /** Bộ phận nhận chi phí lương từ ngày hiệu lực. */ costCenterId?: string | null }
export interface CompensationRow { id: string; employeeCode: string; employeeName: string; values: Compensation; voidReason: string | null }

// ---------------- bảng tính lương ----------------

export interface RunRow { id: string; number: string; version: number; periodFrom: string; periodTo: string; postingDate: string; payDate: string; description: string; status: string; sheetId: string | null; voucherId: string | null; voucherNumber: string | null
  voucherStatus: string | null; canReopen: boolean; employees: number; gross: string; net: string; rowVersion: number }
export interface RunLine { employeeId: string; expenseGroup: string; costObjectId: string | null; constructionProjectId: string | null; actualDays: string; overtimeWeekdayHours: string; overtimeWeekendHours: string; overtimeHolidayHours: string; nightHours: string
  bonus: string; exemptOther: string; exemptOtherBasis: string | null; deduction: string; settleJournalLineId: string | null; insuranceBaseOverride: string | null; taxOverride: string | null; adjustReason: string | null
  salary: string; allowance: string; exemptAllowance: string; overtimePay: string; overtimeExempt: string; gross: string; insuranceBase: string; socialInsurance: string; healthInsurance: string; unemploymentInsurance: string
  employerSocialInsurance: string; employerHealthInsurance: string; employerUnemploymentInsurance: string; employerUnionFee: string; dependants: number; taxableIncome: string; taxMethod: string; personalIncomeTax: string; net: string; exempt: string }
export interface Problem { message: string; blocking: boolean }
export interface RunView { run: RunRow; standardDays: string; cancelReason: string | null; lines: { employeeCode: string; employeeName: string; line: RunLine; problems: Problem[] }[]; problems: string[]; stale: boolean }
export interface Advance { journalLineId: string; voucherNumber: string; date: string; open: string; description: string | null }
export interface Candidate { employeeId: string; code: string; name: string; expenseGroup: string; advances: Advance[] }

const HOURS = ['overtimeWeekdayHours', 'overtimeWeekendHours', 'overtimeHolidayHours', 'nightHours'] as const, AMOUNTS = ['bonus', 'exemptOther', 'deduction'] as const, FIXED = ['insuranceBaseOverride', 'taxOverride'] as const
export type LineNumber = 'actualDays' | typeof HOURS[number] | typeof AMOUNTS[number] | typeof FIXED[number]
/** Một dòng đang nhập; `expenseGroup` trống là lấy theo hồ sơ lương. */
export type LineDraft = Record<LineNumber, string> & { employeeId: string; code: string; name: string; exemptOtherBasis: string; settleJournalLineId: string; adjustReason: string; expenseGroup: string; costObjectId: string; constructionProjectId: string }
export const LINE_LABELS: Record<LineNumber, string> = { actualDays: 'Ngày công', overtimeWeekdayHours: 'Làm thêm ngày thường', overtimeWeekendHours: 'Làm thêm ngày nghỉ', overtimeHolidayHours: 'Làm thêm lễ, tết', nightHours: 'Giờ đêm', bonus: 'Thưởng, phụ cấp khác',
  exemptOther: 'Khoản miễn thuế khác', deduction: 'Trừ tạm ứng, khoản khác', insuranceBaseOverride: 'Căn cứ đóng bảo hiểm sửa tay', taxOverride: 'Thuế TNCN sửa tay' }

export const newLine = (c: Pick<Candidate, 'employeeId' | 'code' | 'name'>, days = ''): LineDraft => ({ employeeId: c.employeeId, code: c.code, name: c.name, actualDays: days, overtimeWeekdayHours: '', overtimeWeekendHours: '', overtimeHolidayHours: '', nightHours: '', bonus: '', exemptOther: '', deduction: '',
  insuranceBaseOverride: '', taxOverride: '', exemptOtherBasis: '', settleJournalLineId: '', adjustReason: '', expenseGroup: '', costObjectId: '', constructionProjectId: '' })
const shown = (v: string | null) => v === null || v === '0' ? '' : formatMoney(v)
export const draftOf = (code: string, name: string, l: RunLine): LineDraft => ({ employeeId: l.employeeId, code, name, actualDays: formatMoney(l.actualDays), ...Object.fromEntries([...HOURS, ...AMOUNTS].map(k => [k, shown(l[k])])) as Record<typeof HOURS[number] | typeof AMOUNTS[number], string>,
  insuranceBaseOverride: formatMoney(l.insuranceBaseOverride), taxOverride: formatMoney(l.taxOverride), exemptOtherBasis: l.exemptOtherBasis ?? '', settleJournalLineId: l.settleJournalLineId ?? '', adjustReason: l.adjustReason ?? '',
  expenseGroup: l.expenseGroup, costObjectId: l.costObjectId ?? '', constructionProjectId: l.constructionProjectId ?? '' })

/** Dòng gửi máy chủ, hoặc lỗi của ô đầu tiên không đọc được. Ô công trống phải điền, các ô khác trống là 0; ô sửa tay trống là không sửa. */
export function lineBody(d: LineDraft): { body?: Record<string, unknown>; error?: string } {
  const body: Record<string, unknown> = { employeeId: d.employeeId, exemptOtherBasis: d.exemptOtherBasis.trim() || null, settleJournalLineId: d.settleJournalLineId || null, adjustReason: d.adjustReason.trim() || null,
    expenseGroup: d.expenseGroup || null, costObjectId: d.costObjectId || null, constructionProjectId: d.constructionProjectId || null }
  for (const key of Object.keys(LINE_LABELS) as LineNumber[]) {
    const text = d[key].trim(), fixed = (FIXED as readonly string[]).includes(key)
    if (!text && key !== 'actualDays') { body[key] = fixed ? null : '0'; continue }
    const v = parseMoney(text)
    if (v === null) return { error: `${d.code}: ${LINE_LABELS[key]} ${text ? 'không phải số hợp lệ' : 'chưa nhập'}.` }
    body[key] = v
  }
  return { body }
}

type Pasted = { cells: Record<string, { value: string }> }
/** Đưa bảng công dán từ Excel vào các dòng đang có theo nhân viên; người chưa có thì thêm dòng. Ô trống trong bảng dán không xóa số đã nhập. */
export function mergeTimesheet(lines: LineDraft[], rows: Pasted[], people: Pick<Candidate, 'employeeId' | 'code' | 'name'>[]): LineDraft[] {
  const next = lines.map(l => ({ ...l }))
  for (const { cells } of rows) {
    const id = cells.employee.value
    let line = next.find(l => l.employeeId === id)
    if (!line) { const person = people.find(p => p.employeeId === id); if (!person) continue; next.push(line = newLine(person)) }
    for (const key of Object.keys(LINE_LABELS) as LineNumber[]) if (cells[key]?.value) line[key] = cells[key].value
  }
  return next
}
