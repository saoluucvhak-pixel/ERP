import { useCallback, useEffect, useState } from 'react'
import { get, post } from './api'
import { askForm } from './ask'
import { ErrorBox, Modal, ModalClose } from './common'
import { useAction } from './hooks'
import { qrSvg } from './qr'
import { groupSecret } from './totp'

interface Info { enabled: boolean; required: boolean; recoveryLeft: number }

/** Các bước bật mã: nhập mật khẩu, quét mã QR, nhập mã đang hiện, rồi cất mã dự phòng. Dùng ở Quản trị và ở màn chặn khi hệ thống bắt buộc. */
function Steps({ onDone, onCancel }: { onDone: () => void; onCancel?: () => void }) {
  const [password, setPassword] = useState('')
  const [setup, setSetup] = useState<{ secret: string; uri: string } | null>(null)
  const [code, setCode] = useState('')
  const [recovery, setRecovery] = useState<string[] | null>(null)
  const [kept, setKept] = useState(false)
  const { busy, error, run } = useAction()
  if (recovery) return <div className="login-form">
    <div className="msg ok">Đã bật mã xác thực.</div>
    <span>Cất các mã dự phòng này ở nơi riêng (in ra hoặc chép tay). Mỗi mã dùng được một lần khi không có điện thoại. Các mã chỉ hiện lần này.</span>
    <pre className="recovery" aria-label="Mã dự phòng">{recovery.join('\n')}</pre>
    <label className="inline"><input type="checkbox" checked={kept} onChange={e => setKept(e.target.checked)} /> Tôi đã cất các mã dự phòng</label>
    <button type="button" className="primary" disabled={!kept} onClick={onDone}>Xong</button>
  </div>
  if (setup) return <form className="login-form" onSubmit={e => { e.preventDefault(); run(async () => setRecovery((await post<{ recovery: string[] }>('/me/totp/confirm', { code })).recovery)) }}>
    <span>Mở ứng dụng xác thực trên điện thoại (Google Authenticator, Microsoft Authenticator…), chọn thêm tài khoản và quét mã này.</span>
    <div className="totp-qr" role="img" aria-label="Mã QR để thêm vào ứng dụng xác thực" dangerouslySetInnerHTML={{ __html: qrSvg(setup.uri) }} />
    <span className="muted">Không quét được thì nhập khóa: <code data-secret={setup.secret}>{groupSecret(setup.secret)}</code></span>
    <ErrorBox error={error} />
    <label>Mã 6 số đang hiện<input autoFocus inputMode="numeric" autoComplete="one-time-code" value={code} onChange={e => setCode(e.target.value)} /></label>
    <button className="primary" disabled={busy || code.trim().length < 6}>Bật mã xác thực</button>
    {onCancel && <button type="button" onClick={onCancel}>Thôi</button>}
  </form>
  return <form className="login-form" onSubmit={e => { e.preventDefault(); run(async () => { setSetup(await post('/me/totp/begin', { password })); setPassword('') }) }}>
    <ErrorBox error={error} />
    <label>Nhập lại mật khẩu của bạn<input autoFocus type="password" autoComplete="current-password" value={password} onChange={e => setPassword(e.target.value)} /></label>
    <button className="primary" disabled={busy || !password}>Tiếp tục</button>
    {onCancel && <button type="button" onClick={onCancel}>Thôi</button>}
  </form>
}

/** Hệ thống bắt buộc mã xác thực mà tài khoản chưa có: bật xong mới vào ERP. Máy chủ cũng chặn mọi việc khác cho tới lúc đó. */
export function RequiredTwoFactor({ onDone, onLogout }: { onDone: () => void; onLogout: () => void }) {
  return <div className="login"><div className="panel">
    <h2 style={{ margin: 0 }}>Bật mã xác thực lần hai</h2>
    <span className="muted">Quản trị yêu cầu mọi tài khoản có mã xác thực. Từ lần sau, đăng nhập cần mật khẩu và mã 6 số trên điện thoại.</span>
    <Steps onDone={onDone} />
    <button type="button" onClick={onLogout}>Đăng xuất</button>
  </div></div>
}

/** Chân thanh bên → Mã xác thực của tôi: người dùng nào cũng tự bật, tắt được, không cần quyền vào Quản trị. */
export function TwoFactorDialog({ onClose }: { onClose: () => void }) {
  return <Modal title="Mã xác thực của tôi" onClose={onClose} footer={<ModalClose />}><TwoFactorPanel /></Modal>
}

/** Quản trị → Mã xác thực lần hai: của chính mình, và yêu cầu cho mọi người (quản trị hệ thống). */
export function TwoFactorPanel({ admin = false }: { admin?: boolean }) {
  const [info, setInfo] = useState<Info | null>(null)
  const [steps, setSteps] = useState(false)
  const [done, setDone] = useState('')
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => setInfo(await get<Info>('/me/totp'))), [run])
  useEffect(() => { load() }, [load])
  const disable = async () => {
    const r = await askForm({ title: 'Tắt mã xác thực', ok: 'Tắt mã xác thực', danger: true, note: 'Từ lần sau chỉ cần mật khẩu là vào được tài khoản của bạn. Các máy khác đang đăng nhập tài khoản này sẽ bị đăng xuất.',
      fields: [{ key: 'password', label: 'Mật khẩu', type: 'password' }, { key: 'code', label: 'Mã 6 số hoặc mã dự phòng' }] })
    if (r) run(async () => { setDone(''); await post('/me/totp/disable', r); setInfo(await get<Info>('/me/totp')); setDone('Đã tắt mã xác thực.') })
  }
  const require = (required: boolean) => run(async () => {
    setDone(''); await post('/admin/access-mode/totp', { required }); setInfo(await get<Info>('/me/totp'))
    setDone(required ? 'Từ giờ ai chưa có mã xác thực phải bật mã rồi mới làm việc được.' : 'Mã xác thực không còn bắt buộc.')
  })
  return <section className="panel" data-section="totp">
    <h3>Mã xác thực lần hai</h3>
    <ErrorBox error={error} />
    {done && !error && <div className="msg ok">{done}</div>}
    {info && <>
      <p>Tài khoản của bạn: <b>{info.enabled ? 'đã bật' : 'chưa bật'}</b>.{' '}
        <span className="muted">{info.enabled ? `Còn ${info.recoveryLeft} mã dự phòng.${info.recoveryLeft < 3 ? ' Sắp hết: tắt rồi bật lại để có bộ mã mới.' : ''}`
          : 'Đăng nhập cần thêm mã 6 số trên điện thoại, nên người khác biết mật khẩu cũng không vào được.'}</span></p>
      {steps ? <Steps onCancel={() => setSteps(false)} onDone={() => { setSteps(false); load() }} />
        : <div className="form-row">
          {info.enabled ? <button disabled={busy || info.required} onClick={disable}>Tắt mã xác thực</button> : <button className="primary" disabled={busy} onClick={() => { setDone(''); setSteps(true) }}>Bật mã xác thực</button>}
          {admin && <label className="inline"><input type="checkbox" checked={info.required} disabled={busy || !info.enabled} onChange={e => require(e.target.checked)} /> Bắt buộc với mọi người dùng</label>}
          {admin && !info.enabled && <span className="muted">Bật cho tài khoản của mình trước rồi mới bắt buộc được.</span>}
        </div>}
    </>}
  </section>
}
