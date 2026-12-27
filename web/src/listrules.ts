import type { FilterState } from './filterstate.ts'
import { inRange, matchesQuery } from './filter.ts'

export interface ListRules<T> {
  /** Chữ để tìm của một dòng. */
  text: (row: T) => string
  /** Số tiền của dòng, để gõ >500tr: chuỗi thập phân máy chủ trả về, không đổi qua Number. */
  amount?: (row: T) => string | number | null
  /** Ngày để lọc theo khoảng ngày. */
  date?: (row: T) => string | null | undefined
  /** Ô chọn: khóa → dòng có khớp giá trị đã chọn không. */
  selects?: Record<string, (row: T, value: string) => boolean>
  /** Nút lọc nhanh. */
  chips?: Record<string, (row: T) => boolean>
}

/** Các dòng thỏa bộ lọc của danh sách đã tải đủ. */
export const filterRows = <T,>(rows: T[], f: FilterState, r: ListRules<T>): T[] => rows.filter(x =>
  (!r.date || (!f.from && !f.to) || inRange(f, r.date(x)))
  && Object.entries(f.sel).every(([k, v]) => !v || !r.selects?.[k] || r.selects[k](x, v))
  && (!f.chip || !r.chips?.[f.chip] || r.chips[f.chip](x))
  && matchesQuery(r.text(x), r.amount?.(x) ?? null, f.q))
