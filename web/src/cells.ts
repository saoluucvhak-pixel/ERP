// Kiểu bảng dùng chung cho màn hình, bản in và Excel. Để riêng khỏi xlsx.ts vì trình ghi Excel chỉ được tải lúc bấm xuất.
export type Cell = string | null | undefined
export interface Column { header: string; numeric?: boolean; width?: number }

/** Bảng phụ đi kèm bảng chính: một trang dữ liệu riêng trong Excel, một bảng riêng ở bản in. */
export interface Section { name: string; columns: Column[]; rows: Cell[][]; totals?: Cell[][] }

export const ISO_DATE = /^(\d{4})-(\d{2})-(\d{2})$/

/** Ngày ISO (yyyy-MM-dd) xuất ra Excel, bản in theo cách đọc của người dùng: dd/MM/yyyy. */
export function exportText(v: string): string {
  const m = ISO_DATE.exec(v)
  return m ? `${m[3]}/${m[2]}/${m[1]}` : v
}
