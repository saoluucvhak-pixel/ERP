export interface PostgresForm { host: string; port: string; database: string; userName: string; password: string; sslMode: string }
export const emptyPostgres: PostgresForm = { host: '', port: '5432', database: 'hak', userName: '', password: '', sslMode: 'Prefer' }

/** Nội dung gửi máy chủ; null = còn thiếu ô bắt buộc hoặc cổng sai. */
export function postgresBody(f: PostgresForm) {
  const port = /^\d{1,5}$/.test(f.port.trim()) ? Number(f.port) : 0
  if (!f.host.trim() || !f.database.trim() || !f.userName.trim() || port < 1 || port > 65535) return null
  return { ...f, port }
}
