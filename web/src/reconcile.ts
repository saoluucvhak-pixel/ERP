import type { NavIntent, NavKind, OpenType } from './navIntents'
import type { Cell, Column } from './cells.ts'

/** Đối chiếu dữ liệu liên phân hệ: phần không phụ thuộc giao diện (lọc, dẫn tới màn xử lý, dựng biên bản). Số chênh do máy chủ tính, web chỉ hiện. */
export type ReconcileStatus = 'Matched' | 'CarryOver' | 'Warning' | 'Difference'
export interface ReconcileTarget { screen: string; kind: NavKind | null; openType: OpenType | null; openId: string | null; tab: string | null; accountId: string | null; periodId: string | null; reportId: string | null; from: string | null; partnerId?: string | null }
export interface ReconcileLine { status: ReconcileStatus; check: string; reference: string; date: string | null; left: string | null; right: string | null; difference: string | null; unit: string | null; note: string; target: ReconcileTarget; /** Các dòng cùng khóa là một sai lệch của cùng một nguồn, máy chủ chỉ cộng một lần. */ incident?: string | null }
export interface ReconcileItem { code: string; group: number; title: string; status: ReconcileStatus; count: number; wrongCount: number; amount: string; pendingAmount: string; detail: string; lines: ReconcileLine[]; /** Số dòng Chờ xử lý, Cảnh báo trên đủ mọi dòng của mục (máy chủ đếm), vì lines có thể chỉ là phần đầu. */ carryOverCount?: number; warningCount?: number; /** Chênh ròng có dấu của các sự cố chênh lệch (vế thứ nhất trừ vế thứ hai); khác amount là tổng trị tuyệt đối. */ netAmount?: string }
export interface ReconcileReport { from: string; to: string; periodId: string | null; periodNo: number | null; overdueDays: number; matched: number; carryOver: number; warnings: number; differences: number; items: ReconcileItem[] }

export const STATUS_VI: Record<ReconcileStatus, string> = { Matched: 'Khớp', CarryOver: 'Chờ xử lý, chuyển kỳ', Warning: 'Cảnh báo', Difference: 'Chênh lệch' }
export const STATUS_COLOR: Record<ReconcileStatus, string> = { Matched: 'var(--ok)', CarryOver: 'var(--muted)', Warning: 'var(--warn)', Difference: 'var(--danger)' }
export const GROUP_VI: Record<number, string> = { 1: 'Sổ cái và các sổ chi tiết', 2: 'Giữa các màn nghiệp vụ, thuế và báo cáo' }

/** Giá trị của ô Kỳ kế toán khi đối chiếu tại một ngày; ngày nằm ở `to`. */
export const ONE_DAY = 'day'
/** Tham số phạm vi gửi máy chủ: một kỳ, một ngày, hoặc khoảng ngày. */
export const scopeQuery = (v: { periodId: string; from: string; to: string }) => v.periodId === ONE_DAY ? `asOf=${v.to}` : v.periodId ? `periodId=${v.periodId}` : `from=${v.from}&to=${v.to}`

export type Filter = 'all' | 'wrong' | 'pending' | 'matched'
export const FILTERS: { key: Filter; label: string }[] = [{ key: 'all', label: 'Tất cả' }, { key: 'wrong', label: 'Chỉ xem mục lệch' }, { key: 'pending', label: 'Chờ xử lý, chuyển kỳ' }, { key: 'matched', label: 'Đã khớp' }]

const wrong = (s: ReconcileStatus) => s === 'Difference' || s === 'Warning'
const linesOf: Record<Filter, (s: ReconcileStatus) => boolean> = { all: () => true, wrong, pending: s => s === 'CarryOver', matched: () => false }

