import { parseMoney, parseWholeNumber } from './money.ts'

/**
 * Phần không phụ thuộc giao diện của đợt thuế, phân bổ và ngân sách: nhãn, kiểu dữ liệu trả về, bước được phép và cách đọc ô nhập.
 * Số tiền luôn là chuỗi; không tính tiền ở đây, máy chủ tính.
 */

// ---------------------------------------------------------------- bộ phận

export interface CostCenter { id: string; code: string; name: string; parentId: string | null; isActive: boolean; level: number; rowVersion: number }
/** Nhãn trong ô chọn: thụt theo cấp để thấy cây bộ phận. */
export const centerName = (c: Pick<CostCenter, 'code' | 'name' | 'level'>) => `${'· '.repeat(c.level)}${c.code} ${c.name}`
/** Bộ phận chọn được: đang dùng, và bộ phận đang giữ trên dòng dù đã ngừng dùng. */
export const centerChoices = (all: CostCenter[], value: string | null | undefined) => all.filter(c => c.isActive || c.id === value).map(c => ({ id: c.id, code: c.code, name: `${'· '.repeat(c.level)}${c.name}`, isActive: c.isActive }))
/** Các bộ phận con, cháu của một bộ phận: không được chọn làm bộ phận cha của chính nó. */
export function descendants(all: CostCenter[], id: string): Set<string> {
  const out = new Set<string>([id])
  for (let grew = true; grew;) { grew = false; for (const c of all) if (c.parentId && out.has(c.parentId) && !out.has(c.id)) { out.add(c.id); grew = true } }
  return out
}

export interface PnlRow { id: string | null; code: string; name: string; level: number; revenue: string; expense: string; profit: string; ownRevenue: string; ownExpense: string; productionCost: string; unclassified?: string }
export interface PnlDetail { costCenterId: string | null; accountId: string; accountCode: string; accountName: string; section: 'Revenue' | 'Expense' | 'Production' | 'Unclassified'; amount: string }
export interface Pnl { from: string; to: string; rows: PnlRow[]; revenue: string; expense: string; profit: string; details: PnlDetail[]; notes: string[]; unclassified?: string; basis?: 'History' | 'Current' }
export const PNL_SECTION: Record<PnlDetail['section'], string> = { Revenue: 'Doanh thu, thu nhập', Expense: 'Chi phí', Production: 'Chi phí sản xuất đang tập hợp', Unclassified: 'Chưa phân loại (Nợ trừ Có)' }

// ---------------------------------------------------------------- ngân sách

export type BudgetStatus = 'Draft' | 'Submitted' | 'Approved' | 'Superseded' | 'Cancelled'
export interface BudgetLine { id: string; lineNo: number; accountId: string; accountCode: string; accountName: string; costCenterId: string | null; costCenterCode: string | null; costCenterName: string | null; periodNo: number | null; amount: string; note: string | null; withinLine?: number | null }
export interface Budget { id: string; fiscalYearId: string; fiscalYear: string; version: number; name: string; note: string | null; status: BudgetStatus; total: string | null; totalNotes?: string[] | null; createdBy: string; createdAt: string; approvedBy: string | null; approvedAt: string | null; closeReason: string | null; rowVersion: number; lines: BudgetLine[] }
export interface BudgetActualRow { accountId: string; accountCode: string; accountName: string; costCenterId: string | null; costCenterCode: string | null; costCenterName: string | null; periodNo: number | null; budget: string; actual: string; usedPercent: string | null; over: string; remaining: string }
export interface BudgetComparison { budgetId: string; name: string; version: number; fiscalYear: string; throughPeriod: number; through: string; rows: BudgetActualRow[] }
export interface BudgetExcess { accountCode: string; costCenterCode: string | null; periodNo: number | null; budget: string; before: string; added: string; over: string; message: string }
export type BudgetControl = 'Warn' | 'Block' | 'Off'

