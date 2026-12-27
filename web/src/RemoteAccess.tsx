import { useCallback, useEffect, useState } from 'react'
import { get, post } from './api'
import { askConfirm } from './ask'
import { ErrorBox } from './common'
import { useAction } from './hooks'
import { formatDate } from './money'
import { base64, firewallCommand, needsService, portsToOpen, remoteBody, remoteForm, remoteMissing, resolvedText, runModeText, withMode, type CertificateKind, type RemoteForm, type RemoteMode, type RemoteSettings, type RunMode } from './remote'
import { Restarting } from './Restarting'

interface Info {
  settings: RemoteSettings; url: string | null; listening: boolean; problem: string | null; httpPort: number; windows: boolean; runMode: RunMode; machine: string; addresses: string[]
  certificate: { names: string[]; issuer: string; until: string; problem: string | null } | null; certificateError: string | null; requesting: boolean
  checks: { code: string; ok: boolean; text: string; fix: string | null }[]
}

const MODES: { mode: RemoteMode; title: string; text: string }[] = [
  { mode: 'Machine', title: 'Chỉ máy này', text: 'Máy khác không vào được. Hợp khi một người làm trên một máy.' },
  { mode: 'Lan', title: 'Mạng nội bộ', text: 'Máy tính, điện thoại cùng mạng trong văn phòng mở bằng trình duyệt, không phải cài.' },
  { mode: 'Internet', title: 'Internet', text: 'Mở từ bất cứ đâu bằng trình duyệt. Cần địa chỉ IP tĩnh, đường truyền mã hóa và mã xác thực lần hai.' }]

const targets: Record<string, string> = { login: '#login-settings', totp: '[data-section=totp]' }
const show = (fix: string) => document.querySelector(targets[fix])?.scrollIntoView({ behavior: 'smooth' })

