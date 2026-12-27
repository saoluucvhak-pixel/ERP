import type { PostgresForm } from './postgres'

/** Ô nhập nơi đặt PostgreSQL: dùng ở Quản trị → Nơi lưu dữ liệu và ở máy mới nối vào dữ liệu chung. */
export function PostgresFields({ value: pg, put }: { value: PostgresForm; put: (patch: Partial<PostgresForm>) => void }) {
  return <>
    <label>Máy chủ PostgreSQL <input value={pg.host} onChange={e => put({ host: e.target.value })} placeholder="192.168.1.10" /></label>
    <label>Cổng <input inputMode="numeric" value={pg.port} onChange={e => put({ port: e.target.value })} size={6} /></label>
    <label>Cơ sở dữ liệu <input value={pg.database} onChange={e => put({ database: e.target.value })} /></label>
    <label>Tài khoản PostgreSQL <input autoComplete="off" value={pg.userName} onChange={e => put({ userName: e.target.value })} /></label>
    <label>Mật khẩu PostgreSQL <input type="password" autoComplete="new-password" value={pg.password} onChange={e => put({ password: e.target.value })} /></label>
    <label>Mã hóa đường truyền <select value={pg.sslMode} onChange={e => put({ sslMode: e.target.value })}>
      <option value="Prefer">Có thì dùng</option><option value="Require">Bắt buộc</option><option value="VerifyFull">Bắt buộc, kiểm chứng chỉ</option></select></label>
  </>
}
