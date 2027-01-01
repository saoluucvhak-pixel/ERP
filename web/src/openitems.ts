/**
 * Danh sách khoản công nợ còn mở dùng để chọn khoản cần tất toán (trả hộ nhà cung cấp, trừ lương khi quyết toán tạm ứng, chuyển nợ thành vốn).
 * ERP 25: trạng thái tải gắn với ĐỦ bộ điều kiện (loại nghiệp vụ, công ty, tài khoản, đối tượng, ngày), nên đổi ngày là tải lại theo ngày mới;
 * phân biệt đang tải, lỗi (có Thử lại), rỗng; phản hồi về muộn của lần tải cũ bị bỏ; lựa chọn chỉ được coi là hợp lệ khi đúng danh sách
 * của bộ điều kiện đang hiện đã tải xong và còn chứa nó. Máy chủ vẫn kiểm lại ngày, đối tượng và số còn mở lúc lưu.
 */
import { useReducer, useState } from 'react'

export interface OpenQuery {
  /** Loại nghiệp vụ, quyết định cách lọc danh sách (VD trả nhà cung cấp lấy khoản Có, rút vốn lấy khoản Nợ). */
  scope: string
  company: string
  accountId: string
  partnerId: string
  /** Ngày xem số còn mở (ngày quyết toán, ngày góp / rút). */
  asOf: string
}

export type OpenLoad<T> = { status: 'loading' } | { status: 'error'; error: Error } | { status: 'ready'; items: readonly T[] }

/** Khóa của bộ điều kiện; rỗng khi còn thiếu tài khoản, đối tượng hoặc ngày (chưa có gì để tải). */
export const openKey = (q: OpenQuery | null | undefined) =>
  q && q.accountId && q.partnerId && q.asOf ? JSON.stringify([q.scope, q.company, q.accountId, q.partnerId, q.asOf]) : ''

export class OpenItemsLoader<T> {
  private states = new Map<string, OpenLoad<T>>()
  private tickets = new Map<string, number>()
  private seq = 0
  private readonly fetcher: (q: OpenQuery) => Promise<readonly T[]>
  private readonly notify: () => void
  constructor(fetcher: (q: OpenQuery) => Promise<readonly T[]>, notify: () => void) { this.fetcher = fetcher; this.notify = notify }

  /** Trạng thái tải của đúng bộ điều kiện; null khi chưa đủ điều kiện hoặc chưa yêu cầu tải. */
  get(q: OpenQuery | null | undefined): OpenLoad<T> | null {
    const key = openKey(q)
    return key ? this.states.get(key) ?? null : null
  }

  /** Tải nếu bộ điều kiện chưa từng được tải. Lần tải lỗi không tự tải lại (tránh gọi liên tục khi mạng hỏng): người dùng bấm Thử lại. */
  ensure(q: OpenQuery | null | undefined) {
    const key = openKey(q)
    if (key && q && !this.states.has(key)) this.fetch(key, q)
  }

  /** Tải lại bộ điều kiện (sau lỗi mạng, hoặc để lấy số mới); lần tải trước của cùng điều kiện còn trên đường về bị bỏ. */
  retry(q: OpenQuery | null | undefined) {
    const key = openKey(q)
    if (key && q) this.fetch(key, q)
  }

  /** Bỏ hết danh sách đã tải (đóng hộp, lưu xong): lần mở sau lấy số còn mở mới; phản hồi đang về của các lần cũ đều bị bỏ. */
  reset() {
    if (this.states.size === 0 && this.tickets.size === 0) return
    this.states.clear(); this.tickets.clear()
    this.notify()
  }

  /** Khoản đã chọn, chỉ khi danh sách của đúng bộ điều kiện đã tải xong và còn chứa nó; ngược lại null (đang tải, lỗi, đổi điều kiện, không còn mở). */
  verified(q: OpenQuery | null | undefined, pick: (item: T) => boolean): T | null {
    const s = this.get(q)
    return s?.status === 'ready' ? s.items.find(pick) ?? null : null
  }

  private fetch(key: string, q: OpenQuery) {
    const mine = ++this.seq
    this.tickets.set(key, mine)
    this.states.set(key, { status: 'loading' })
    this.notify()
    let promise: Promise<readonly T[]>
    try { promise = this.fetcher(q) } catch (e) { promise = Promise.reject(e) }
    promise.then(items => {
      if (this.tickets.get(key) !== mine) return
      this.states.set(key, { status: 'ready', items })
      this.notify()
    }, (e: unknown) => {
      if (this.tickets.get(key) !== mine) return
      this.states.set(key, { status: 'error', error: e instanceof Error ? e : new Error(String(e)) })
      this.notify()
    })
  }
}

/** Các mục của danh sách đã tải xong; đang tải, lỗi hay chưa tải đều là mảng rỗng (chỉ để vẽ ô chọn, không dùng để kết luận "không còn khoản nào"). */
export const readyItems = <T>(s: OpenLoad<T> | null): readonly T[] => (s?.status === 'ready' ? s.items : [])

/** Bộ tải dùng trong một màn: vẽ lại màn mỗi khi trạng thái tải đổi. `fetcher` phải ổn định (hàm cấp mô-đun). */
export function useOpenItems<T>(fetcher: (q: OpenQuery) => Promise<readonly T[]>) {
  const [, bump] = useReducer((n: number) => n + 1, 0)
  const [loader] = useState(() => new OpenItemsLoader<T>(fetcher, bump))
  return loader
}
