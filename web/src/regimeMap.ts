import { addMoney, parseSignedMoney } from './money.ts'

/** Dòng đề xuất ánh xạ tài khoản do máy chủ trả. Số dư có dấu: Nợ dương, Có âm. */
export interface ProposalRow { sourceCode: string; sourceName: string; targetCode: string | null; targetName: string | null; used: boolean; balance: string; note: string | null; /** Máy chủ đánh dấu dòng cần người lập xem lại. */ review: boolean }
export interface SplitEdit { targetCode: string; amount: string; partnerCode: string }
export interface MapEdit extends Omit<ProposalRow, 'targetCode'> { targetCode: string; splits: SplitEdit[] }
export interface MapInput { sourceCode: string; targetCode: string | null; splits: { targetCode: string; amount: string; partnerCode: string | null }[] | null }

const code = (s: string) => s.trim().toUpperCase()

/** Dòng hiện sẵn trên màn: máy chủ yêu cầu xem, hoặc người lập đã đổi / tách. Dòng giữ nguyên số hiệu chỉ hiện khi chọn xem hết. */
export const needsReview = (r: MapEdit) => r.review || r.splits.length > 0 || code(r.targetCode) !== r.sourceCode

export const editOf = (r: ProposalRow): MapEdit => ({ ...r, targetCode: r.targetCode ?? '', splits: [] })

/** Mở lại hồ sơ nháp: lấy số dư, ghi chú hiện tại của máy chủ và giữ lựa chọn đã lưu. */
export function fromInput(rows: ProposalRow[], saved: MapInput[]): MapEdit[] {
  const by = new Map(saved.map(m => [m.sourceCode, m]))
  return rows.map(r => {
    const m = by.get(r.sourceCode)
    return m ? { ...editOf(r), targetCode: m.targetCode ?? '', splits: (m.splits ?? []).map(s => ({ targetCode: s.targetCode, amount: s.amount, partnerCode: s.partnerCode ?? '' })) } : editOf(r)
  })
}

/** Số dư còn ở tài khoản đích chính sau khi tách; null khi có số tách chưa đọc được. */
export function splitLeft(r: MapEdit): string | null {
  const amounts = r.splits.map(s => parseSignedMoney(s.amount))
  if (amounts.some(a => a === null)) return null
  return addMoney([r.balance, ...amounts.map(a => (a!.startsWith('-') ? a!.slice(1) : Number(a) === 0 ? '0' : '-' + a))])
}

/** Lỗi nhập có thể thấy ngay trên màn; điều kiện nghiệp vụ do máy chủ kiểm tra khi mô phỏng. */
export function mapErrors(rows: MapEdit[]): { sourceCode: string; message: string }[] {
  const out: { sourceCode: string; message: string }[] = []
  for (const r of rows) {
    if (!code(r.targetCode) && Number(r.balance) !== 0) out.push({ sourceCode: r.sourceCode, message: `TK ${r.sourceCode} còn số dư, chưa chọn tài khoản đích.` })
    for (const s of r.splits) {
      if (!code(s.targetCode)) out.push({ sourceCode: r.sourceCode, message: `TK ${r.sourceCode}: phần tách chưa có tài khoản đích.` })
      if (parseSignedMoney(s.amount) === null) out.push({ sourceCode: r.sourceCode, message: `TK ${r.sourceCode}: số tách "${s.amount}" không đọc được.` })
    }
  }
  return out
}

export const toMap = (rows: MapEdit[]): MapInput[] => rows.map(r => ({
  sourceCode: r.sourceCode, targetCode: code(r.targetCode) || null,
  splits: r.splits.length === 0 ? null : r.splits.map(s => ({ targetCode: code(s.targetCode), amount: parseSignedMoney(s.amount) ?? s.amount, partnerCode: code(s.partnerCode) || null })),
}))
