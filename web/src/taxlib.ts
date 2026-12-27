/** Phần không phụ thuộc giao diện của màn Hồ sơ và nghĩa vụ thuế: kỳ khai, nhãn, bước được phép. */
export const TAX_STATUS: Record<string, string> = { Draft: 'Đang lập', Reviewed: 'Đã soát', Approved: 'Đã duyệt', Submitted: 'Đã ghi nhận nộp', Received: 'Đã tiếp nhận', Accepted: 'Được chấp nhận', Rejected: 'Không chấp nhận', Cancelled: 'Đã hủy' }
export const TAX_ACTION: Record<string, string> = { Created: 'Lập', Saved: 'Lưu, tính lại', Reviewed: 'Soát', Approved: 'Duyệt', Returned: 'Trả lại', Cancelled: 'Hủy', Submitted: 'Ghi nhận đã nộp', Received: 'Ghi nhận tiếp nhận',
  Accepted: 'Ghi nhận được chấp nhận', Rejected: 'Ghi nhận không chấp nhận', Exported: 'Xuất', XmlCompared: 'So với tệp XML', AppendixLocked: 'Khóa phụ lục' }
export const ENTRY_KIND: Record<string, string> = { Declared: 'Phải nộp', Adjustment: 'Điều chỉnh', Payment: 'Đã nộp', Offset: 'Bù trừ', Refund: 'Hoàn' }
export const INCOME_KIND: Record<string, string> = { Other: 'Trả ngoài bảng lương', ExemptInSheet: 'Phần miễn thuế trong bảng lương', PriorOrganisation: 'Thu nhập ở tổ chức cũ', Charity: 'Giảm trừ: đóng góp từ thiện, nhân đạo, khuyến học', VoluntaryPension: 'Giảm trừ: hưu trí tự nguyện, bảo hiểm hưu trí bổ sung' }
/** Khoản được trừ khỏi thu nhập, không phải thu nhập trả cho người lao động. */
export const isRelief = (kind: string) => kind === 'Charity' || kind === 'VoluntaryPension'
/** Mẫu có trong phần mềm và loại kỳ của từng mẫu. */
export const TAX_FORMS = [
  { code: '01/GTGT', label: 'GTGT, tờ khai 01/GTGT', yearly: false }, { code: '05/KK-TNCN', label: 'TNCN, tờ khai 05/KK-TNCN', yearly: false },
  { code: '05/QTT-TNCN', label: 'TNCN, quyết toán 05/QTT-TNCN', yearly: true }, { code: '03/TNDN', label: 'TNDN, quyết toán 03/TNDN', yearly: true },
] as const

export interface PeriodChoice { value: string; label: string; from: string; to: string }
const pad = (n: number) => String(n).padStart(2, '0')
const lastDay = (y: number, m: number) => new Date(Date.UTC(y, m, 0)).getUTCDate()
const span = (y: number, a: number, b: number) => ({ from: `${y}-${pad(a)}-01`, to: `${y}-${pad(b)}-${lastDay(y, b)}` })
/** Các kỳ khai trong một năm: mẫu quyết toán chỉ có cả năm, mẫu còn lại có 12 tháng và 4 quý. */
export function taxPeriods(year: number, yearly: boolean): PeriodChoice[] {
  if (yearly) return [{ value: 'Y', label: `Cả năm ${year}`, ...span(year, 1, 12) }]
  return [...Array.from({ length: 12 }, (_, i) => ({ value: `M${i + 1}`, label: `Tháng ${i + 1}/${year}`, ...span(year, i + 1, i + 1) })),
    ...Array.from({ length: 4 }, (_, i) => ({ value: `Q${i + 1}`, label: `Quý ${i + 1}/${year}`, ...span(year, i * 3 + 1, i * 3 + 3) }))]
}
/** Tên ngắn của kỳ đang lưu trên hồ sơ. */
export function periodName(from: string, to: string): string {
  const year = Number(from.slice(0, 4))
  const hit = [...taxPeriods(year, false), ...taxPeriods(year, true)].find(p => p.from === from && p.to === to)
  return hit ? hit.label : `${from} đến ${to}`
}

export type TaxStep = 'save' | 'review' | 'approve' | 'return' | 'cancel' | 'submit' | 'receive' | 'decide' | 'export' | 'ledger' | 'supplement'
const STEP: Record<TaxStep, { status: string[]; perms: string[] }> = {
  save: { status: ['Draft'], perms: ['tax.prepare'] }, review: { status: ['Draft'], perms: ['tax.review'] }, approve: { status: ['Reviewed'], perms: ['tax.approve'] },
  return: { status: ['Reviewed', 'Approved'], perms: ['tax.review', 'tax.approve'] }, cancel: { status: ['Draft', 'Reviewed', 'Approved'], perms: ['tax.prepare'] },
  submit: { status: ['Approved'], perms: ['tax.result'] }, receive: { status: ['Submitted'], perms: ['tax.result'] }, decide: { status: ['Submitted', 'Received'], perms: ['tax.result'] },
  export: { status: ['Draft', 'Reviewed', 'Approved', 'Submitted', 'Received', 'Accepted', 'Rejected'], perms: ['tax.export'] },
  ledger: { status: ['Submitted', 'Received', 'Accepted'], perms: ['tax.result'] }, supplement: { status: ['Accepted'], perms: ['tax.prepare'] },
}
/** Có quyền này, hoặc quyền thiết lập (giữ như trước khi tách quyền thuế). */
export const mayTax = (perm: string, has: (p: string) => boolean) => has(perm) || has('config.manage')
/** Nút của bước chỉ hiện khi đúng trạng thái và đúng quyền; máy chủ vẫn là nơi quyết định. */
export const canStep = (step: TaxStep, status: string, has: (p: string) => boolean) => STEP[step].status.includes(status) && STEP[step].perms.some(p => mayTax(p, has))

/** Thời điểm người dùng ghi (ngày và giờ Việt Nam) thành mốc có múi giờ. */
export const vnMoment = (date: string, time: string) => `${date}T${time}:00+07:00`
export const isTime = (v: string) => /^([01]\d|2[0-3]):[0-5]\d$/.test(v)
