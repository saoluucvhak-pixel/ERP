import { useCallback, useEffect, useState } from 'react'
import { get, post } from './api'
import { askForm } from './ask'
import { ErrorBox } from './common'
import { useAction } from './hooks'

export interface AccessInfo { direct: boolean; solo: boolean; ownerHasPassword: boolean; ownerUserName: string | null; blockers: string[] }

/** Tài khoản & đăng nhập: xem và đổi cách mở ERP của cả hệ thống. Máy chủ kiểm điều kiện, ghi nhật ký và đóng mọi phiên khi đổi. */
export function LoginSettings() {
  const [info, setInfo] = useState<AccessInfo | null>(null)
  const [done, setDone] = useState('')
  const { busy, error, setError, run } = useAction()
  const load = useCallback(() => run(async () => setInfo(await get<AccessInfo>('/admin/access-mode'))), [run])
  useEffect(() => { load() }, [load])
  if (!info) return <section className="panel"><h3>Tài khoản &amp; đăng nhập</h3><ErrorBox error={error} />{!error && <span className="muted">Đang tải…</span>}</section>

  const enable = async () => {
    const r = await askForm(info.ownerHasPassword
      ? { title: 'Bật đăng nhập', ok: 'Bật đăng nhập', note: `Dùng lại tài khoản quản trị ${info.ownerUserName ?? ''} và mật khẩu đã đặt trước đây. Mọi phiên đang mở sẽ đóng; lần sau phải đăng nhập.` }
      : { title: 'Bật đăng nhập', ok: 'Bật đăng nhập', note: 'Đặt tên đăng nhập và mật khẩu cho chính bạn. Dữ liệu, quyền và lịch sử đã lập giữ nguyên người. Mọi phiên đang mở sẽ đóng.', fields: [
        { key: 'userName', label: 'Tên đăng nhập' },
        { key: 'password', label: 'Mật khẩu mới', type: 'password' },
        { key: 'confirm', label: 'Nhập lại mật khẩu', type: 'password' }] })
    if (!r) return
    if (!info.ownerHasPassword && r.password !== r.confirm) { setError(new Error('Hai lần nhập mật khẩu không khớp. Chưa đổi gì.')); return }
    run(async () => { await post('/admin/access-mode/login', { userName: r.userName ?? null, password: r.password ?? null }); setDone('Đã bật đăng nhập. Hãy đăng nhập lại.'); window.location.reload() })
  }
  const disable = async () => {
    const r = await askForm({ title: 'Tắt đăng nhập, mở trực tiếp', ok: 'Tắt đăng nhập', danger: true,
      note: 'Ai dùng được tài khoản Windows này trên máy này thì mở được ERP mà không cần mật khẩu. Máy khác và tài khoản Windows khác không vào được. Mọi phiên đang mở sẽ đóng; dữ liệu, tài khoản, quyền và lịch sử giữ nguyên.\nNhập lại tài khoản quản trị của bạn để xác nhận.',
      fields: [{ key: 'userName', label: 'Tên đăng nhập quản trị' }, { key: 'password', label: 'Mật khẩu', type: 'password' }] })
    if (!r) return
    run(async () => { await post('/admin/access-mode/direct', r); setDone('Đã chuyển sang mở trực tiếp. Hãy mở lại ERP bằng biểu tượng trên máy.'); window.location.reload() })
  }
  return (
    <section className="panel" id="login-settings">
      <h3>Tài khoản &amp; đăng nhập</h3>
      <ErrorBox error={error} />
      {done && !error && <div className="msg ok">{done}</div>}
      <p>Cách mở ERP hiện tại: <b>{info.direct ? 'Mở trực tiếp' : 'Tài khoản đăng nhập'}</b>.{' '}
        <span className="muted">{info.direct ? 'Người dùng tài khoản Windows này mở ERP không cần mật khẩu. Muốn thêm người dùng hoặc dùng qua mạng nội bộ thì bật đăng nhập trước.' : 'Mỗi người đăng nhập bằng tài khoản riêng.'}</span></p>
      {!info.direct && info.blockers.length > 0 && <details><summary>Chưa tắt đăng nhập được ({info.blockers.length} lý do)</summary><ul>{info.blockers.map(b => <li key={b}>{b}</li>)}</ul></details>}
      <div className="form-row">
        {info.direct ? <button className="primary" disabled={busy} onClick={enable}>Bật đăng nhập</button>
          : <button disabled={busy || info.blockers.length > 0} onClick={disable}>Tắt đăng nhập</button>}
        <button onClick={() => document.getElementById('user-admin')?.scrollIntoView({ behavior: 'smooth' })}>Người dùng &amp; phân quyền</button>
      </div>
    </section>
  )
}