/** Mục hiện theo bộ lọc. Mục lệch vẫn có thể chứa khoản chuyển kỳ, nên bộ lọc "Chờ xử lý" xét từng dòng chứ không chỉ kết luận chung của mục. */
export function visible(item: ReconcileItem, filter: Filter): boolean {
  if (filter === 'all') return true
  if (filter === 'matched') return item.status === 'Matched'
  if (filter === 'wrong') return wrong(item.status)
  return item.status === 'CarryOver' || (item.carryOverCount ?? 0) > 0 || item.lines.some(l => l.status === 'CarryOver')
}
export const visibleLines = (lines: ReconcileLine[], filter: Filter) => lines.filter(l => linesOf[filter](l.status))

const DATED = new Set(['arap', 'depreciation', 'loans', 'stock', 'bank', 'vat', 'tb'])
/** Nơi xử lý của một dòng: mở đúng hồ sơ nếu có, không thì mở màn ở đúng tab, tài khoản, kỳ đang đối chiếu. */
export function goTo(t: ReconcileTarget, range: { from: string; to: string }): { screen: string; kind?: NavKind; intent?: NavIntent } {
  const base = { screen: t.screen, kind: t.kind ?? undefined }
  if (t.openType && t.openId) return { ...base, intent: { open: { type: t.openType, id: t.openId }, ...(t.openType === 'stockDocument' ? { stockTab: 'docs' as const } : {}) } }
  if (t.accountId) return { ...base, intent: { ledger: { accountId: t.accountId, ...range } } }
  if (t.reportId) return { ...base, intent: { report: { definitionId: t.reportId, from: t.from ?? range.from, to: range.to } } }
  if (t.screen === 'setup') return { ...base, intent: t.tab ? { setupTab: t.tab } : undefined }
  const intent: NavIntent = {}
  if (t.tab) { if (t.screen === 'stock') intent.stockTab = t.tab as NavIntent['stockTab']; else intent.tab = t.tab }
  if (t.periodId) intent.periodId = t.periodId
  if (DATED.has(t.screen)) intent.list = { ...range }
  return { ...base, intent: Object.keys(intent).length > 0 ? intent : undefined }
}

export const SUMMARY_COLUMNS: Column[] = [{ header: 'Nhóm', width: 34 }, { header: 'Mục đối chiếu', width: 44 }, { header: 'Kết quả', width: 22 }, { header: 'Chứng từ, đối tượng lệch', numeric: true }, { header: 'Tổng số dòng', numeric: true }, { header: 'Tiền chênh lệch (trị tuyệt đối)', numeric: true }, { header: 'Chênh ròng', numeric: true }, { header: 'Tiền chờ xử lý, cảnh báo', numeric: true }, { header: 'Số liệu đã so', width: 70 }]
export const DETAIL_COLUMNS: Column[] = [{ header: 'Mục đối chiếu', width: 34 }, { header: 'Mức', width: 18 }, { header: 'Phép đối chiếu', width: 34 }, { header: 'Chứng từ, đối tượng', width: 34 }, { header: 'Ngày' }, { header: 'Vế thứ nhất', numeric: true }, { header: 'Vế thứ hai', numeric: true }, { header: 'Chênh lệch', numeric: true }, { header: 'Đơn vị' }, { header: 'Nguyên nhân, cách xử lý', width: 70 }]
export const summaryRows = (items: ReconcileItem[]): Cell[][] => items.map(i => [GROUP_VI[i.group] ?? '', i.title, STATUS_VI[i.status], String(i.wrongCount), String(i.count), i.amount, i.netAmount ?? '0', i.pendingAmount, i.detail])
/** Dòng chi tiết của biên bản; đơn vị trống là tiền hạch toán. */
export const detailRows = (items: ReconcileItem[], filter: Filter): Cell[][] =>
  items.flatMap(i => visibleLines(i.lines, filter).map(l => [i.title, STATUS_VI[l.status], l.check, l.reference, l.date, l.left, l.right, l.difference, l.unit ?? 'Tiền hạch toán', l.note]))
/** Mục mới tải đủ dòng thay mục rút gọn trong kết quả đang xem. */
export const withFull = (items: ReconcileItem[], full: Record<string, ReconcileItem>) => items.map(i => full[i.code] ?? i)
export const isCut = (i: ReconcileItem) => i.lines.length < i.count