export const BUDGET_STATUS: Record<BudgetStatus, string> = { Draft: 'Nháp', Submitted: 'Chờ duyệt', Approved: 'Đã duyệt', Superseded: 'Đã có bản duyệt mới hơn', Cancelled: 'Đã hủy' }
export const BUDGET_CONTROL: Record<BudgetControl, string> = { Warn: 'Cảnh báo, vẫn cho lưu', Block: 'Chặn chứng từ vượt ngân sách', Off: 'Không kiểm tra' }
export type BudgetStep = 'edit' | 'submit' | 'return' | 'approve' | 'cancel'
/** Bước làm được với một phiên bản ngân sách theo trạng thái; quyền vẫn do máy chủ kiểm. Bản đã duyệt chỉ hủy được (lập bản mới để thay). */
export function budgetSteps(status: BudgetStatus): BudgetStep[] {
  switch (status) {
    case 'Draft': return ['edit', 'submit', 'cancel']
    case 'Submitted': return ['return', 'approve', 'cancel']
    case 'Approved': return ['cancel']
    default: return []
  }
}

export interface BudgetDraftLine { accountId: string; costCenterId: string; periodNo: string; amount: string; note: string }
export const emptyBudgetLine = (): BudgetDraftLine => ({ accountId: '', costCenterId: '', periodNo: '', amount: '', note: '' })
/** Dòng gửi máy chủ; dòng trống hoàn toàn bị bỏ, dòng thiếu tài khoản hoặc số tiền sai thì báo đúng dòng. Kỳ để trống là cả năm. */
export function budgetLinesBody(lines: BudgetDraftLine[]): { lines: { accountId: string; costCenterId: string | null; periodNo: number | null; amount: string; note: string | null }[]; errors: string[] } {
  const out: ReturnType<typeof budgetLinesBody>['lines'] = [], errors: string[] = []
  lines.forEach((l, i) => {
    if (!l.accountId && !l.amount.trim() && !l.periodNo.trim() && !l.costCenterId && !l.note.trim()) return
    const at = `Dòng ${i + 1}`
    const amount = parseMoney(l.amount) ?? (l.amount.trim() === '0' ? '0' : null)
    const period = l.periodNo.trim() ? parseWholeNumber(l.periodNo) : null
    if (!l.accountId) errors.push(`${at}: chưa chọn tài khoản.`)
    if (amount === null) errors.push(`${at}: số tiền không hợp lệ.`)
    if (l.periodNo.trim() && (period === null || period < 1 || period > 12)) errors.push(`${at}: kỳ phải từ 1 đến 12, để trống là cả năm.`)
    if (l.accountId && amount !== null) out.push({ accountId: l.accountId, costCenterId: l.costCenterId || null, periodNo: period, amount, note: l.note.trim() || null })
  })
  if (out.length === 0 && errors.length === 0) errors.push('Chưa có dòng ngân sách nào.')
  return { lines: out, errors }
}
export const budgetDraftOf = (b: Budget): BudgetDraftLine[] => b.lines.map(l => ({ accountId: l.accountId, costCenterId: l.costCenterId ?? '', periodNo: l.periodNo == null ? '' : String(l.periodNo), amount: l.amount, note: l.note ?? '' }))
/** Ngân sách đã duyệt mới nhất của một năm: bản so sánh mặc định. */
export const approvedOf = (list: Budget[], fiscalYearId: string) => list.filter(b => b.fiscalYearId === fiscalYearId && b.status === 'Approved').sort((a, b) => b.version - a.version)[0]
/** Câu báo vượt ngân sách gộp từ các dòng máy chủ trả về; rỗng là không vượt. */
export const excessText = (list: BudgetExcess[]) => list.map(x => x.message).join(' ')

// ---------------------------------------------------------------- lịch phân bổ

