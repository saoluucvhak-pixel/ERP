/** Mẫu công ty đã nạp nhưng khác bản đi kèm phần mềm hiện nay, theo máy chủ. */
export interface FormUpdate { code: string; name: string; state: 'Newer' | 'Edited' | 'Pending'; version: number; status: string; inUse: number }
export interface FormChange { what: keyof typeof PART; lineCode: string; lineName: string; column: string | null; before: string | null; after: string | null }
export interface FormComparison { code: string; name: string; state: FormUpdate['state'] | 'Same'; version: number; changes: FormChange[]; blocked: string | null; fingerprint: string }

const PART = {
  Layout: 'Cách ghi, nội dung không đổi', Name: 'Tên', Category: 'Nhóm', LegalReference: 'Căn cứ', Columns: 'Các cột', Order: 'Thứ tự chỉ tiêu', LineAdded: 'Thêm chỉ tiêu', LineRemoved: 'Bỏ chỉ tiêu',
  Formula: 'Công thức', Indent: 'Mức thụt lề', Bold: 'Kiểu chữ', Note: 'Ghi chú', CheckAdded: 'Thêm kiểm tra', CheckRemoved: 'Bỏ kiểm tra',
}
export const changePart = (c: FormChange) => PART[c.what] + (c.column ? `, cột ${c.column}` : '')

type Version = { code: string; version: number }
/** Báo ở dòng phiên bản mới nhất của mẫu; các phiên bản cũ hơn chỉ để tra lại. */
export const rowUpdate = (updates: FormUpdate[], d: Version) => updates.find(u => u.code === d.code && u.version === d.version) ?? null

/** Lời nhắc ở màn chạy báo cáo. Mẫu công ty chủ động sửa thì không nhắc. */
export function runNotice(updates: FormUpdate[], d: Version | undefined): string | null {
  const u = d && updates.find(x => x.code === d.code)
  if (!u) return null
  if (u.state === 'Newer') return `Mẫu ${u.code} có bản mới kèm phần mềm; công ty đang dùng bản cũ.`
  if (u.state === 'Pending' && d.version !== u.version) return `Mẫu ${u.code} đã có bản mới (phiên bản ${u.version}) đang chờ xác minh; số liệu dưới đây lập theo phiên bản ${d.version}.`
  return null
}
