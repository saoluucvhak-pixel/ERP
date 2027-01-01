import type { NavIntent, NavKind, OpenType } from './navIntents'
import type { Cell, Column } from './cells.ts'

/** Đối chiếu dữ liệu liên phân hệ: phần không phụ thuộc giao diện (lọc, dẫn tới màn xử lý, dựng biên bản). Số chênh do máy chủ tính, web chỉ hiện. */
export type ReconcileStatus = 'Matched' | 'CarryOver' | 'Warning' | 'Difference'
export interface ReconcileTarget { screen: string; kind: NavKind | null; openType: OpenType | null; openId: string | null; tab: string | null; accountId: string | null; periodId: string | null; reportId: string | null; from: string | null; partnerId?: string | null }
export interface ReconcileLine { status: ReconcileStatus; check: string; reference: string; date: string | null; left: string | null; right: string | null; difference: string | null; unit: string | null; note: string; target: ReconcileTarget; /** Các dòng cùng khóa là một sai lệch của cùng một nguồn, máy chủ chỉ cộng một lần. */ incident?: string | null }
export interface ReconcileItem { code: string; group: number; title: string; status: ReconcileStatus; count: number; wrongCount: number; amount: string; pendingAmount: string; detail: string; lines: ReconcileLine[]; /** Số dòng Chờ xử lý, Cảnh báo trên đủ mọi dòng của mục (máy chủ đếm), vì lines có thể chỉ là phần đầu. */ carryOverCount?: number; warningCount?: number; /** Chênh ròng có dấu của các sự cố chênh lệch (vế thứ nhất trừ vế thứ hai); khác amount là tổng trị tuyệt đối. */ netAmount?: string; /** Máy chủ chưa liệt kê hết dòng vì chạm giới hạn an toàn, kể cả khi xem đủ. */ truncated?: boolean; /** Dấu phiên bản dữ liệu lúc máy chủ đọc mục này. */ dataVersion?: string | null }
export interface ReconcileReport { from: string; to: string; periodId: string | null; periodNo: number | null; overdueDays: number; matched: number; carryOver: number; warnings: number; differences: number; items: ReconcileItem[]; /** Dấu phiên bản dữ liệu của lần chạy: mục xem thêm, tệp xuất phải cùng dấu. */ dataVersion?: string | null }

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
  // Công nợ: chọn sẵn đúng tài khoản và đối tượng, xem tại ngày cuối của phạm vi (màn đích tự tải lại theo quyền hiện tại).
  if (t.screen === 'arap' && t.accountId) return { ...base, intent: { debt: { accountId: t.accountId, ...(t.partnerId ? { partnerId: t.partnerId } : {}) }, list: { ...range } } }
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
const FILTER_NOTE: Record<Filter, string> = { all: '', wrong: 'Số theo bộ lọc Chỉ xem mục lệch. ', pending: 'Số theo bộ lọc Chờ xử lý, chuyển kỳ. ', matched: '' }
const abs = (x: string | null) => (x == null ? '0' : x.startsWith('-') ? x.slice(1) : x)
/**
 * Dòng tổng hợp của biên bản. Không lọc thì lấy nguyên số máy chủ tính; có lọc thì số dòng, số chứng từ lệch, tiền chênh lệch và tiền chờ cộng từ đúng các dòng chi tiết đang lọc,
 * để tổng hợp theo lọc cộng lại được từ chi tiết theo lọc (mục phải có đủ dòng). Bộ lọc giữ dòng Chênh lệch thì tiền chênh lệch, chênh ròng lấy của máy chủ (máy chủ gộp theo sự cố).
 */
export const summaryRows = (items: ReconcileItem[], filter: Filter = 'all', add: (xs: string[]) => string = sumStrings): Cell[][] => items.map(i => {
  if (filter === 'all' || filter === 'matched') return [GROUP_VI[i.group] ?? '', i.title, STATUS_VI[i.status], String(i.wrongCount), String(i.count), i.amount, i.netAmount ?? '0', i.pendingAmount, i.detail]
  const lines = visibleLines(i.lines, filter), money = lines.filter(l => l.unit == null)
  const keepsDiff = linesOf[filter]('Difference')
  const wrongs = new Set(lines.filter(l => l.status === 'Difference').map(l => l.incident ?? l.target.openId ?? l.reference)).size
  const pending = add(money.filter(l => l.status !== 'Difference').map(l => abs(l.difference)))
  return [GROUP_VI[i.group] ?? '', i.title, STATUS_VI[i.status], String(wrongs), String(lines.length), keepsDiff ? i.amount : '0', keepsDiff ? i.netAmount ?? '0' : '0', pending, FILTER_NOTE[filter] + i.detail]
})
/** Cộng chuỗi số thập phân không qua số thực (đủ cho tiền hạch toán và nguyên tệ). */
export function sumStrings(xs: string[]): string {
  const scale = Math.max(0, ...xs.map(x => (x.split('.')[1] ?? '').length))
  const total = xs.reduce((t, x) => { const [a, b = ''] = x.replace('-', '').split('.'); const v = BigInt(a + b.padEnd(scale, '0')); return t + (x.startsWith('-') ? -v : v) }, 0n)
  const neg = total < 0n, digits = (neg ? -total : total).toString().padStart(scale + 1, '0')
  const out = scale ? `${digits.slice(0, -scale)}.${digits.slice(-scale)}`.replace(/\.?0+$/, '') : digits
  return (neg ? '-' : '') + out
}
/** Dòng chi tiết của biên bản; đơn vị trống là tiền hạch toán. */
export const detailRows = (items: ReconcileItem[], filter: Filter): Cell[][] =>
  items.flatMap(i => visibleLines(i.lines, filter).map(l => [i.title, STATUS_VI[l.status], l.check, l.reference, l.date, l.left, l.right, l.difference, l.unit ?? 'Tiền hạch toán', l.note]))