export type DeferredDirection = 'Revenue' | 'Expense'
export const DEFERRED_DIRECTION: Record<DeferredDirection, string> = { Revenue: 'Doanh thu nhận trước → doanh thu', Expense: 'Chi phí trả trước → chi phí' }
export const DEFERRED_METHOD: Record<'Monthly' | 'Daily', string> = { Monthly: 'Theo tháng tròn', Daily: 'Theo số ngày thực tế trong kỳ' }
export interface DeferredSource { journalLineId: string; voucherNumber: string; postingDate: string; accountId: string; accountCode: string; partner: string | null; description: string | null; amount: string; available: string }
export interface DeferredSchedule { id: string; number: string; direction: DeferredDirection; method: 'Monthly' | 'Daily'; description: string; contractRef: string | null; sourceVoucher: string; sourceVoucherId: string; totalAmount: string; startDate: string; endDate: string
  deferredAccount: string; targetAccount: string; costCenter: string | null; status: 'Active' | 'Cancelled'; booked: string; remaining: string; bookedThrough: string | null; cancelReason: string | null; rowVersion: number
  entries: { periodEnd: string; amount: string; voucherNumber: string | null; voided: boolean }[] }
export interface DeferredPlanRow { scheduleId: string; number: string; description: string; direction: DeferredDirection; totalAmount: string; target: string; booked: string; amount: string; remainingAfter: string; reason: string | null }
export interface DeferredPreview { periodId: string; periodStart: string; periodEnd: string; rows: DeferredPlanRow[]; revenue: string; expense: string; problems: string[]; fingerprint: string }
export interface DeferredRun { id: string; periodStart: string; periodEnd: string; status: 'Active' | 'Reversed'; voucherNumber: string | null; voucherId: string | null; total: string; reverseReason: string | null; canReverse: boolean }

export interface DeferredDraft { direction: DeferredDirection; sourceAccountId: string; journalLineId: string; totalAmount: string; startDate: string; months: string; endDate: string; method: 'Monthly' | 'Daily'; targetAccountId: string; costCenterId: string; description: string; contractRef: string }
/** Nội dung gửi tạo khoản phân bổ: khai số kỳ hoặc ngày kết thúc (một trong hai). */
export function deferredBody(d: DeferredDraft): { body?: Record<string, unknown>; errors: string[] } {
  const errors: string[] = []
  const amount = parseMoney(d.totalAmount)
  const months = d.months.trim() ? parseWholeNumber(d.months) : null
  if (!d.journalLineId) errors.push('Chọn dòng chứng từ gốc.')
  if (amount === null) errors.push('Tổng số tiền phân bổ không hợp lệ.')
  if (!d.startDate) errors.push('Chọn ngày bắt đầu.')
  if (!d.targetAccountId) errors.push('Chọn tài khoản nhận doanh thu, chi phí.')
  if (!d.description.trim()) errors.push('Ghi nội dung khoản phân bổ.')
  if (d.months.trim() && (months === null || months < 1)) errors.push('Số kỳ phải là số nguyên dương.')
  if (!d.months.trim() && !d.endDate) errors.push('Khai số kỳ hoặc ngày kết thúc.')
  if (d.months.trim() && d.endDate) errors.push('Chỉ khai một trong hai: số kỳ hoặc ngày kết thúc.')
  if (errors.length) return { errors }
  return { errors, body: { direction: d.direction, journalLineId: d.journalLineId, totalAmount: amount, startDate: d.startDate, targetAccountId: d.targetAccountId, description: d.description.trim(),
    endDate: d.endDate || null, months, method: d.method, contractRef: d.contractRef.trim() || null, costCenterId: d.costCenterId || null } }
}

// ---------------------------------------------------------------- GTGT dùng chung

