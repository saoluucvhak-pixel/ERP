import { useState, type ComponentType } from 'react'
import { loadPart } from './loadpart'

type Dialog = ComponentType<{ onClose: () => void }>

/** Nút mở một hộp ít dùng: nội dung hộp chỉ tải ở lần bấm đầu. Tải hỏng thì báo cạnh nút, màn đang nhập dở không bị ảnh hưởng. */
function DialogButton({ label, className, load }: { label: string; className?: string; load: () => Promise<Dialog> }) {
  const [box, setBox] = useState<{ Dialog: Dialog } | null>(null)
  const [error, setError] = useState('')
  const open = async () => { setError(''); try { setBox({ Dialog: await loadPart(load()) }) } catch (e) { setError((e as Error).message) } }
  return <>
    <button type="button" className={className} onClick={open}>{label}</button>
    {error && <span role="alert" className="muted">{error}</span>}
    {box && <box.Dialog onClose={() => setBox(null)} />}
  </>
}

const appearance = () => import('./Appearance').then(m => m.AppearanceDialog)
const printPrefs = () => import('./PrintPrefs').then(m => m.PrintPrefs)
const password = () => import('./OwnPassword').then(m => m.PasswordDialog)
export const AppearanceButton = ({ className }: { className?: string }) => <DialogButton label="Giao diện" className={className} load={appearance} />
export const PrintPrefsButton = () => <DialogButton label="Tùy chọn in" load={printPrefs} />
export const PasswordButton = () => <DialogButton label="Đổi mật khẩu của tôi" load={password} />
