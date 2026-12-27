import { useState } from 'react'
import { post } from './api'
import { ErrorBox, Modal, ModalClose } from './common'
import { useAction } from './hooks'

/** Người đang đăng nhập tự đổi mật khẩu của mình. */
export function OwnPassword({ onClose }: { onClose: () => void }) {
  const [cur, setCur] = useState('')
  const [next, setNext] = useState('')
  const [again, setAgain] = useState('')
  const [done, setDone] = useState(false)
  const { busy, error, run } = useAction()
  const differs = again !== '' && next !== again
  const ready = !busy && !!cur && !!next && next === again
  const save = () => run(async () => { setDone(false); await post('/me/password', { currentPassword: cur, newPassword: next }); setCur(''); setNext(''); setAgain(''); setDone(true) })
  return <Modal title="Đổi mật khẩu của tôi" busy={busy} onClose={onClose} dirty={!!(cur || next || again)} onSubmit={ready ? save : undefined}
    footer={<><ModalClose disabled={busy} /><button className="primary" disabled={!ready} onClick={save}>Đổi mật khẩu</button></>}>
    <ErrorBox error={error} />
    {done && !error && <div className="msg ok" role="status">Đã đổi mật khẩu; các phiên đăng nhập khác của bạn đã bị đóng.</div>}
    {differs && <div className="msg error" role="alert">Hai lần nhập mật khẩu mới chưa giống nhau.</div>}
    <label>Mật khẩu hiện tại <input type="password" autoComplete="current-password" value={cur} onChange={e => setCur(e.target.value)} /></label>
    <label>Mật khẩu mới <input type="password" autoComplete="new-password" value={next} onChange={e => setNext(e.target.value)} /></label>
    <label>Nhập lại mật khẩu mới <input type="password" autoComplete="new-password" value={again} onChange={e => setAgain(e.target.value)} /></label>
  </Modal>
}
