import { mergeById } from './mergeById.ts'

/**
 * Một trang của danh sách lọc ở máy chủ. `next` là vị trí dòng cuối của trang (chuỗi mờ, gửi trả lại nguyên vẹn qua `after`): trang sau lấy các dòng đứng sau dòng đó
 * theo thứ tự danh sách, nên dòng mới chen vào hay dòng rời bộ lọc giữa hai lần tải không làm sót hay lặp dòng. `next` null là hết; không có `next` thì máy chủ chưa hỗ trợ, tải theo số thứ tự.
 */
export interface ListPage<T> { items: T[]; total: number; next?: string | null }

/** Nối trang vừa tải vào phần đã có; vị trí tải tiếp lấy theo trang mới. */
export function appendPage<T extends { id: string }>(prev: ListPage<T>, page: ListPage<T>): ListPage<T> {
  return { items: mergeById(prev.items, page.items), total: page.total, ...(page.next !== undefined ? { next: page.next } : {}) }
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
