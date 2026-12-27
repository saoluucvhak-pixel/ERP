import { useState } from 'react'
import { post } from './api'
import { ErrorBox, Modal, ModalClose } from './common'
import { useAction } from './hooks'

function usePassword() {
  const [cur, setCur] = useState('')
  const [next, setNext] = useState('')
  const [again, setAgain] = useState('')
  const [done, setDone] = useState(false)
  const { busy, error, run } = useAction()
  const ready = !busy && !!cur && !!next && !!again
  const save = () => {
    if (!ready) return
    run(async () => {
      setDone(false)
      if (next !== again) throw new Error('Hai lần nhập mật khẩu mới không khớp.')
      await post('/me/password', { currentPassword: cur, newPassword: next }); setCur(''); setNext(''); setAgain(''); setDone(true)
    })
  }
  const fields = <>
    <ErrorBox error={error} />
    {done && !error && <div className="msg ok">Đã đổi mật khẩu; các phiên đăng nhập khác của bạn đã bị đóng.</div>}
    <div className="form-row">
      <label>Mật khẩu hiện tại <input type="password" autoComplete="current-password" value={cur} onChange={e => setCur(e.target.value)} /></label>
      <label>Mật khẩu mới <input type="password" autoComplete="new-password" value={next} onChange={e => setNext(e.target.value)} /></label>
      <label>Nhập lại mật khẩu mới <input type="password" autoComplete="new-password" value={again} onChange={e => setAgain(e.target.value)} /></label>
    </div>
  </>
  const button = <button className="primary" disabled={!ready} onClick={save}>Đổi mật khẩu</button>
  return { fields, button, save, busy, dirty: !!(cur || next || again) }
}

/** Khối đổi mật khẩu ở màn Quản trị (cũng là chỗ dùng khi chưa vào công ty nào). */
export function OwnPassword() {
  const p = usePassword()
  return <section className="panel" data-section="password"><h3>Đổi mật khẩu của tôi</h3>{p.fields}{p.button}</section>
}

/** Hộp đổi mật khẩu mở từ chân thanh bên, ai cũng dùng được. */
export function PasswordDialog({ onClose }: { onClose: () => void }) {
  const p = usePassword()
  return <Modal title="Đổi mật khẩu của tôi" onClose={onClose} busy={p.busy} onSubmit={p.save} dirty={p.dirty} footer={<><ModalClose disabled={p.busy} />{p.button}</>}>{p.fields}</Modal>
}
