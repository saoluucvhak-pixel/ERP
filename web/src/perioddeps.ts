/** Bảng phụ thuộc việc cuối kỳ: kiểu dữ liệu, chữ trạng thái và dòng xuất Excel (không phụ thuộc giao diện). */
export interface DependencyStep {
  order: number; code: string; title: string; status: string; amount: string | null; voucherNumber: string | null; voucherId: string | null; ranAt: string | null; ranBy: string | null
  changedAfter: number; changedExample: string | null; dependsOn: string[]; rerunBecause: string[]; detail: string; screen: string; permission: string; canAct: boolean
}
export interface DependencyBoard { periodId: string; periodNo: number; from: string; to: string; periodStatus: string; steps: DependencyStep[] }

export const DEP_STATUS_VI: Record<string, string> = { Ok: 'Đã chạy, không đổi', NotRun: 'Chưa chạy', Pending: 'Còn chứng từ chưa xong', Stale: 'Dữ liệu đổi sau lần chạy', Rerun: 'Phải chạy lại', NotApplicable: 'Không áp dụng' }
export const DEP_COLOR: Record<string, string> = { Ok: 'var(--ok, #2f855a)', NotRun: 'var(--warn, #b7791f)', Pending: 'var(--warn, #b7791f)', Stale: 'var(--danger)', Rerun: 'var(--danger)', NotApplicable: 'var(--muted, #666)' }

/** Dòng xuất Excel của bảng phụ thuộc. */
export const dependencyRows = (b: DependencyBoard) => b.steps.map(s => [String(s.order), s.title, DEP_STATUS_VI[s.status] ?? s.status, s.amount, s.voucherNumber ?? '', s.ranAt ? new Date(s.ranAt).toLocaleString('vi-VN') : '', s.ranBy ?? '',
  s.changedAfter ? String(s.changedAfter) : '', s.rerunBecause.join(', '), s.dependsOn.join(', '), s.detail])

