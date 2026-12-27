import { useCallback, useEffect, useState } from 'react'
import { get, post } from './api'
import { askConfirm } from './ask'
import { ErrorBox } from './common'
import { useAction } from './hooks'
import { formatMoney } from './money'

interface Info { kind: 'SQLite' | 'PostgreSQL'; where: string; byConfiguration: boolean; blocker: string | null }
interface Check { exists: boolean; empty: boolean; version: string }
interface Moved { kind: string; where: string; rows: number; tables: number; old: string }

/** Nơi lưu dữ liệu: xem đang dùng loại nào, thử kết nối và chuyển trọn dữ liệu sang loại còn lại. Máy chủ kiểm quyền, khóa ghi, chép và so lại. */
export function DatabaseChoice() {
  const [info, setInfo] = useState<Info | null>(null)
  const [pg, setPg] = useState({ host: '', port: '5432', database: 'hak', userName: '', password: '', sslMode: 'Prefer' })
  const [check, setCheck] = useState<Check | null>(null)
  const [moved, setMoved] = useState<Moved | null>(null)
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => setInfo(await get<Info>('/admin/database'))), [run])
  useEffect(() => { load() }, [load])
  const put = (patch: Partial<typeof pg>) => { setPg(p => ({ ...p, ...patch })); setCheck(null) }   // sửa thông tin thì phải thử lại
  const body = { ...pg, port: Number(pg.port) }
  const missing = !pg.host.trim() || !pg.database.trim() || !pg.userName.trim() || !/^\d{1,5}$/.test(pg.port)
  const move = async (target: Info['kind']) => {
    if (!await askConfirm(`Chuyển dữ liệu sang ${target}`, `Mọi công ty, chứng từ, sổ sách, người dùng được chép sang ${target === 'PostgreSQL' ? `${pg.host}, cơ sở dữ liệu ${pg.database}` : 'một tệp mới trong thư mục dữ liệu của máy này'} rồi so lại từng bảng. Trong lúc chuyển không ai ghi được.${target === 'SQLite' ? ' Máy khác đang nối tới PostgreSQL này phải tắt phần mềm trước, vì sau đó dữ liệu nằm riêng ở máy này.' : ''} Xong thì phần mềm tự tắt, mở lại là dùng dữ liệu mới. Dữ liệu cũ giữ nguyên, không bị xóa.`, 'Chuyển dữ liệu', true)) return
    run(async () => setMoved(await post<Moved>('/admin/database/move', { target, postgres: target === 'PostgreSQL' ? body : null })))
  }

  if (moved) return (
    <section className="panel" data-section="database">
      <h3>Nơi lưu dữ liệu</h3>
      <div className="msg ok">Đã chuyển {formatMoney(String(moved.rows))} dòng của {moved.tables} bảng sang {moved.kind} ({moved.where}) và so khớp. <strong>Phần mềm đang tắt: mở lại bằng biểu tượng để làm tiếp.</strong></div>
      <p className="muted">Dữ liệu cũ còn nguyên ở <code>{moved.old}</code>. Giữ lại đến khi đã đối chiếu xong sổ sách; đừng nhập tiếp vào đó.</p>
      {moved.kind === 'PostgreSQL' && <p className="muted">Mở lại xong, vào Sao lưu bấm "Chạy thử ngay": sao lưu PostgreSQL cần thêm công cụ pg_dump trên máy này.</p>}
    </section>)

  return (
    <section className="panel" data-section="database">
      <h3>Nơi lưu dữ liệu</h3>
      <ErrorBox error={error} />
      {info && <>
        <p>Đang dùng: <b>{info.kind}</b> <span className="muted">{info.where}</span></p>
        <p className="muted">SQLite: một tệp trên một máy, không phải cài thêm. PostgreSQL: máy chủ dữ liệu riêng, hợp khi nhiều người cùng nhập liệu qua mạng nội bộ. Chức năng kế toán như nhau, chuyển qua lại được.</p>
        {info.blocker ? <div className="msg">{info.blocker}</div>
          : info.kind === 'SQLite' ? <>
            <div className="form-row">
              <label>Máy chủ PostgreSQL <input value={pg.host} onChange={e => put({ host: e.target.value })} placeholder="192.168.1.10" /></label>
              <label>Cổng <input inputMode="numeric" value={pg.port} onChange={e => put({ port: e.target.value })} size={6} /></label>
              <label>Cơ sở dữ liệu <input value={pg.database} onChange={e => put({ database: e.target.value })} /></label>
              <label>Tài khoản PostgreSQL <input autoComplete="off" value={pg.userName} onChange={e => put({ userName: e.target.value })} /></label>
              <label>Mật khẩu PostgreSQL <input type="password" autoComplete="new-password" value={pg.password} onChange={e => put({ password: e.target.value })} /></label>
              <label>Mã hóa đường truyền <select value={pg.sslMode} onChange={e => put({ sslMode: e.target.value })}>
                <option value="Prefer">Có thì dùng</option><option value="Require">Bắt buộc</option><option value="VerifyFull">Bắt buộc, kiểm chứng chỉ</option></select></label>
            </div>
            <div className="form-row">
              <button disabled={busy || missing} onClick={() => run(async () => setCheck(await post<Check>('/admin/database/check', body)))}>Thử kết nối</button>
              <button className="primary" disabled={busy || !check?.empty} onClick={() => move('PostgreSQL')}>Chuyển sang PostgreSQL</button>
              {busy && <span className="muted">Đang làm, dữ liệu nhiều thì mất vài phút…</span>}
            </div>
            {check && <div className={`msg ${check.empty ? 'ok' : 'error'}`}>{!check.empty ? `Cơ sở dữ liệu ${pg.database} đã có dữ liệu. Chọn tên khác hoặc một cơ sở dữ liệu trống.`
              : `Kết nối được PostgreSQL ${check.version}. ${check.exists ? `Cơ sở dữ liệu ${pg.database} đang trống, dùng được.` : `Chưa có cơ sở dữ liệu ${pg.database}; phần mềm sẽ tự tạo.`}`}</div>}
          </> : <div className="form-row">
            <button disabled={busy} onClick={() => move('SQLite')}>Chuyển về SQLite trên máy này</button>
            <span className="muted">{busy ? 'Đang làm, dữ liệu nhiều thì mất vài phút…' : 'Dùng khi chỉ còn một máy làm kế toán.'}</span></div>}
      </>}
    </section>
  )
}
