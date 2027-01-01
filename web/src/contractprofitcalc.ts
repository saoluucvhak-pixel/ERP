/** Lãi lỗ theo hợp đồng: phần không phụ thuộc giao diện. */
export type Basis = 'NetRevenue' | 'Quantity' | 'Cost' | 'Manual'
export const BASIS_VI: Record<Basis, string> = { NetRevenue: 'Doanh thu thuần', Quantity: 'Sản lượng (cùng đơn vị tính)', Cost: 'Giá vốn', Manual: 'Nhập trọng số (ví dụ giờ công)' }

/** Mã tài khoản gõ cách nhau bằng dấu phẩy, chấm phẩy hoặc khoảng trắng. */
export const accountCodes = (text: string) => text.split(/[\s,;]+/).map(c => c.trim()).filter(c => c.length > 0)

/** Bộ lọc gửi tính lãi lỗ hợp đồng, đã chuẩn hóa để so: mã tài khoản viết hoa, bỏ trùng, xếp; trọng số chỉ khi chia thủ công, bỏ ô trống. */
export interface ProfitQuery { from: string; to: string; overheadAccounts: string[]; basis: Basis; manualWeights: Record<string, string> | null }
export function profitQuery(v: { from: string; to: string; accounts: string; basis: Basis }, weights: Record<string, string>): ProfitQuery {
  const manualWeights = v.basis === 'Manual' ? Object.fromEntries(Object.entries(weights).map(([k, w]) => [k, w.trim()] as const).filter(([, w]) => w).sort(([a], [b]) => a.localeCompare(b))) : null
  return { from: v.from, to: v.to, overheadAccounts: [...new Set(accountCodes(v.accounts).map(c => c.toUpperCase()))].sort(), basis: v.basis, manualWeights }
}

/** Các điều kiện đã đổi so với lần tính đang hiện (rỗng: kết quả còn đúng với bộ lọc trên màn). */
export function changedSince(shown: ProfitQuery, now: ProfitQuery): string[] {
  const out: string[] = []
  if (shown.from !== now.from) out.push('từ ngày')
  if (shown.to !== now.to) out.push('đến ngày')
  if (shown.overheadAccounts.join(',') !== now.overheadAccounts.join(',')) out.push('tài khoản chi phí chung')
  if (shown.basis !== now.basis) out.push('tiêu thức chia')
  else if (JSON.stringify(shown.manualWeights) !== JSON.stringify(now.manualWeights)) out.push('trọng số')
  return out
}
