import { useState } from 'react'
import { Modal } from './common'
import { MODES, PHOTOS, SKINS, lookAttributes, setLook, systemDark, useLook, type Skin } from './theme'

/** Nút mở hộp chọn giao diện. Đổi là thấy ngay và được lưu ngay trên máy này. */
export function AppearanceButton({ className }: { className?: string }) {
  const [open, setOpen] = useState(false)
  return <>
    <button type="button" className={className} onClick={() => setOpen(true)}>Giao diện</button>
    {open && <AppearanceDialog onClose={() => setOpen(false)} />}
  </>
}

function AppearanceDialog({ onClose }: { onClose: () => void }) {
  const look = useLook()
  const current = SKINS.find(s => s.key === look.skin)!
  const option = (s: Skin) => (
    <button key={s.key} type="button" className="skin-option" aria-pressed={s.key === look.skin} onClick={() => setLook({ skin: s.key })}>
      <span className="skin-preview" aria-hidden {...lookAttributes({ ...look, skin: s.key }, systemDark())}>
        <span className="side"><i /><i className="on" /><i /><i /></span>
        <span className="page"><span className="card"><i /><i /><i /><i /></span></span>
      </span>
      {s.name}
    </button>)
  return (
    <Modal title="Giao diện" quick onClose={onClose} footer={<button className="primary" onClick={onClose}>Xong</button>}>
      <div className="skin-title">Sáng hoặc tối</div>
      <div className="skin-modes">{MODES.map(m => <button key={m.key} type="button" aria-pressed={m.key === look.mode} disabled={current.darkOnly} onClick={() => setLook({ mode: m.key })}>{m.name}</button>)}</div>
      {current.darkOnly && <span className="muted">{current.name} chỉ có chế độ tối.</span>}
      <div className="skin-title">Kính mờ</div>
      <div className="skin-grid">{SKINS.filter(s => s.glass).map(option)}</div>
      {current.glass && <>
        <div className="skin-title">Ảnh nền</div>
        <div className="skin-grid">{PHOTOS.map(p => (
          <button key={p.key} type="button" className="skin-option" aria-pressed={p.key === (look.photo ?? current.photo)} onClick={() => setLook({ photo: p.key })}>
            <span className="skin-photo" aria-hidden {...lookAttributes({ ...look, photo: p.key }, systemDark())} />{p.name}</button>))}</div>
      </>}
      <div className="skin-title">Màu phẳng</div>
      <div className="skin-grid">{SKINS.filter(s => !s.glass).map(option)}</div>
      <span className="muted">Lựa chọn được lưu trên máy này. Bản in không đổi theo giao diện.</span>
    </Modal>
  )
}
