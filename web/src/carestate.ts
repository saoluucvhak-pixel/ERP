/** Tình trạng 360 độ của tài sản: phần không phụ thuộc giao diện. Mọi số tiền và hạn do máy chủ tính (`/assets/care`), ở đây chỉ đặt tên và lọc. */
export type DueState = 'None' | 'Valid' | 'Expiring' | 'Expired' | 'NotStarted'
export interface CareRow {
  assetId: string; department: string | null; custodian: string | null; repairCount: number; repairCost: string; provisional: string; declared: string; overhaulCost: string; overhaulAllocated: string
  totalCare: string; cost: string; carePercent: string | null; insurance: DueState; insuredUntil: string | null; warranty: DueState; warrantyUntil: string | null; inspection: DueState; inspectedUntil: string | null
  underRepair: boolean; suspended: boolean; depreciationPaused: boolean
  insuranceNote?: string | null; inspectionNote?: string | null; openRepairCount?: number; materialCost?: string; labourCost?: string; claimReceived?: string; overhaulRemaining?: string
}

/** Chi phí sửa chữa từ mức này trên nguyên giá thì xếp vào "Chi phí sửa cao". */
export const HIGH_CARE_PERCENT = 30
/** Số ngày nhắc trước khi hết hạn, cùng mức mặc định của máy chủ. */
export const ALERT_DAYS = 30

const STATE_VI: Record<DueState, string> = { None: 'Chưa khai', Valid: 'Còn hạn', Expiring: 'Sắp hết hạn', Expired: 'Quá hạn', NotStarted: 'Chưa đến hiệu lực' }
export const STATE_COLOR: Record<DueState, string> = { None: 'var(--muted)', Valid: 'var(--ok)', Expiring: 'var(--warn)', Expired: 'var(--danger)', NotStarted: 'var(--warn)' }
export const INSURANCE_VI: Record<DueState, string> = { ...STATE_VI, None: 'Chưa mua' }
export const WARRANTY_VI: Record<DueState, string> = { ...STATE_VI, Expired: 'Hết bảo hành' }
export const INSPECTION_VI: Record<DueState, string> = STATE_VI

export const INSURANCE_KIND_VI = { FireCompulsory: 'Cháy nổ bắt buộc', VehicleHull: 'Vật chất xe', VehicleLiability: 'Trách nhiệm dân sự xe', Machinery: 'Thiết bị, máy móc', Property: 'Tài sản', Other: 'Khác' } as const
export type InsuranceKind = keyof typeof INSURANCE_KIND_VI
export const INSPECTION_KIND_VI = { Vehicle: 'Đăng kiểm xe', PressureEquipment: 'Nồi hơi, thiết bị áp lực', LiftingEquipment: 'Thiết bị nâng', WeighingScale: 'Cầu cân, thiết bị đo', FireSafety: 'Phòng cháy chữa cháy', Other: 'Khác' } as const
export type InspectionKind = keyof typeof INSPECTION_KIND_VI
export const CLAIM_VI = { Filed: 'Đã gửi yêu cầu', Accepted: 'Được chấp nhận', Paid: 'Đã nhận tiền', Rejected: 'Bị từ chối', Cancelled: 'Đã hủy' } as const
export type ClaimStatus = keyof typeof CLAIM_VI
export const NATURE_VI = { Expense: 'Chi phí trong kỳ (sửa chữa thường xuyên)', Prepaid242: 'Phân bổ nhiều kỳ (đại tu, thẻ chi phí trả trước)', Capitalize: 'Tăng nguyên giá (nâng cấp, cải tạo)' } as const
export type RepairNature = keyof typeof NATURE_VI

const due = (s: DueState) => s === 'Expiring' || s === 'Expired'
const active = (status: string) => status === 'Active'
/** Các nhóm lọc nhanh. Chỉ xét tài sản đang dùng: thẻ nháp hay đã ghi giảm thì không còn gì để nhắc. */
export const CARE_CHIPS: { key: string; label: string; match: (c: CareRow) => boolean }[] = [
  { key: 'noInsurance', label: 'Chưa mua bảo hiểm', match: c => c.insurance === 'None' },
  { key: 'uncovered', label: 'Chưa đến hiệu lực / có khoảng trống', match: c => c.insurance === 'NotStarted' || c.inspection === 'NotStarted' || !!c.insuranceNote || !!c.inspectionNote },
  { key: 'expiring', label: 'Bảo hiểm / Kiểm định sắp hết hạn', match: c => due(c.insurance) || due(c.inspection) },
  { key: 'underRepair', label: 'Đang sửa chữa', match: c => c.underRepair },
  { key: 'suspended', label: 'Đang tạm dừng', match: c => c.suspended },
  { key: 'highCare', label: 'Chi phí sửa cao', match: c => Number(c.carePercent ?? 0) >= HIGH_CARE_PERCENT },
]
export const careMatches = (key: string, status: string, c: CareRow | undefined) => active(status) && !!c && !!CARE_CHIPS.find(x => x.key === key)?.match(c)

/** Câu ngắn cạnh số chi phí: phần nào chưa phải số sổ sách. Trống khi toàn bộ đã khớp chứng từ. */
export function careNote(c: Pick<CareRow, 'provisional' | 'declared'>, money: (v: string) => string): string {
  const parts = [c.provisional !== '0' && `tạm tính ${money(c.provisional)} chờ tính giá xuất kho`, c.declared !== '0' && `khai tay ${money(c.declared)} chưa gắn chứng từ`].filter(Boolean)
  return parts.length ? `Gồm ${parts.join('; ')}.` : ''
}

export interface CostSource { id: string; journalLineId: string; voucherId: string; voucherNumber: string; postingDate: string; accountCode: string; description: string | null; lineAmount: string; amount: string; live: boolean }
/** Phần chi phí thực tế của phiếu sửa chữa, đọc từ sổ kho và sổ cái. */
export interface RepairCosts {
  nature: RepairNature | null; bookedCost: string; provisionalCost: string; declaredCost: string; costSources: CostSource[] | null; warrantyWarning: string | null
  links: { kind: string; id: string; label: string; amount: string }[] | null
}

/** Danh sách dòng chứng từ gửi máy chủ: phần đang gắn còn giữ lại cộng phần chọn thêm; cùng một dòng thì cộng dồn. Số chọn thêm phải hợp lệ. */
export function mergeSources(kept: Pick<CostSource, 'journalLineId' | 'amount'>[], added: [string, string | null][], add: (a: string, b: string) => string): { journalLineId: string; amount: string }[] {
  const out = new Map(kept.map(s => [s.journalLineId, s.amount]))
  for (const [id, amount] of added) {
    if (amount == null) throw new Error('Có số tiền gán không hợp lệ.')
    out.set(id, out.has(id) ? add(out.get(id)!, amount) : amount)
  }
  return [...out].map(([journalLineId, amount]) => ({ journalLineId, amount }))
}
