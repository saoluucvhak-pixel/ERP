import { uploadPhoto, photoItems, takesPdf, type PhotoEntity } from './photoupload'
import { useCallback, useEffect, useRef, useState } from 'react'
import { get, session } from './api'
import { notSent, PHOTO_VI, sendPhotos, type PhotoItem } from './photoqueue'
import { useUnsavedGuard } from './unsaved'
import { ErrorBox } from './common'
import { useAction } from './hooks'
import { formatDateTime } from './money'

export interface PhotoMeta { id: string; fileName: string; contentType: string; sizeBytes: number; caption: string | null; uploadedAt: string }

function useBlobUrl(id: string) {
  const [url, setUrl] = useState<string | null>(null)
  useEffect(() => {
    let alive = true; let made: string | null = null
    const headers: Record<string, string> = { 'X-Device': 'web' }
    if (session.token) headers.Authorization = `Bearer ${session.token}`
    if (session.companyId) headers['X-Company-Id'] = session.companyId
    fetch(`/api/attachments/file/${id}`, { headers }).then(r => (r.ok ? r.blob() : Promise.reject())).then(b => { if (alive) { made = URL.createObjectURL(b); setUrl(made) } }).catch(() => undefined)
    return () => { alive = false; if (made) URL.revokeObjectURL(made) }
  }, [id])
  return url
}

function Thumb({ p, onOpen }: { p: PhotoMeta; onOpen: (url: string) => void }) {
  const url = useBlobUrl(p.id)
  if (url && p.contentType === 'application/pdf') return <a className="photo-thumb" href={url} target="_blank" rel="noreferrer" title={`${p.fileName} · ${formatDateTime(p.uploadedAt)}`}>📄 {p.fileName}</a>
  return url ? <button type="button" className="photo-thumb" onClick={() => onOpen(url)} title={`${p.fileName} · ${formatDateTime(p.uploadedAt)}`}><img src={url} alt={p.caption ?? p.fileName} /></button> : <span className="photo-thumb muted">…</span>
}

/** Trạng thái từng ảnh chưa xong của một phiếu, gửi lại đúng các ảnh đó hoặc bỏ. */
export function PhotoQueue({ items, busy, onRetry, onDrop }: { items: PhotoItem[]; busy: boolean; onRetry: () => void; onDrop: () => void }) {
  const left = notSent(items)
  if (left.length === 0) return null
  return <div className="msg error" role="status">Đã nhận {items.length - left.length}/{items.length} ảnh.
    <ul>{left.map(i => <li key={i.id}>{i.name}: {PHOTO_VI[i.state]}{i.error ? ` — ${i.error}` : ''}</li>)}</ul>
    <div className="photo-row"><button type="button" className="primary" disabled={busy} onClick={onRetry}>Gửi lại {left.length} ảnh</button>
      <button type="button" disabled={busy} onClick={onDrop}>Bỏ các ảnh này</button></div></div>
}
/** Ảnh đính kèm của một phiếu: xem ảnh thu nhỏ, bấm để xem lớn, chụp / chọn thêm ảnh (ảnh là chứng cứ nên không xóa). */
export function Photos({ entityType, entityId, canAdd = true, onChange }: { entityType: PhotoEntity; entityId: string; canAdd?: boolean; onChange?: () => void }) {
  const [list, setList] = useState<PhotoMeta[]>([])
  const [big, setBig] = useState<string | null>(null)
  const { busy, error, run } = useAction()
  const input = useRef<HTMLInputElement>(null)
  const [queue, setQueue] = useState<PhotoItem[]>([])
  useUnsavedGuard(notSent(queue).length > 0)
  /** Gửi xong (kể cả có ảnh lỗi) luôn đọc lại danh sách ảnh máy chủ đã nhận. */
  const send = (items: PhotoItem[]) => run(async () => {
    try { await sendPhotos(items, i => uploadPhoto(entityType, entityId, i.file, i.id), setQueue) }
    finally { setList(await get<PhotoMeta[]>(`/attachments/${entityType}/${entityId}`)); onChange?.() }
  }, { exclusive: true })
  const load = useCallback(() => run(async () => setList(await get<PhotoMeta[]>(`/attachments/${entityType}/${entityId}`))), [run, entityType, entityId])
  useEffect(() => { load() }, [load])
  return (
    <div className="photos">
      <ErrorBox error={error} />
      <div className="photo-row">
        {list.map(p => <Thumb key={p.id} p={p} onOpen={setBig} />)}
        {list.length === 0 && <span className="muted">Chưa có ảnh.</span>}
        {canAdd && <>
          <button type="button" disabled={busy} onClick={() => input.current?.click()}>{takesPdf(entityType) ? '📎 Thêm ảnh, PDF' : '📷 Thêm ảnh'}</button>
          <input ref={input} type="file" accept={takesPdf(entityType) ? 'image/*,application/pdf' : 'image/*'} {...(takesPdf(entityType) ? {} : { capture: 'environment' as const })} multiple hidden onChange={e => {
            const files = [...(e.target.files ?? [])]; e.target.value = ''
            if (files.length) send([...notSent(queue), ...photoItems(files)])
          }} />
        </>}
      </div>
      <PhotoQueue items={queue} busy={busy} onRetry={() => send(queue)} onDrop={() => setQueue([])} />
      {big && <div className="photo-big" role="dialog" aria-label="Xem ảnh" onClick={() => setBig(null)}><img src={big} alt="Ảnh phóng to" /></div>}
    </div>
  )
}

/** Nút "📷 n ảnh" trong danh sách: bấm để mở / đóng khung ảnh của phiếu (không tải ảnh của cả danh sách cùng lúc). */
export function PhotosToggle({ entityType, entityId, count, onChange }: { entityType: PhotoEntity; entityId: string; count: number; onChange?: () => void }) {
  const [open, setOpen] = useState(false)
  return <div>
    <button type="button" onClick={() => setOpen(o => !o)} aria-expanded={open}>📷 {count > 0 ? `${count} ảnh` : 'Thêm ảnh'}</button>
    {open && <Photos entityType={entityType} entityId={entityId} onChange={onChange} />}
  </div>
}
