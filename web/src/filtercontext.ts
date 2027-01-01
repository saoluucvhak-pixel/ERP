/**
 * Mốc niên độ và người dùng của thanh lọc (SmartFilter), tải một lần cho mỗi phiên, công ty, quyền xem kỳ và ngày.
 * Người không xem được kỳ kế toán (thủ kho) thì không hỏi, chỉ thiếu nút lọc theo năm tài chính.
 */
export interface FiscalRange { from: string; to: string }
export interface FilterContext {
  user: string; fiscal: FiscalRange | null
  /** Có quyền mà lần này không tải được danh sách kỳ (mất mạng, máy chủ lỗi): thiếu nút niên độ lần này, không giữ lại, lần hỏi sau tải lại. */
  periodsFailed: boolean
  /** Không có quyền xem kỳ kế toán nên không hỏi; khác với có quyền mà chưa mở niên độ (fiscal null, hai cờ đều false). */
  noPeriodAccess: boolean
}
export interface PeriodLike { fiscalYearId: string; startDate: string; endDate: string }
export interface ContextSource {
  owner: string | null; company: string | null; canSeePeriods: boolean; today: string
  me: () => Promise<{ id: string }>; periods: () => Promise<PeriodLike[]>
}

/** Niên độ chứa ngày hôm nay: từ ngày đầu tới ngày cuối của các kỳ cùng năm tài chính; không có kỳ chứa hôm nay thì null. */
export function fiscalOf(periods: PeriodLike[], now: string): FiscalRange | null {
  const year = periods.find(p => p.startDate <= now && now <= p.endDate)?.fiscalYearId, mine = periods.filter(p => p.fiscalYearId === year)
  return mine.length ? { from: mine.map(p => p.startDate).sort()[0], to: mine.map(p => p.endDate).sort().at(-1)! } : null
}

export function createContextCache() {
  const contexts = new Map<string, Promise<FilterContext>>()
  return {
    get(src: ContextSource): Promise<FilterContext> {
      // Quyền và ngày nằm trong khóa: đổi quyền xem kỳ hoặc qua ngày (có thể sang niên độ khác) thì hỏi lại.
      const key = `${src.owner}|${src.company}|${src.canSeePeriods ? 'p' : '-'}|${src.today}`
      let c = contexts.get(key)
      if (!c) {
        const periods: Promise<PeriodLike[] | null> = src.canSeePeriods ? src.periods().catch(() => null) : Promise.resolve([])
        const made: Promise<FilterContext> = Promise.all([src.me(), periods]).then(([me, list]) => ({
          user: me.id, fiscal: list ? fiscalOf(list, src.today) : null, periodsFailed: list === null, noPeriodAccess: !src.canSeePeriods,
        }))
        c = made
        // Lỗi (của /me hoặc của /periods) không được giữ thành kết quả của cả phiên: bỏ khỏi bộ nhớ để lần hỏi sau tải lại. Không tự gọi lại ở đây nên không có vòng lặp.
        made.then(r => { if (r.periodsFailed && contexts.get(key) === made) contexts.delete(key) }, () => { if (contexts.get(key) === made) contexts.delete(key) })
        contexts.set(key, c)
      }
      return c
    },
    clear() { contexts.clear() },
  }
}

/** Bộ nhớ dùng chung của mọi thanh lọc trong phiên. */
export const filterContexts = createContextCache()
/** Gọi sau khi mở năm tài chính, kỳ mới để thanh lọc lấy lại niên độ. */
export function forgetFilterContext() { filterContexts.clear() }
