import { useEffect, useRef, useState } from 'react'
import { get, post } from './api'
import { PRODUCT_NAME } from './brand'
import { ErrorBox } from './common'
import { useAction } from './hooks'
import { ConnectShared } from './ConnectShared'
import { consumeLaunchTicket, hasLaunchTicket } from './ticket'

interface Status { needsBootstrap: boolean; direct: boolean; directAvailable: boolean; canConnect: boolean }
type Props = { onLogin: (token: string) => void; expired?: boolean }

/** Trước khi vào ERP: hỏi máy chủ đang ở trạng thái nào rồi hiện đúng màn. Đọc trạng thái lỗi thì thử lại, không tự chọn thay người dùng. */
export function Login({ onLogin, expired = false }: Props) {
  const [status, setStatus] = useState<Status | null>(null)
  const [statusError, setStatusError] = useState(false)
  useEffect(() => {
    let stop = false
    const check = (attempt: number) => get<Status>('/setup/status')
      .then(s => { if (!stop) { setStatus(s); setStatusError(false) } })
      .catch(() => { if (stop) return; setStatusError(attempt >= 3); setTimeout(() => check(attempt + 1), 2000) })
    check(0)
    return () => { stop = true }
  }, [])
  if (status === null)
    return <div className="login"><div className="panel"><h2 style={{ margin: 0 }}>{PRODUCT_NAME}</h2>
      <span className="muted">{statusError ? 'Chưa kết nối được máy chủ ERP. Kiểm tra cửa sổ chương trình còn chạy không; trang sẽ tự thử lại.' : 'Đang kết nối máy chủ…'}</span></div></div>
  if (status.needsBootstrap) return <FirstRun status={status} onLogin={onLogin} />
  if (status.direct) return <DirectOpen onLogin={onLogin} expired={expired} />
  return <PasswordLogin onLogin={onLogin} expired={expired} />
}

const passwordLogin = async (userName: string, password: string, code?: string) => (await post<{ token: string }>('/auth/login', { userName, password, device: 'web', code })).token

function PasswordLogin({ onLogin, expired, bare = false }: Props & { bare?: boolean }) {
  const [userName, setUserName] = useState('')
  const [password, setPassword] = useState('')
  const [askCode, setAskCode] = useState(false)   // máy chủ báo tài khoản có mã xác thực lần hai
  const [code, setCode] = useState('')
  const { busy, error, run } = useAction()
  const form = <>
    {expired && <div className="msg error" role="alert">Phiên đăng nhập đã hết hạn hoặc máy chủ đã khởi động lại. Đăng nhập lại để tiếp tục.</div>}
    <ErrorBox error={error} />
    <label>Tên đăng nhập<input autoFocus={!bare} value={userName} onChange={e => setUserName(e.target.value)} autoComplete="username" /></label>
    <label>Mật khẩu<input type="password" value={password} onChange={e => setPassword(e.target.value)} autoComplete="current-password" /></label>
    {askCode && <label>Mã xác thực 6 số<input autoFocus value={code} onChange={e => setCode(e.target.value)} autoComplete="one-time-code" /><span className="muted">Xem trong ứng dụng xác thực trên điện thoại. Không có điện thoại thì nhập một mã dự phòng.</span></label>}
    <button className="primary" disabled={busy || !userName || !password || askCode && !code.trim()}>Đăng nhập</button>
  </>
  const submit = (e: React.FormEvent) => { e.preventDefault(); run(async () => {
    try { onLogin(await passwordLogin(userName, password, askCode ? code : undefined)) }
    catch (e) {
      if (!askCode && (e as { code?: string })?.code === 'TOTP_REQUIRED') { setAskCode(true); return }
      setCode(''); throw e
    }
  }) }
  if (bare) return <form onSubmit={submit} className="login-form">{form}</form>
  return <form className="login" onSubmit={submit}><div className="panel">
    <h2 style={{ margin: 0 }}>{PRODUCT_NAME}</h2>
    <span className="muted">Đăng nhập. Dữ liệu chỉ lưu trên máy chủ nội bộ.</span>
    {form}
  </div></form>
}

