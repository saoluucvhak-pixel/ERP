import { subMoney } from './money.ts'

/** Trạng thái biên bản hậu kiểm bằng lời. */
export function reinspectionStatusLabel(status: string): string {
  switch (status) {
    case 'Pending': return 'Chờ duyệt'
    case 'Approved': return 'Đã duyệt'
    case 'Cancelled': return 'Đã hủy'
    default: return status
  }
}

/** Dòng hậu kiểm có lượng đạt thấp hơn biên bản lúc ghi sổ, kèm phần không đạt thêm (số dương, dạng số thập phân của API). */
export function rejectedLines<T extends { originalAcceptedQty: string | number; acceptedQty: string | number }>(lines: T[]): { line: T; less: string }[] {
  const out: { line: T; less: string }[] = []
  for (const line of lines) {
    const less = subMoney(String(line.originalAcceptedQty), String(line.acceptedQty))
    if (less.startsWith('-') || /^0(\.0*)?$/.test(less)) continue
    out.push({ line, less })
  }
  return out
}
