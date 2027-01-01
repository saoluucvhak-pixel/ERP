// Kiểu bảng dùng chung cho màn hình, bản in và Excel. Để riêng khỏi xlsx.ts vì trình ghi Excel chỉ được tải lúc bấm xuất.
export type Cell = string | null | undefined
/** `header` là tên đầy đủ, dùng cho trang dữ liệu của Excel. Tiêu đề nhiều tầng: `group` là ô nhóm (nhiều nhóm lồng nhau thì khai từ ngoài vào trong), `label` là chữ trong nhóm; `letter` là ký hiệu cột của mẫu sổ. */
export interface Column { header: string; date?: boolean; numeric?: boolean; width?: number; group?: string | string[]; label?: string; letter?: string }

/** Bảng phụ đi kèm bảng chính: một trang dữ liệu riêng trong Excel, một bảng riêng ở bản in. */
export interface Section { name: string; columns: Column[]; rows: Cell[][]; totals?: Cell[][]; /** Bản in phải tách cột thì phần thứ hai bắt đầu ở cột này. */ breakAt?: number }

export const dateColumn = (c: Column) => c.date ?? /^(ngày|hạn|đến hạn|từ ngày|đến ngày)(?: |$)/iu.test(c.header.trim())
export const ISO_DATE = /^(\d{4})-(\d{2})-(\d{2})$/

/** Ngày ISO (yyyy-MM-dd) xuất ra Excel, bản in theo cách đọc của người dùng: dd/MM/yyyy. */
export function exportText(v: string): string {
  const m = ISO_DATE.exec(v)
  return m ? `${m[3]}/${m[2]}/${m[1]}` : v
}