/** Một mục đã tải đủ dòng, kèm phạm vi (kỳ, ngày, số ngày quá hạn) của lần tải. */
export interface Loaded { scope: string; item: ReconcileItem }
/**
 * Mục mới tải đủ dòng thay mục rút gọn trong kết quả đang xem, chỉ khi cùng phạm vi và cùng dấu phiên bản dữ liệu với lần chạy tổng hợp:
 * phản hồi về muộn của kỳ cũ, hay mục đọc sau khi dữ liệu đã đổi, không được thay vào (hai kỳ cùng mã mục vẫn không lẫn).
 */
export const withFull = (items: ReconcileItem[], full: Record<string, Loaded>, scope: string, version?: string | null) =>
  items.map(i => { const f = full[i.code]; return f && f.scope === scope && !differs(f.item, version) ? f.item : i })
/** Mục đã tải đủ mà dữ liệu đổi sau lần chạy tổng hợp: phải chạy lại, không ghép số của hai thời điểm. */
export const differs = (i: ReconcileItem, version?: string | null) => !!version && !!i.dataVersion && i.dataVersion !== version
/** Mục đang hiện thiếu dòng: ít dòng hơn tổng máy chủ đếm, hoặc máy chủ báo chưa liệt kê hết (đúng 5.000 dòng trên tổng 5.000 vẫn có thể còn). */
export const isCut = (i: ReconcileItem) => i.lines.length < i.count || !!i.truncated
/** Cảnh báo của biên bản khi còn mục thiếu dòng sau khi đã tải đủ: phạm vi, số dòng đã xuất trên tổng, lý do; biên bản đó không dùng để ký xác nhận. */
export function gaps(items: ReconcileItem[]): string[] {
  const cut = items.filter(isCut)
  if (cut.length === 0) return []
  return ['BIÊN BẢN CHƯA ĐỦ DÒNG, không dùng để ký xác nhận.', ...cut.map(i => `${i.title}: đã xuất ${i.lines.length} trên ${i.count} dòng${i.truncated ? ', máy chủ chưa liệt kê hết vì chạm giới hạn an toàn; chọn khoảng ngày ngắn hơn' : ''}.`)]
}

/** Mục của đối chiếu số dư ban đầu dùng lại trung tâm: mã OPENING_ + mã mục của trung tâm. */
const OPENING_FROM_CENTER = new Set(['SUBLEDGER', 'INVENTORY', 'ASSETS', 'ADVANCES', 'LOANS', 'CASH'])
/**
 * Đủ dòng cho biên bản số dư ban đầu: mục dùng lại của trung tâm bị rút gọn (máy chủ trả tối đa 200 dòng mỗi mục) thì tải đủ từ trung tâm tại đúng ngày cắt,
 * giữ mã và tên mục của màn đầu kỳ. Mục riêng của màn đầu kỳ không bị rút gọn nên giữ nguyên.
 */
export async function openingFull(items: ReconcileItem[], cutoff: string, fetchItem: (code: string, day: string) => Promise<ReconcileItem>): Promise<ReconcileItem[]> {
  const out: ReconcileItem[] = []
  const changed = 'Dữ liệu đối chiếu đã thay đổi. Vui lòng chạy lại.'
  const versions = new Set(items.map(i => i.dataVersion).filter(Boolean))
  if (versions.size > 1) throw new Error(changed)
  for (const i of items) {
    const base = i.code.startsWith('OPENING_') ? i.code.slice('OPENING_'.length) : ''
    if (i.lines.length < i.count && OPENING_FROM_CENTER.has(base)) { const f = await fetchItem(base, cutoff)
      if (f.count !== i.count || (i.dataVersion ?? null) !== (f.dataVersion ?? null)) throw new Error(changed)
      out.push({ ...f, code: i.code, title: i.title }) } else out.push(i)
  }
  return out
}
