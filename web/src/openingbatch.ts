import { parseMoney } from './money.ts'

/** Đợt chuyển số đầu kỳ (rà soát đợt 23): kiểu dữ liệu, tên phân hệ, trạng thái đối chiếu và cách đọc tổng kiểm soát dán từ Excel. */
export interface OpeningBatchTotal { accountCode: string; accountName?: string; debit: string; credit: string }
export interface OpeningBatchEntry { kind: string; voucherNumber: string | null; documents: string | null; reason: string | null; createdAt: string; createdBy: string; released: boolean }
export interface OpeningBatch {
  id: string; code: string; version: number; cutoff: string; fiscalYear: string; currency: string; sourceSystem: string; noOpening: boolean; noOpeningReason: string | null
  modules: string[]; clearingAccountCode: string | null; warehouses: string[]; expectedLines: number | null; note: string | null; status: 'Draft' | 'Checked' | 'Cancelled'
  createdBy: string; createdAt: string; checkedBy: string | null; checkedAt: string | null; rowVersion: number; totals: OpeningBatchTotal[]; entries: OpeningBatchEntry[]
}
export interface OpeningBatchForm {
  code: string; cutoff: string; sourceSystem: string; modules: string[]; clearingAccountCode: string; warehouseCodes: string[]; expectedLines: string
  totals: OpeningBatchTotal[]; noOpening: boolean; noOpeningReason: string; note: string
}

export const MODULES: { code: string; label: string; detail: boolean }[] = [
  { code: 'GL', label: 'Số dư tài khoản', detail: true }, { code: 'ARAP', label: 'Công nợ khách hàng, nhà cung cấp', detail: true }, { code: 'STOCK', label: 'Tồn kho', detail: true },
  { code: 'ASSETS', label: 'TSCĐ, CCDC', detail: true }, { code: 'CASH', label: 'Quỹ, tiền gửi', detail: true }, { code: 'ADVANCES', label: 'Tạm ứng', detail: true },
  { code: 'LOANS', label: 'Vay', detail: true }, { code: 'PREPAID', label: 'Chi phí trả trước', detail: true }, { code: 'WIP', label: 'Chi phí sản xuất dở dang', detail: false },
]

export const STATE_VI: Record<string, string> = { NotApplicable: 'Chưa áp dụng', InsufficientData: 'Chưa đủ dữ liệu', Difference: 'Có chênh lệch', Reconciled: 'Đã đối chiếu' }
export const STATE_COLOR: Record<string, string> = { NotApplicable: 'var(--muted)', InsufficientData: 'var(--warning, #b45309)', Difference: 'var(--danger)', Reconciled: 'var(--ok, #15803d)' }
export const BATCH_STATUS_VI: Record<string, string> = { Draft: 'Đang khai', Checked: 'Đã kiểm', Cancelled: 'Đã bỏ' }

export const emptyForm = (cutoff = ''): OpeningBatchForm => ({ code: '', cutoff, sourceSystem: '', modules: ['GL'], clearingAccountCode: '', warehouseCodes: [], expectedLines: '', totals: [], noOpening: false, noOpeningReason: '', note: '' })

export const formOf = (b: OpeningBatch): OpeningBatchForm => ({
  code: b.code, cutoff: b.cutoff, sourceSystem: b.sourceSystem, modules: [...b.modules], clearingAccountCode: b.clearingAccountCode ?? '', warehouseCodes: [...b.warehouses],
  expectedLines: b.expectedLines == null ? '' : String(b.expectedLines), totals: b.totals.map(t => ({ accountCode: t.accountCode, debit: t.debit, credit: t.credit })),
  noOpening: b.noOpening, noOpeningReason: b.noOpeningReason ?? '', note: b.note ?? '',
})

/** Chữ số tiền như ô nhập tiền (dấu chấm phân cách nghìn, phẩy thập phân); ô trống là 0. Trả null nếu không đọc được. */
export function amountText(raw: string): string | null {
  return raw.trim() === '' ? '0' : parseMoney(raw)
}

/**
 * Tổng kiểm soát dán từ Excel: mỗi dòng "mã TK, dư Nợ, dư Có" cách nhau bằng tab hoặc dấu chấm phẩy. Dòng tiêu đề (không có số) bỏ qua.
 * Trả danh sách dòng đọc được và lỗi theo số dòng; không tự gộp hai dòng cùng tài khoản.
 */
export function parseTotals(text: string): { rows: OpeningBatchTotal[]; errors: string[] } {
  const rows: OpeningBatchTotal[] = [], errors: string[] = []
  text.split(/\r?\n/).forEach((line, i) => {
    if (!line.trim()) return
    const cells = line.split(/\t|;/).map(c => c.trim())
    const [code, dr = '', cr = ''] = cells
    if (!code) { errors.push(`Dòng ${i + 1}: thiếu mã tài khoản.`); return }
    const debit = amountText(dr), credit = amountText(cr)
    if (debit === null || credit === null) { if (i === 0) return; errors.push(`Dòng ${i + 1}: số tiền của TK ${code} không đọc được.`); return }
    rows.push({ accountCode: code.toUpperCase(), debit, credit })
  })
  return { rows, errors }
}

export function batchBody(f: OpeningBatchForm) {
  return {
    code: f.code.trim(), cutoff: f.cutoff, sourceSystem: f.sourceSystem.trim(), modules: f.noOpening ? [] : f.modules,
    clearingAccountCode: f.noOpening || !f.modules.includes('STOCK') ? null : f.clearingAccountCode || null,
    warehouseCodes: f.noOpening || !f.modules.includes('STOCK') ? [] : f.warehouseCodes,
    expectedLines: f.noOpening || f.expectedLines.trim() === '' ? null : Number(f.expectedLines),
    totals: f.noOpening ? [] : f.totals.filter(t => t.accountCode.trim()).map(t => ({ accountCode: t.accountCode.trim().toUpperCase(), debit: amountText(t.debit) ?? t.debit, credit: amountText(t.credit) ?? t.credit })),
    noOpening: f.noOpening, noOpeningReason: f.noOpening ? f.noOpeningReason.trim() : null, note: f.note.trim() || null,
  }
}

/** Điều còn thiếu trước khi gửi (máy chủ vẫn kiểm lại). */
export function formProblem(f: OpeningBatchForm): string | null {
  if (!f.code.trim()) return 'Ghi mã đợt.'
  if (!f.cutoff) return 'Chọn ngày cắt.'
  if (!f.sourceSystem.trim()) return 'Ghi hệ thống nguồn của số liệu.'
  if (f.noOpening) return f.noOpeningReason.trim().length < 5 ? 'Ghi lý do không có số đầu kỳ.' : null
  if (f.modules.length === 0) return 'Chọn ít nhất một phân hệ.'
  if (f.modules.includes('STOCK') && (!f.clearingAccountCode || f.warehouseCodes.length === 0)) return 'Đợt có tồn kho phải chọn TK trung gian và các kho có tồn đầu kỳ.'
  if (f.expectedLines.trim() && !/^\d+$/.test(f.expectedLines.trim())) return 'Số dòng nguồn là số nguyên không âm.'
  const bad = f.totals.find(t => t.accountCode.trim() && (amountText(t.debit) === null || amountText(t.credit) === null))
  if (bad) return `Số tiền của TK ${bad.accountCode} không đọc được.`
  return null
}
