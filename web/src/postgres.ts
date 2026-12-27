export interface PostgresForm { host: string; port: string; database: string; userName: string; password: string; sslMode: string }
export const emptyPostgres: PostgresForm = { host: '', port: '5432', database: 'hak', userName: '', password: '', sslMode: 'Prefer' }

/** Nội dung gửi máy chủ; null = còn thiếu ô bắt buộc hoặc cổng sai. */
export function postgresBody(f: PostgresForm) {
  const port = /^\d{1,5}$/.test(f.port.trim()) ? Number(f.port) : 0
  if (!f.host.trim() || !f.database.trim() || !f.userName.trim() || port < 1 || port > 65535) return null
  return { ...f, port }
}

export interface PostgresConnection { host: string; port: number; database: string; userName: string; sslMode: string; hasPassword: boolean }

/** Điền sẵn kết nối đang dùng; mật khẩu không bao giờ được gửi về trình duyệt. */
export const connectionForm = (c: PostgresConnection): PostgresForm => ({ host: c.host, port: String(c.port), database: c.database, userName: c.userName, password: '', sslMode: c.sslMode })

/** Còn thiếu gì trước khi thử kết nối; null = đủ. Đổi nơi gửi thì phải gõ lại mật khẩu, vì mật khẩu đang lưu không được gửi tới máy chủ khác. */
export function connectionMissing(f: PostgresForm, now: PostgresConnection): string | null {
  if (!postgresBody(f)) return 'Nhập đủ máy chủ, cổng, cơ sở dữ liệu và tài khoản.'
  if (f.password) return null
  const moved = f.host.trim().toLowerCase() !== now.host.toLowerCase() || Number(f.port) !== now.port || f.userName.trim() !== now.userName
  if (moved && now.hasPassword) return 'Đổi máy chủ, cổng hoặc tài khoản thì phải nhập mật khẩu.'
  return moved || f.database.trim() !== now.database || f.sslMode !== now.sslMode ? null : 'Nhập mật khẩu mới, hoặc sửa thông tin cần đổi.'
}
