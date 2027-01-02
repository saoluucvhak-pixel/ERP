import { formatMoney } from './money.ts'
import { mergeById } from './mergeById.ts'

/**
 * Một trang của danh sách lọc ở máy chủ. `next` là vị trí dòng cuối của trang (chuỗi mờ, gửi trả lại nguyên vẹn qua `after`): trang sau lấy các dòng đứng sau dòng đó
 * theo thứ tự danh sách, nên dòng mới chen vào hay dòng rời bộ lọc giữa hai lần tải không làm sót hay lặp dòng. `next` null là hết; không có `next` thì máy chủ chưa hỗ trợ, tải theo số thứ tự.
 */
export interface ListPage<T> { version?: string; items: T[]; total: number; next?: string | null; sums?: ListSum[] | null }

/**
 * Tổng một cột tiền của TOÀN BỘ kết quả lọc do máy chủ cộng (đợt 6), không phải của các dòng đang tải. `currency` null là tiền ghi sổ;
 * nguyên tệ mỗi loại tiền một dòng, không bao giờ cộng chung.
 */
export interface ListSum { key: string; currency: string | null; amount: string }

const changedMessage = 'Dữ liệu đã thay đổi trong lúc tải. Hãy tải lại danh sách để cập nhật cả dòng và tổng.'

export async function checkedPage<T>(read: () => Promise<string>, fetchPage: () => Promise<ListPage<T>>, previous?: string): Promise<ListPage<T>> {
  const version = previous ?? await read()
  const page = await fetchPage()
  if (!version || version !== await read()) throw new Error(changedMessage)
  return { ...page, version }
}

/** Nối trang vừa tải vào phần đã có; vị trí tải tiếp lấy theo trang mới. */
export function appendPage<T extends { id: string }>(prev: ListPage<T>, page: ListPage<T>): ListPage<T> {
  // Máy chủ chỉ cộng ở lần tải đầu: trang sau không mang tổng thì giữ tổng cũ (cùng bộ lọc).
  if (prev.version !== page.version || (prev.version && prev.total !== page.total)) throw new Error(changedMessage)
  const sums = page.sums ?? prev.sums
  return { ...(prev.version ? { version: prev.version } : {}), items: mergeById(prev.items, page.items), total: page.total, ...(page.next !== undefined ? { next: page.next } : {}), ...(sums ? { sums } : {}) }
}

/**
 * `hasMore`: còn trang để tải. `changed`: đã tải đến cuối mà số dòng khác tổng máy chủ đếm lúc này, nghĩa là danh sách vừa đổi giữa các lần tải
 * (có dòng mới ở đầu, hoặc dòng đã tải nay rời bộ lọc): người dùng nên tải lại để thấy đúng.
 */
export function pageState<T>(p: ListPage<T> | null): { hasMore: boolean; changed: boolean } {
  if (!p) return { hasMore: false, changed: false }
  if (p.next === undefined) return { hasMore: p.items.length < p.total, changed: false }
  return { hasMore: p.next !== null, changed: p.next === null && p.items.length !== p.total }
}

/** Tham số tải tiếp: có vị trí dòng cuối thì gửi `after`, không thì gửi số dòng đã có. */
export const afterParams = (after: string | undefined, skip: number): Record<string, string> => (after ? { after } : { skip: String(skip) })

/**
 * Đọc mọi trang theo vị trí dòng cuối. Dòng đã đọc không bị đọc lại dù có dòng mới chen vào; khóa trùng (máy chủ cũ, tải theo số thứ tự) giữ bản đọc sau.
 */
export async function everyPage<T extends { id: string }>(page: (after: string | undefined, skip: number) => Promise<ListPage<T> & { hasMore?: boolean }>): Promise<T[]> {
  const seen = new Map<string, T>()
  let after: string | undefined, skip = 0
  for (;;) {
    const p = await page(after, skip)
    for (const x of p.items) seen.set(x.id, x)
    skip += p.items.length
    const more = p.next !== undefined ? p.next !== null : !!p.hasMore
    if (!more || p.items.length === 0) return [...seen.values()]
    after = p.next ?? undefined
  }
}

/** Trần chung của danh sách máy chủ trả một lần (`ListLimits.Rows` ở máy chủ). */
export const LIST_LIMIT = 5000

/** Máy chủ trả đúng trần thì có thể còn dòng cũ hơn chưa tải: báo, không để bộ lọc, ô tìm báo "không có" trong khi dòng vẫn còn (lỗi 17). */
export const cappedNote = (rows: number, limit = LIST_LIMIT): string | null =>
  (rows >= limit ? `Danh sách chỉ tải ${limit.toLocaleString('vi-VN')} dòng mới nhất, có thể còn dòng cũ hơn chưa hiện. Thu hẹp khoảng ngày hoặc điều kiện để xem đủ.` : null)

/** Từ ngày sau đến ngày: danh sách chắc chắn trống, báo để người dùng sửa thay vì tưởng không có dữ liệu (lỗi 19). */
export const dateRangeProblem = (from: string, to: string): string | null => (from && to && from > to ? 'Từ ngày đang sau Đến ngày nên không có dòng nào. Sửa lại khoảng ngày.' : null)

/**
 * Dòng cộng của toàn bộ kết quả lọc: "Cộng 25 dòng khớp bộ lọc: tiền hàng 1.200.000; thuế 120.000; nguyên tệ 150 USD, 20 EUR".
 * `labels` đặt tên và thứ tự các phần; phần không có nhãn thì bỏ. Không có tổng (máy chủ cũ) thì null, để màn không hiện số chỉ của trang đang tải.
 */
export function sumsText(total: number, sums: ListSum[] | null | undefined, labels: Record<string, string>): string | null {
  if (!sums) return null
  const parts = Object.entries(labels).flatMap(([key, label]) => {
    const mine = sums.filter(x => x.key === key)
    if (mine.length === 0) return []
    return [`${label} ${mine.map(x => `${formatMoney(x.amount)}${x.currency ? ` ${x.currency}` : ''}`).join(', ')}`]
  })
  return `Cộng ${total.toLocaleString('vi-VN')} dòng khớp bộ lọc${parts.length ? `: ${parts.join('; ')}` : ''}`
}

/** Dòng cộng cho Excel, bản in: cùng số với chân danh sách, cột tiền đặt đúng chỗ; phần có nhiều loại tiền thì mỗi loại một dòng. */
export function sumsRows(total: number, sums: ListSum[] | null | undefined, width: number, at: Record<string, number>): (string | null)[][] {
  if (!sums) return []
  const keys = Object.keys(at), currencies = [...new Set(sums.filter(x => keys.includes(x.key)).map(x => x.currency))]
  return currencies.map((cur, i) => {
    const row: (string | null)[] = Array.from({ length: width }, () => null)
    row[0] = i === 0 ? `Cộng ${total} dòng${cur ? `, ${cur}` : ''}` : `Cộng ${cur ?? 'tiền ghi sổ'}`
    for (const [key, col] of Object.entries(at)) { const x = sums.find(y => y.key === key && y.currency === cur); if (x) row[col] = x.amount }
    return row
  })
}