/** Ai mở được phần mềm chạy trên máy này. Máy chủ kiểm điều kiện an toàn, lưu lựa chọn rồi tắt để mở lại với cổng mới. */
export function RemoteAccess() {
  const [info, setInfo] = useState<Info | null>(null)
  const [form, setForm] = useState<RemoteForm | null>(null)
  const [check, setCheck] = useState<{ resolved: string[]; busyPorts: number[] } | null>(null)
  const [saved, setSaved] = useState<{ url: string | null; restarts: boolean } | null>(null)
  const [file, setFile] = useState<{ certificate?: File; privateKey?: File; password: string }>({ password: '' })
  const [done, setDone] = useState('')
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => setInfo(await get<Info>('/admin/remote-access'))), [run])
  useEffect(() => { load() }, [load])
  // Đang xin chứng chỉ: tự xem lại tới khi có kết quả.
  const waiting = info?.settings.certificate === 'LetsEncrypt' && info.listening && !info.certificate && !info.certificateError
  useEffect(() => { if (!waiting) return; const t = setInterval(load, 4000); return () => clearInterval(t) }, [waiting, load])

  const put = (patch: Partial<RemoteForm>) => { setForm(f => f && { ...f, ...patch }); setCheck(null) }
  const save = async () => {
    if (!form) return
    const plain = form.mode === 'Lan' && form.certificate === 'None'
    if (!await askConfirm(form.mode === 'Machine' ? 'Chỉ mở trên máy này' : form.mode === 'Lan' ? 'Mở cho mạng nội bộ' : 'Mở ra internet',
      `${plain ? 'Không có HTTPS: người cùng mạng có công cụ nghe lén thì đọc được mật khẩu và số liệu. Chỉ dùng trong mạng của công ty, không dùng Wi-Fi chung với khách.\n' : ''}${info?.runMode === 'WindowsService' ? 'Lưu xong dịch vụ tự khởi động lại để dùng lựa chọn mới.' : 'Lưu xong phần mềm tắt; mở lại bằng biểu tượng thì lựa chọn mới có hiệu lực.'} Người đang làm việc phải đăng nhập lại.`, info?.runMode === 'WindowsService' ? 'Lưu và khởi động lại' : 'Lưu và tắt phần mềm')) return
    run(async () => setSaved(await post('/admin/remote-access', remoteBody(form, plain))))
  }
  const upload = () => run(async () => {
    setDone('')
    await post('/admin/remote-access/certificate', { certificate: base64(new Uint8Array(await file.certificate!.arrayBuffer())), privateKey: file.privateKey ? await file.privateKey.text() : null, password: file.password || null })
    setFile({ password: '' }); setInfo(await get<Info>('/admin/remote-access')); setDone('Đã nạp chứng chỉ.')
  })

  if (saved) return <section className="panel" data-section="remote">
    <h3>Truy cập từ xa</h3>
    <div className="msg ok">Đã lưu. <Restarting restarts={saved.restarts} />{saved.url && <> Sau đó máy khác vào bằng <b>{saved.url}</b>.</>}</div>
  </section>

  const missing = form && remoteMissing(form)
  const ports = form && info ? portsToOpen(form, info.httpPort) : []
  const s = info?.settings
  return <section className="panel" data-section="remote">
    <h3>Truy cập từ xa</h3>
    <ErrorBox error={error} />
    {done && !error && <div className="msg ok">{done}</div>}
    {info && s && <>
      <p>Đang mở cho: <b>{MODES.find(m => m.mode === s.mode)!.title}</b>
        {s.mode !== 'Machine' && info.listening && <span className="muted"> · {info.url ?? info.addresses.map(a => `http://${a}:${s.port}`).join(' hoặc ')}</span>}</p>
      <p>Cách chạy: <b>{runModeText(info.runMode)}</b></p>
      {needsService(form?.mode ?? s.mode, info.runMode) && <div className="msg" role="note">Máy khởi động lại (mất điện, cập nhật Windows) mà chưa ai đăng nhập và mở phần mềm thì từ xa không vào được. Nên chạy như dịch vụ Windows: đóng phần mềm, rồi mở <b>Cai dich vu Windows</b> trong Start Menu của máy này.</div>}
      {info.problem && <div className="msg error" role="alert">{info.problem}</div>}
      {s.certificate !== 'None' && (info.certificate
        ? <p>Chứng chỉ: {info.certificate.names.join(', ')} <span className="muted">do {info.certificate.issuer} cấp, dùng đến {formatDate(info.certificate.until)}{s.certificate === 'LetsEncrypt' ? ', tự gia hạn' : ''}</span></p>
        : waiting && <p className="muted">Đang xin chứng chỉ, thường mất dưới một phút…</p>)}
      {info.certificate?.problem && <div className="msg error" role="alert">{info.certificate.problem}</div>}
      {info.certificateError && <div className="msg error" role="alert">{info.certificateError} Kiểm tra tên miền và việc chuyển cổng 80 trên router. <button disabled={busy} onClick={() => run(async () => { await post('/admin/remote-access/request-certificate'); setInfo(await get<Info>('/admin/remote-access')) })}>Thử lại ngay</button></div>}

      {!form ? <button disabled={busy} onClick={() => { setDone(''); setForm(remoteForm(s)) }}>Thay đổi</button> : <>
        <div className="choice-cards" role="radiogroup" aria-label="Ai mở được phần mềm">
          {MODES.map(m => <button key={m.mode} type="button" role="radio" aria-checked={form.mode === m.mode} className={form.mode === m.mode ? 'choice selected' : 'choice'} onClick={() => { setForm(withMode(form, m.mode)); setCheck(null) }}>
            <b>{m.title}</b><span>{m.text}</span></button>)}
        </div>
        {form.mode !== 'Machine' && <>
          <ul className="plain checks" aria-label="Điều kiện an toàn">{info.checks.filter(c => form.mode === 'Internet' || c.code === 'LOGIN').map(c => <li key={c.code} data-ok={c.ok}>
            <b>{c.ok ? 'Đạt' : 'Chưa đạt'}</b> {c.text} {!c.ok && c.fix && <button type="button" onClick={() => show(c.fix!)}>Mở chỗ thiết lập</button>}</li>)}</ul>
          <div className="form-row">
            <label>Đường truyền <select value={form.certificate} onChange={e => put({ certificate: e.target.value as CertificateKind, port: e.target.value === 'None' ? '5090' : '443' })}>
              {form.mode === 'Internet' && <option value="LetsEncrypt">HTTPS, chứng chỉ Let's Encrypt miễn phí, tự cấp</option>}
              <option value="File">HTTPS, chứng chỉ công ty tự mua</option>
              {form.mode === 'Lan' && <option value="None">HTTP, không mã hóa</option>}
            </select></label>
            {(form.mode === 'Internet' || form.certificate !== 'None') && <label>Tên miền hoặc IP tĩnh <input value={form.address} placeholder="erp.congty.vn" onChange={e => put({ address: e.target.value })} /></label>}
            <label>Cổng <input inputMode="numeric" size={6} value={form.port} onChange={e => put({ port: e.target.value })} /></label>
            {form.certificate === 'LetsEncrypt' && <label>Thư nhận nhắc (không bắt buộc) <input type="email" value={form.email} onChange={e => put({ email: e.target.value })} /></label>}
          </div>
          {form.certificate === 'LetsEncrypt' && <label className="inline"><input type="checkbox" checked={form.agreeTerms} onChange={e => put({ agreeTerms: e.target.checked })} /> <span>Đồng ý <a href="https://letsencrypt.org/repository/" target="_blank" rel="noreferrer">điều khoản của Let's Encrypt</a>. Tên miền hoặc IP{form.email.trim() ? ', địa chỉ thư' : ''} được gửi tới Let's Encrypt; tên trên chứng chỉ là thông tin công khai.</span></label>}
          {form.certificate === 'File' && <fieldset className="plain"><legend>Tệp chứng chỉ</legend>
            <p className="muted">{info.certificate ? `Đang có: ${info.certificate.names.join(', ')}, dùng đến ${formatDate(info.certificate.until)}.` : 'Chưa nạp.'} Nhận tệp .pfx, hoặc tệp .crt/.pem kèm khóa .key.</p>
            <div className="form-row">
              <label>Chứng chỉ <input type="file" accept=".pfx,.p12,.crt,.cer,.pem" onChange={e => setFile(f => ({ ...f, certificate: e.target.files?.[0] }))} /></label>
              <label>Khóa riêng <input type="file" accept=".key,.pem" onChange={e => setFile(f => ({ ...f, privateKey: e.target.files?.[0] }))} /></label>
              <label>Mật khẩu tệp <input type="password" autoComplete="off" value={file.password} onChange={e => setFile(f => ({ ...f, password: e.target.value }))} /></label>
              <button type="button" disabled={busy || !file.certificate} onClick={upload}>Nạp chứng chỉ</button>
            </div></fieldset>}
          <details><summary>Việc cần làm trên máy và router</summary><ol>
            <li>Mở tường lửa của máy cho cổng {ports.join(' và ')}.{info.windows && <> Mở Command Prompt bằng quyền quản trị rồi chạy: <code>{firewallCommand(ports)}</code></>}</li>
            {form.mode === 'Internet' && <>
              <li>Trên router, chuyển cổng {ports.join(' và ')} từ ngoài vào máy này ({info.addresses.join(' hoặc ') || info.machine}). Chỉ chuyển các cổng này, không chuyển cổng PostgreSQL hay Remote Desktop.</li>
              <li>Đặt địa chỉ của máy này trong mạng là cố định để router không chuyển nhầm máy.</li>
              <li>Có tên miền thì trỏ bản ghi A về địa chỉ IP tĩnh nhà mạng cấp.</li></>}
            <li>Máy này phải bật và phần mềm phải đang chạy thì người khác mới vào được.</li>
          </ol></details>
          {check && <div className={`msg ${check.busyPorts.length > 0 || form.mode === 'Internet' && /[a-z]/i.test(form.address) && check.resolved.length === 0 ? 'error' : 'ok'}`}>
            {check.busyPorts.length > 0 ? `Cổng ${check.busyPorts.join(', ')} đang bị chương trình khác dùng. ` : 'Cổng còn trống. '}
            {form.mode === 'Internet' && /[a-z]/i.test(form.address) && resolvedText(form.address.trim(), check.resolved)}</div>}
        </>}
        <div className="form-row">
          {form.mode !== 'Machine' && <button type="button" disabled={busy || !form.port.trim() || form.certificate !== 'None' && !form.address.trim()} onClick={() => run(async () => setCheck(await post('/admin/remote-access/check', remoteBody(form, true))))}>Kiểm tra</button>}
          <button type="button" className="primary" disabled={busy || !!missing} onClick={save}>Lưu</button>
          <button type="button" onClick={() => { setForm(null); setCheck(null) }}>Thôi</button>
          {missing && <span className="muted">{missing}</span>}
        </div>
      </>}
    </>}
  </section>
}
