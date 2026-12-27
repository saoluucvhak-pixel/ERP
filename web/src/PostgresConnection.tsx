import { useState } from 'react'
import { post } from './api'
import { askConfirm } from './ask'
import { ErrorBox } from './common'
import { useAction } from './hooks'
import { formatDate } from './money'
import { connectionForm, connectionMissing, postgresBody, type PostgresConnection } from './postgres'
import { PostgresFields } from './PostgresFields'

interface Check { version: string; older: boolean; lastAt: string | null }

/** Đổi mật khẩu hoặc địa chỉ của PostgreSQL đang dùng. Máy chủ chỉ nhận đúng dữ liệu của bản cài này. */
export function ConnectionForm({ now, onSaved, onClose }: { now: PostgresConnection; onSaved: (r: { where: string; restarts: boolean }) => void; onClose: () => void }) {
  const [form, setForm] = useState(() => connectionForm(now))
  const [check, setCheck] = useState<Check | null>(null)
  const { busy, error, run } = useAction()
  const missing = connectionMissing(form, now)
  const last = check?.lastAt ? formatDate(new Date(check.lastAt).toLocaleDateString('sv-SE')) : 'không rõ'
  const save = async () => {
    if (!check) return
    if (!await askConfirm(check.older ? 'Dùng bản dữ liệu cũ hơn' : 'Lưu kết nối mới',
      check.older ? `Cơ sở dữ liệu ${form.database} là bản cũ hơn dữ liệu đang dùng, thao tác gần nhất ngày ${last}. Lưu thì mọi số liệu nhập sau đó sẽ không còn thấy trong phần mềm. Chỉ dùng khi vừa khôi phục từ bản sao lưu.`
        : 'Lưu xong phần mềm khởi động lại để dùng kết nối mới. Người đang làm việc phải lưu phần đang nhập trước. Máy khác dùng chung dữ liệu này cũng phải đổi ở máy đó.', 'Lưu và khởi động lại', check.older)) return
    run(async () => onSaved(await post('/admin/database/connection', { postgres: postgresBody(form), acceptOlder: check.older })))
  }
  return <div data-section="database-connection">
    <p className="muted">Đổi mật khẩu trên máy chủ PostgreSQL trước, rồi nhập vào đây ngay. Mật khẩu để trống là giữ mật khẩu đang lưu.</p>
    <ErrorBox error={error} />
    <div className="form-row"><PostgresFields value={form} put={p => { setForm(f => ({ ...f, ...p })); setCheck(null) }} /></div>
    <div className="form-row">
      <button type="button" disabled={busy || !!missing} onClick={() => run(async () => { setCheck(null); setCheck(await post('/admin/database/connection/check', { postgres: postgresBody(form) })) })}>Thử kết nối</button>
      <button type="button" className="primary" disabled={busy || !check} onClick={save}>Lưu kết nối</button>
      <button type="button" disabled={busy} onClick={onClose}>Thôi</button>
      {missing && <span className="muted">{missing}</span>}
    </div>
    {check && <div className={`msg ${check.older ? 'error' : 'ok'}`}>{check.older ? `Kết nối được, nhưng đây là bản cũ hơn dữ liệu đang dùng: thao tác gần nhất ngày ${last}.` : `Kết nối được PostgreSQL ${check.version}, đúng dữ liệu đang dùng.`}</div>}
  </div>
}
