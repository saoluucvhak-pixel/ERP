import { useEffect, useEffectEvent, useState, type ComponentType } from 'react'
import { loadPart } from './loadpart'
import { navStore } from './nav'
// TwoFactor đã nằm trong gói chính (App.tsx và Admin.tsx nhập tĩnh cho luồng bắt buộc mã xác thực), nên nạp động ở đây không tách được gói nào.
import { TwoFactorDialog } from './TwoFactor'

type Dialog = ComponentType<{ onClose: () => void }>

/** Nút mở một hộp ít dùng: nội dung hộp chỉ tải ở lần bấm đầu. Tải hỏng thì báo cạnh nút, màn đang nhập dở không bị ảnh hưởng. */
function DialogButton({ label, className, load, fromSearch }: { label: string; className?: string; load: () => Promise<Dialog>; fromSearch?: 'password' | 'totp' }) {
  const [box, setBox] = useState<{ Dialog: Dialog } | null>(null)
  const [error, setError] = useState('')
  const open = async () => { setError(''); try { setBox({ Dialog: await loadPart(load()) }) } catch (e) { setError((e as Error).message) } }
  const ask = useEffectEvent(open)
  useEffect(() => {
    if (!fromSearch) return
    const go = () => { void ask() }
    const dialogs = (navStore.dialogs ??= {}); dialogs[fromSearch] = go   // ô tìm chức năng mở cùng hộp này, không cần sang màn khác
    return () => { if (dialogs[fromSearch] === go) delete dialogs[fromSearch] }
  }, [fromSearch])
  return <>
    <button type="button" className={className} onClick={open}>{label}</button>
    {error && <span role="alert" className="muted">{error}</span>}
    {box && <box.Dialog onClose={() => setBox(null)} />}
  </>
}

const appearance = () => import('./Appearance').then(m => m.AppearanceDialog)
const printPrefs = () => import('./PrintPrefs').then(m => m.PrintPrefs)
const password = () => import('./OwnPassword').then(m => m.OwnPassword)
const totp = () => Promise.resolve(TwoFactorDialog)
export const AppearanceButton = ({ className }: { className?: string }) => <DialogButton label="Giao diện" className={className} load={appearance} />
export const PrintPrefsButton = () => <DialogButton label="Tùy chọn in" load={printPrefs} />
export const PasswordButton = () => <DialogButton label="Đổi mật khẩu của tôi" fromSearch="password" load={password} />
export const TwoFactorButton = () => <DialogButton label="Mã xác thực của tôi" fromSearch="totp" load={totp} />