export type MarkKind = 'SharedInputVat' | 'ExemptInputVat'
export const MARK_KIND: Record<MarkKind, string> = { SharedInputVat: 'Dùng chung (khấu trừ theo tỷ lệ)', ExemptInputVat: 'Chỉ cho hoạt động không chịu thuế (không khấu trừ)' }
export interface VatMarkRow { journalLineId: string; markId: string | null; kind: MarkKind | null; voucherNumber: string; voucherId: string; postingDate: string; accountCode: string; partner: string | null; description: string | null; amount: string; note: string | null }
export interface Apportionment { from: string; to: string; annual: boolean; taxableRevenue: string; exemptRevenue: string; totalRevenue: string; deductiblePercent: string; sharedVat: string; exemptVat: string; target: string; alreadyBooked: string; nonDeductible: string; note: string }
/** Các dòng của bảng phân bổ để hiện và xuất Excel. */
export const apportionRows = (a: Apportionment): [string, string][] => [
  ['Doanh thu chịu thuế GTGT (gồm 0%)', a.taxableRevenue], ['Doanh thu không chịu thuế GTGT (không gồm phí thu hộ)', a.exemptRevenue], ['Tổng doanh thu', a.totalRevenue],
  ['Thuế đầu vào dùng chung đã đánh dấu', a.sharedVat], ['Thuế đầu vào chỉ dùng cho hoạt động không chịu thuế', a.exemptVat],
  ['Thuế đầu vào không được khấu trừ cả khoảng', a.target], ['Đã kết chuyển ở chứng từ trước trong khoảng', a.alreadyBooked], ['Kết chuyển vào chi phí lần này', a.nonDeductible],
]
/** Câu hỏi trước khi gửi chứng từ khấu trừ: nút ghi chỉ bấm được khi đã xem trước, gửi kèm dấu của lần xem. */
export const offsetBody = (p: { periodId: string; quarterly: boolean; annual: boolean; inputs: string[]; outputs: string[]; fingerprint: string }) =>
  ({ periodId: p.periodId, quarterly: p.quarterly, annual: p.annual, inputAccountIds: p.inputs.length ? p.inputs : null, outputAccountIds: p.outputs.length ? p.outputs : null, fingerprint: p.fingerprint })

// ---------------------------------------------------------------- thuế tài nguyên, phí thu hộ

export const RESOURCE_BASIS: Record<'Extracted' | 'Commercial', string> = { Extracted: 'Sản lượng khai thác', Commercial: 'Sản lượng thương phẩm' }
export interface ResourceRate { id: string; effectiveFrom: string; unitPrice: string; taxPercent: string; legalBasis: string; voided: boolean; voidReason: string | null }
export interface ResourceSource { id: string; code: string; name: string; kind: string; taxCode: string | null; unit: string; licenseNo: string | null; basis: 'Extracted' | 'Commercial'; expenseAccountId: string; expenseAccount: string; costCenterId: string | null; costCenter: string | null; isActive: boolean; rowVersion: number; rates: ResourceRate[] }
export interface ResourceRow { sourceId: string; entryId: string | null; code: string; name: string; kind: string; taxCode: string | null; unit: string; licenseNo: string | null; extracted: string | null; commercial: string | null; taxable: string | null; unitPrice: string | null; taxPercent: string | null; grossTax: string | null; relief: string | null; tax: string | null; note: string | null; problem: string | null }
export interface ResourceMonth { periodId: string; periodStart: string; periodEnd: string; rows: ResourceRow[]; grossTax: string; relief: string; tax: string; voucherNumber: string | null; voucherId: string | null; voucherStatus: string | null; ledgerTax: string | null; ledgerNote: string; fingerprint: string }
export interface ResourceYear { year: number; rows: ResourceRow[]; grossTax: string; relief: string; tax: string; declaredMonthly: string; difference: string; ledgerTax: string | null; ledgerNote: string }
export interface FeeListing { from: string; to: string; rows: { accountId: string; accountCode: string; accountName: string; item: string; quantity: string; amount: string; invoices: number }[]; total: string; ledgerAmount: string | null; ledgerNote: string }
/** Nguồn đang có biểu giá hiệu lực tại một ngày (biểu giá mới nhất chưa hủy có ngày hiệu lực không sau ngày đó). */
export const rateAt = (s: ResourceSource, day: string) => s.rates.filter(r => !r.voided && r.effectiveFrom <= day).sort((a, b) => (a.effectiveFrom < b.effectiveFrom ? 1 : -1))[0] ?? null
/** Tháng đã có dòng lỗi (thiếu biểu giá, thiếu sản lượng) thì chưa lập chứng từ được. */
export const resourceBlocked = (m: ResourceMonth) => m.rows.some(r => r.problem) || m.voucherId !== null

