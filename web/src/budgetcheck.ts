import { get, post } from './api.ts'
import { askConfirm } from './ask.ts'
import { excessText, type BudgetControl, type BudgetExcess } from './taxbudget.ts'

export interface BudgetCheckLine { accountId: string; amount: string; costCenterId: string | null }
/** Dòng gửi kiểm tra ngân sách: Nợ là số dương, Có là số âm (khoản làm giảm chi phí không bao giờ bị báo vượt). */
export const signedLines = (lines: { accountId: string; side: 'D' | 'C'; amount: string | null; costCenterId?: string | null }[]): BudgetCheckLine[] =>
  lines.filter(l => l.accountId && l.amount && l.amount !== '0').map(l => ({ accountId: l.accountId, amount: l.side === 'C' ? `-${l.amount}` : l.amount!, costCenterId: l.costCenterId || null }))

/**
 * Hỏi lại khi chứng từ sắp lưu làm vượt ngân sách đã duyệt. Chỉ để báo sớm: chế độ Chặn do máy chủ kiểm khi gửi duyệt, ghi sổ.
 * Không xem được chế độ hoặc không kiểm được (thiếu quyền, mất kết nối) thì cho đi tiếp; true là người dùng vẫn lưu.
 */
export async function confirmBudget(date: string, lines: BudgetCheckLine[]): Promise<boolean> {
  if (lines.length === 0) return true
  const control = await get<{ control: BudgetControl }>('/budgets/control').then(r => r.control).catch(() => null)
  if (control === 'Off') return true
  const over = await post<BudgetExcess[]>('/budgets/check', { date, lines }).catch(() => [] as BudgetExcess[])
  if (over.length === 0) return true
  return askConfirm('Chứng từ làm vượt ngân sách', `${excessText(over)}${control === 'Block' ? ' Công ty đang để chế độ chặn: chứng từ lưu nháp được nhưng không gửi duyệt, ghi sổ được khi còn vượt.' : ''}`, 'Vẫn lưu')
}