/** Mật khẩu đang dùng do quản trị đặt (người mới, hoặc vừa được đặt lại): đổi xong mới vào ERP. Máy chủ cũng chặn mọi việc khác cho tới lúc đó. */
export function FirstPassword({ onDone, onLogout }: { onDone: () => void; onLogout: () => void }) {
  const [current, setCurrent] = useState('')
  const [next, setNext] = useState('')
  const [confirm, setConfirm] = useState('')
  const { busy, error, run } = useAction()
  const submit = (e: React.FormEvent) => {
    e.preventDefault()
    run(async () => {
      if (next !== confirm) throw new Error('Hai lần nhập mật khẩu mới không khớp.')
      await post('/me/password', { currentPassword: current, newPassword: next })
      onDone()
    })
  }
  return <form className="login" onSubmit={submit}><div className="panel">
    <h2 style={{ margin: 0 }}>Đặt mật khẩu của bạn</h2>
    <span className="muted">Mật khẩu vừa dùng do quản trị đặt. Đổi sang mật khẩu chỉ mình bạn biết rồi vào ERP.</span>
    <ErrorBox error={error} />
    <label>Mật khẩu quản trị đã giao<input autoFocus type="password" value={current} onChange={e => setCurrent(e.target.value)} autoComplete="current-password" /></label>
    <label>Mật khẩu mới<input type="password" value={next} onChange={e => setNext(e.target.value)} autoComplete="new-password" /></label>
    <label>Nhập lại mật khẩu mới<input type="password" value={confirm} onChange={e => setConfirm(e.target.value)} autoComplete="new-password" /></label>
    <button className="primary" disabled={busy || !current || !next || !confirm}>Đổi mật khẩu và vào ERP</button>
    <button type="button" onClick={onLogout}>Đăng xuất</button>
  </div></form>
}

/** Chế độ mở trực tiếp: đổi vé một lần lấy phiên. Không có vé (mở bằng địa chỉ, mở từ máy khác) thì không vào được. */
function DirectOpen({ onLogin, expired }: Props) {
  const { busy, error, run } = useAction()
  const started = useRef(false)
  const [opening] = useState(hasLaunchTicket)
  useEffect(() => {
    if (started.current) return
    started.current = true
    const ticket = consumeLaunchTicket()
    if (ticket) run(async () => onLogin((await post<{ token: string }>('/auth/direct', { ticket })).token))
  }, [run, onLogin])
  return <div className="login"><div className="panel">
    <h2 style={{ margin: 0 }}>{PRODUCT_NAME}</h2>
    {opening && !error ? <span className="muted">{busy ? 'Đang mở trực tiếp…' : 'Đang mở…'}</span> : <>
      <p style={{ margin: 0 }}>{expired ? 'Phiên làm việc đã kết thúc. ' : ''}ERP đang dùng chế độ <b>Mở trực tiếp</b>. Hãy mở lại bằng biểu tượng ERP trên máy này, đúng tài khoản Windows đã dùng khi khởi tạo.</p>
      <ErrorBox error={error} />
      <details><summary>Đăng nhập bằng mật khẩu (nếu trước đây đã đặt)</summary><PasswordLogin bare onLogin={onLogin} /></details></>}
  </div></div>
}