// ---------------------------------------------------------------- thuế nhà thầu, TNCN đầu tư vốn

export const WITHHOLDING_METHOD: Record<'Net' | 'Gross', string> = { Net: 'NET: công ty nộp thay, giá hợp đồng chưa gồm thuế', Gross: 'GROSS: khấu trừ từ tiền trả nhà thầu' }
export interface WithholdingTerm { id: string; partnerId: string; partner: string; contractNo: string; contractDate: string | null; description: string; method: 'Net' | 'Gross'; vatPercent: string; citPercent: string; vatDeductible: boolean; expenseAccountId: string; expenseAccount: string; costCenter: string | null; legalBasis: string; voided: boolean; voidReason: string | null }
export interface WithholdingPreview { method: string; contractAmount: string; vatPercent: string; citPercent: string; vatRevenue: string; citRevenue: string; vatTax: string; citTax: string; totalTax: string; payToContractor: string; invoiceAmount: string | null; alreadyTaxed: string | null
  lines: { accountCode: string; accountName: string; side: string; amount: string; description: string | null }[]; fingerprint: string }
export interface WithholdingRow { entryId: string; postingDate: string; partner: string; partnerTaxCode: string | null; contractNo: string; contractDate: string | null; description: string; method: string; invoiceNumber: string | null; currency: string; foreignAmount: string | null; contractAmount: string
  vatRevenue: string; vatPercent: string; vatTax: string; citRevenue: string; citPercent: string; citTax: string; voucherNumber: string; voucherId: string; reversal: boolean }
export interface WithholdingListing { from: string; to: string; rows: WithholdingRow[]; vatTax: string; citTax: string; total: string; ledgerTax: string | null; ledgerNote: string; pending: { voucherId: string; voucherNumber: string; status: string; partner: string; tax: string }[] }
export interface InvestmentPit { from: string; to: string; rows: { postingDate: string; partner: string; taxCode: string | null; resolution: string; income: string; tax: string; voucherNumber: string; voucherId: string; reversal: boolean }[]; people: number; income: string; tax: string; ledgerTax: string | null; ledgerNote: string }
export interface WithholdingDraft { termId: string; taxDate: string; amount: string; currency: string; foreignAmount: string; exchangeRate: string; description: string }
/** Nội dung xem trước, lập chứng từ thuế nhà thầu. Ngoại tệ khai số nguyên tệ và tỷ giá; số tiền đồng khi đó để máy chủ tính. */
export function withholdingInput(d: WithholdingDraft): { input?: Record<string, unknown>; errors: string[] } {
  const errors: string[] = []
  const foreign = d.currency.trim() && d.currency.trim().toUpperCase() !== 'VND'
  const amount = d.amount.trim() ? parseMoney(d.amount) : null
  const fa = d.foreignAmount.trim() ? parseMoney(d.foreignAmount) : null
  const rate = d.exchangeRate.trim() ? parseMoney(d.exchangeRate) : null
  if (!d.termId) errors.push('Chọn điều khoản thuế nhà thầu.')
  if (!d.taxDate) errors.push('Chọn ngày phát sinh.')
  if (foreign ? fa === null || rate === null : amount === null) errors.push(foreign ? 'Khai số nguyên tệ và tỷ giá.' : 'Khai số tiền theo hợp đồng.')
  if (errors.length) return { errors }
  return { errors, input: { termId: d.termId, taxDate: d.taxDate, amount: foreign ? null : amount, currency: foreign ? d.currency.trim().toUpperCase() : null, foreignAmount: foreign ? fa : null, exchangeRate: foreign ? rate : null, description: d.description.trim() || null } }
}

