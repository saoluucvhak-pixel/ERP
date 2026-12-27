import { useCallback, useEffect, useState } from 'react'
import { get, post } from './api'
import { askConfirm, askText } from './ask'
import { ErrorBox } from './common'
import { useAction } from './hooks'
import { formatMoney } from './money'
import { emptyPostgres, postgresBody, type PostgresConnection } from './postgres'
import { ConnectionForm } from './PostgresConnection'
import { PostgresFields } from './PostgresFields'
import { Restarting } from './Restarting'

interface Info { kind: 'SQLite' | 'PostgreSQL'; where: string; attachments: string; attachmentsByConfiguration: boolean; byConfiguration: boolean; blocker: string | null; connection: PostgresConnection | null; attachmentsProblem: string | null }
interface Check { exists: boolean; empty: boolean; version: string }
interface Moved { kind: string; where: string; rows: number; tables: number; old: string; restarts: boolean }

/** Nơi lưu dữ liệu: xem đang dùng loại nào, thử kết nối và chuyển trọn dữ liệu sang loại còn lại. Máy chủ kiểm quyền, khóa ghi, chép và so lại. */
export function DatabaseChoice() {
  const [info, setInfo] = useState<Info | null>(null)
  const [pg, setPg] = useState(emptyPostgres)
  const [check, setCheck] = useState<Check | null>(null)
  const [moved, setMoved] = useState<Moved | null>(null)
  const [files, setFiles] = useState<{ files: number; where: string; old: string; restarts: boolean } | null>(null)
  const [editing, setEditing] = useState(false)
  const [connected, setConnected] = useState<{ where: string; restarts: boolean } | null>(null)
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => setInfo(await get<Info>('/admin/database'))), [run])
  useEffect(() => { load() }, [load])
  const put = (patch: Partial<typeof pg>) => { setPg(p => ({ ...p, ...patch })); setCheck(null) }   // sửa thông tin thì phải thử lại
  const body = postgresBody(pg)
  const move = async (target: Info['kind']) => {
    if (!await askConfirm(`Chuyển dữ liệu sang ${target}`, `Mọi công ty, chứng từ, sổ sách, người dùng được chép sang ${target === 'PostgreSQL' ? `${pg.host}, cơ sở dữ liệu ${pg.database}` : 'một tệp mới trong thư mục dữ liệu của máy này'} rồi so lại từng bảng. Trong lúc chuyển không ai ghi được.${target === 'SQLite' ? ' Máy khác đang nối tới PostgreSQL này phải tắt phần mềm trước, vì sau đó dữ liệu nằm riêng ở máy này.' : ''} Xong thì phần mềm khởi động lại và dùng dữ liệu mới. Dữ liệu cũ giữ nguyên, không bị xóa.`, 'Chuyển dữ liệu', true)) return
    run(async () => setMoved(await post<Moved>('/admin/database/move', { target, postgres: target === 'PostgreSQL' ? body : null })))
  }

  const moveFiles = async () => {
    const path = await askText('Thư mục mới', '', { note: 'Nhập đường dẫn đầy đủ của một thư mục trống mà mọi máy đều mở được, ví dụ \\\\MAYCHU\\HAK\\dinh-kem. Phần mềm chép và so lại từng tệp rồi khởi động lại để dùng thư mục mới. Tệp ở thư mục cũ giữ nguyên.' })
    if (path) run(async () => setFiles(await post('/admin/database/attachments', { path })))
  }

  if (files) return (
    <section className="panel" data-section="database">
      <h3>Nơi lưu dữ liệu</h3>
      <div className="msg ok">Đã chép {formatMoney(String(files.files))} tệp sang {files.where} và so khớp. <Restarting restarts={files.restarts} /></div>
      <p className="muted">Tệp cũ còn nguyên ở <code>{files.old}</code>.</p>
    </section>)
  if (connected) return (
    <section className="panel" data-section="database">
      <h3>Nơi lưu dữ liệu</h3>
      <div className="msg ok">Đã lưu kết nối tới {connected.where}. <Restarting restarts={connected.restarts} /></div>
    </section>)
  if (moved) return (
    <section className="panel" data-section="database">
      <h3>Nơi lưu dữ liệu</h3>
      <div className="msg ok">Đã chuyển {formatMoney(String(moved.rows))} dòng của {moved.tables} bảng sang {moved.kind} ({moved.where}) và so khớp. <Restarting restarts={moved.restarts} /></div>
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
              <PostgresFields value={pg} put={put} />
            </div>
            <div className="form-row">
              <button disabled={busy || !body} onClick={() => run(async () => setCheck(await post<Check>('/admin/database/check', body)))}>Thử kết nối</button>
              <button className="primary" disabled={busy || !check?.empty} onClick={() => move('PostgreSQL')}>Chuyển sang PostgreSQL</button>
              {busy && <span className="muted">Đang làm, dữ liệu nhiều thì mất vài phút…</span>}
            </div>
            {check && <div className={`msg ${check.empty ? 'ok' : 'error'}`}>{!check.empty ? `Cơ sở dữ liệu ${pg.database} đã có dữ liệu. Chọn tên khác hoặc một cơ sở dữ liệu trống.`
              : `Kết nối được PostgreSQL ${check.version}. ${check.exists ? `Cơ sở dữ liệu ${pg.database} đang trống, dùng được.` : `Chưa có cơ sở dữ liệu ${pg.database}; phần mềm sẽ tự tạo.`}`}</div>}
          </> : editing && info.connection ? <ConnectionForm now={info.connection} onSaved={setConnected} onClose={() => setEditing(false)} /> : <div className="form-row">
            {info.connection && <button disabled={busy} onClick={() => setEditing(true)}>Đổi mật khẩu, thông tin kết nối</button>}
            <button disabled={busy} onClick={() => move('SQLite')}>Chuyển về SQLite trên máy này</button>
            <span className="muted">{busy ? 'Đang làm, dữ liệu nhiều thì mất vài phút…' : 'Dùng khi chỉ còn một máy làm kế toán.'}</span></div>}
        <p>Tệp đính kèm: <span className="muted">{info.attachments}</span> {!info.attachmentsByConfiguration && <button disabled={busy} onClick={moveFiles}>Đổi thư mục</button>}</p>
        {info.attachmentsProblem && <div className="msg error" role="alert">{info.attachmentsProblem}</div>}
        {info.kind === 'PostgreSQL' && <p className="muted">Thêm máy khác: cài phần mềm trên máy đó, ở lần mở đầu chọn <b>Nối tới dữ liệu chung</b>, dùng đúng thông tin PostgreSQL này và tệp <code>secret.key</code> trong thư mục dữ liệu của máy này. Để máy khác xem được ảnh, đặt thư mục tệp đính kèm ở nơi dùng chung.</p>}
      </>}
    </section>
  )
}