/** Cài mới: chọn cách dùng rồi khởi tạo. Không có lựa chọn mặc định. */
function FirstRun({ status, onLogin }: { status: Status; onLogin: (token: string) => void }) {
  const [mode, setMode] = useState<'direct' | 'login' | 'connect' | null>(null)
  const [team, setTeam] = useState<'solo' | 'team' | null>(null)
  const [userName, setUserName] = useState('')
  const [fullName, setFullName] = useState('')
  const [password, setPassword] = useState('')
  const [confirm, setConfirm] = useState('')
  const [ticketUsed, setTicketUsed] = useState(false)
  const { busy, error, setError, run } = useAction()
  const directReady = status.directAvailable && hasLaunchTicket() && !ticketUsed
  const pick = (m: typeof mode) => { setMode(m); setError(null) }
  const submit = (e: React.FormEvent) => {
    e.preventDefault()
    run(async () => {
      if (mode === 'direct') {
        const ticket = consumeLaunchTicket(); setTicketUsed(true)
        onLogin((await post<{ token: string }>('/setup/direct', { ticket, fullName })).token)
        return
      }
      if (password !== confirm) throw new Error('Hai lần nhập mật khẩu không khớp.')
      await post('/setup/bootstrap', { userName, fullName, password, solo: team === 'solo' })
      onLogin(await passwordLogin(userName, password))
    })
  }
  return <form className="login wide" onSubmit={submit}><div className="panel">
    <h2 style={{ margin: 0 }}>{PRODUCT_NAME}</h2>
    <span className="muted">Lần chạy đầu trên cơ sở dữ liệu mới. Chọn cách mở ERP; sau này đổi được ở Quản trị → Tài khoản &amp; đăng nhập.</span>
    <div className="choice-cards" role="radiogroup" aria-label="Cách mở ERP">
      <button type="button" role="radio" aria-checked={mode === 'direct'} className={mode === 'direct' ? 'choice selected' : 'choice'} disabled={!status.directAvailable} onClick={() => pick('direct')}>
        <b>Mở trực tiếp · Bỏ qua đăng nhập</b>
        <span>Dùng riêng trên máy này. Mở ERP trực tiếp, không cần nhập tên đăng nhập và mật khẩu mỗi lần.</span>
        {!status.directAvailable && <span className="muted">Không dùng được ở đây: chỉ dành cho bản chạy riêng trên một máy, mở từ chính máy đó.</span>}
      </button>
      <button type="button" role="radio" aria-checked={mode === 'login'} className={mode === 'login' ? 'choice selected' : 'choice'} onClick={() => pick('login')}>
        <b>Sử dụng tài khoản đăng nhập · Một hoặc nhiều người</b>
        <span>Mỗi lần mở ERP phải nhập tên đăng nhập và mật khẩu. Cần cách này khi nhiều máy cùng dùng qua mạng nội bộ.</span>
      </button>
      {status.canConnect && <button type="button" role="radio" aria-checked={mode === 'connect'} className={mode === 'connect' ? 'choice selected' : 'choice'} onClick={() => pick('connect')}>
        <b>Nối tới dữ liệu chung</b>
        <span>Công ty đã dùng ERP trên máy khác với PostgreSQL. Máy này làm việc trên cùng sổ sách đó.</span>
      </button>}
    </div>
    <ErrorBox error={error} />
    {mode === 'direct' && (directReady ? <>
      <label>Tên của bạn (ghi vào nhật ký)<input autoFocus value={fullName} onChange={e => setFullName(e.target.value)} /></label>
      <span className="muted">Ai dùng được tài khoản Windows này thì mở được ERP. Máy khác và tài khoản Windows khác không vào được.</span>
      <button className="primary" disabled={busy || !fullName.trim()}>Bắt đầu dùng</button>
    </> : <div className="msg error" role="alert">Hãy đóng trang này và mở lại ERP bằng biểu tượng trên máy để chọn cách mở trực tiếp.</div>)}
    {mode === 'connect' && <ConnectShared />}
    {mode === 'login' && <>
      <fieldset className="plain"><legend>Ai sẽ dùng?</legend>
        <label className="inline"><input type="radio" name="team" checked={team === 'solo'} onChange={() => setTeam('solo')} /> Tôi dùng một mình · Toàn quyền</label>
        <label className="inline"><input type="radio" name="team" checked={team === 'team'} onChange={() => setTeam('team')} /> Nhiều người · Phân quyền</label>
      </fieldset>
      {team && <>
        <span className="muted">{team === 'solo'
          ? 'Tạo tài khoản quản trị hệ thống của bạn. Khi tạo công ty mới, bạn xác nhận nhận đủ quyền nghiệp vụ của công ty đó.'
          : 'Tạo quản trị hệ thống đầu tiên. Người này tạo công ty, thêm người dùng và phân quyền; quyền kế toán cấp riêng cho từng người.'} Ghi nhớ mật khẩu: quên thì phải đặt lại tại máy chủ.</span>
        <label>Họ tên<input value={fullName} onChange={e => setFullName(e.target.value)} /></label>
        <label>Tên đăng nhập<input value={userName} onChange={e => setUserName(e.target.value)} autoComplete="username" /></label>
        <label>Mật khẩu<input type="password" value={password} onChange={e => setPassword(e.target.value)} autoComplete="new-password" /></label>
        <label>Nhập lại mật khẩu<input type="password" value={confirm} onChange={e => setConfirm(e.target.value)} autoComplete="new-password" /></label>
        <button className="primary" disabled={busy || !userName || !password || !fullName || !confirm}>Tạo quản trị viên và đăng nhập</button>
      </>}
    </>}
  </div></form>
}