// ---------------------------------------------------------------- gợi ý chỉ tiêu B4

export interface CitSuggestion { source: string; voucherId: string; voucherNumber: string; date: string; description: string; amount: string; basis: string; evidence: string; alreadyAdded: boolean; indicator: string }
export interface CitSuggestions { year: number; indicator: string; items: CitSuggestion[]; notes: string[] }
export interface CashThreshold { id: string; effectiveFrom: string; amount: string; legalBasis: string }
export interface NoInvoiceRow { journalLineId: string; markId: string | null; voucherNumber: string; voucherId: string; postingDate: string; accountCode: string; accountName: string; partner: string | null; description: string | null; amount: string; note: string | null }
export const SUGGESTION_SOURCE: Record<string, string> = { CashPayment: 'Trả tiền mặt từ ngưỡng', Penalty: 'Tiền phạt, chậm nộp', NoInvoice: 'Chi không có hóa đơn', InterestCap: 'Lãi vay vượt trần', InterestCarry: 'Chuyển lãi vay vượt trần năm trước' }
export interface InterestCapRule { id: string; effectiveFrom: string; capPercent: string; carryForwardYears: number; legalBasis: string }
export interface InterestCarryRow { fromYear: number; excess: string; used: string; remaining: string; lastYear: number; suggestedUse: string; usedThisYear: string }
export interface RelatedPartyYear { id: string; year: number; hasRelatedParty: boolean; basis: string; createdAt: string }
/** operatingProfit: lợi nhuận thuần từ hoạt động kinh doanh (mã 30 của B02), cơ sở tính EBITDA. relatedParty: lời khai năm có giao dịch liên kết, null khi chưa khai. */
export interface InterestCapSheet { year: number; applies: boolean; relatedParty: boolean | null; relatedPartyBasis: string | null; capPercent: string | null; carryForwardYears: number | null; legalBasis: string | null; operatingProfit: string | null; profitNote: string
  interestExpense: string; interestIncome: string; netInterest: string; depreciation: string; ebitda: string | null; cap: string | null; excess: string | null; room: string | null; carried: InterestCarryRow[]; notes: string[] }

// ---------------------------------------------------------------- năm tài chính

export interface PeriodLike { id: string; fiscalYearId: string; periodNo: number; startDate: string; endDate: string; status: string }
export interface FiscalYearChoice { id: string; label: string; startDate: string; endDate: string; periods: PeriodLike[] }
/** Năm tài chính suy từ danh sách kỳ (máy chủ không có API riêng); năm mới nhất đứng đầu. Năm không trùng năm dương lịch ghi cả hai mốc. */
export function fiscalYearsOf(periods: PeriodLike[]): FiscalYearChoice[] {
  const by = new Map<string, PeriodLike[]>()
  for (const p of periods) by.set(p.fiscalYearId, [...(by.get(p.fiscalYearId) ?? []), p])
  return [...by.entries()].map(([id, list]) => {
    const sorted = [...list].sort((a, b) => a.periodNo - b.periodNo)
    const startDate = sorted[0].startDate, endDate = sorted[sorted.length - 1].endDate
    const label = startDate.slice(5) === '01-01' && endDate.slice(0, 4) === startDate.slice(0, 4) ? `Năm ${startDate.slice(0, 4)}` : `${startDate.slice(0, 7)} đến ${endDate.slice(0, 7)}`
    return { id, label, startDate, endDate, periods: sorted }
  }).sort((a, b) => (a.startDate < b.startDate ? 1 : -1))
}
/** Năm chứa ngày hôm nay, không có thì năm mới nhất. */
export const currentYear = (years: FiscalYearChoice[], day: string) => years.find(y => y.startDate <= day && day <= y.endDate) ?? years[0]
