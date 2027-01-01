import { get } from './api'
import { loadEveryPage } from './versionedPages'

type Page<T> = { items: T[]; total: number }
const query = (where: Record<string, string>, skip: number, take: number) => new URLSearchParams({ ...where, page: String(skip / take + 1), pageSize: String(take) })

/** Mọi đơn hàng thỏa điều kiện, cho các ô chọn đơn: danh sách không trang chỉ trả 500 đơn mới nhất, đơn cũ còn dở sẽ không chọn được. */
export const everyOrder = <T extends { id: string }>(where: Record<string, string>) => loadEveryPage<T>((skip, take) => get<Page<T>>(`/orders?${query(where, skip, take)}`), o => o.id, { size: 200 })

/** Mọi hóa đơn thỏa điều kiện, cho các ô chọn hóa đơn gốc. */
export const everyInvoice = <T extends { id: string }>(where: Record<string, string>) => loadEveryPage<T>((skip, take) => get<Page<T>>(`/invoices?${query(where, skip, take)}`), i => i.id, { size: 200 })
