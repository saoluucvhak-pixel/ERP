import { useState } from 'react'
import { post } from './api'
import { ErrorBox } from './common'
import { useAction } from './hooks'
import { emptyPostgres, postgresBody } from './postgres'
import { PostgresFields } from './PostgresFields'
import { Restarting } from './Restarting'

/** Máy vừa cài: nối vào dữ liệu chung mà máy khác đang dùng, thay vì mở sổ mới. */
export function ConnectShared() {
  const [pg, setPg] = useState(emptyPostgres)
  const [key, setKey] = useState('')
  const [folder, setFolder] = useState('')
  const [done, setDone] = useState<{ where: string; missingAttachments: boolean; restarts: boolean } | null>(null)
  const { busy, error, run } = useAction()
  const body = postgresBody(pg)
  if (done) return <>
    <div className="msg ok">Đã nối tới {done.where}. <Restarting restarts={done.restarts} then="và đăng nhập bằng tài khoản đã được cấp" /></div>
    {done.missingAttachments && <span className="muted">Chưa khai thư mục tệp đính kèm nên máy này không mở được ảnh gửi từ máy khác.</span>}
  </>
  return <>
    <span className="muted">Hỏi quản trị thông tin PostgreSQL và lấy tệp <code>secret.key</code> trong thư mục dữ liệu của máy đang dùng. Giữ kín tệp này.</span>
    <ErrorBox error={error} />
    <PostgresFields value={pg} put={p => setPg(v => ({ ...v, ...p }))} />
    <label>Tệp khóa secret.key <input type="file" onChange={async e => setKey(await e.target.files?.[0]?.text() ?? '')} /></label>
    <label>Thư mục tệp đính kèm dùng chung (nếu có) <input value={folder} onChange={e => setFolder(e.target.value)} placeholder="\\MAYCHU\HAK\dinh-kem" /></label>
    <button type="button" className="primary" disabled={busy || !body || !key} onClick={() => run(async () => setDone(await post('/setup/connect', { postgres: body, secretKey: key, attachmentsPath: folder })))}>Nối tới dữ liệu chung</button>
  </>
}
