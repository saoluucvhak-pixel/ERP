/** Hàng gửi ảnh của MỘT phiếu: mỗi tệp có mã gửi riêng nên gửi lại không tạo ảnh trùng, dù hai ảnh cùng tên. */
export interface PhotoItem<F = File> { id: string; name: string; file: F; state: 'waiting' | 'sending' | 'done' | 'failed' | 'unknown'; error?: string }
/** Máy chủ trả lời từ chối (khác với mất kết nối, khi chưa biết ảnh đã nhận chưa). */
export class PhotoRefused extends Error {}
export const PHOTO_VI: Record<PhotoItem['state'], string> = { waiting: 'chưa gửi', sending: 'đang gửi', done: 'đã nhận', failed: 'không gửi được', unknown: 'chưa rõ kết quả' }

/** Gửi lần lượt các ảnh chưa xong; một ảnh lỗi không làm bỏ các ảnh sau. */
export async function sendPhotos<F>(items: PhotoItem<F>[], send: (i: PhotoItem<F>) => Promise<void>, change: (items: PhotoItem<F>[]) => void): Promise<PhotoItem<F>[]> {
  let now = items
  const set = (id: string, p: Partial<PhotoItem<F>>) => { now = now.map(x => (x.id === id ? { ...x, ...p } : x)); change(now) }
  for (const i of items.filter(x => x.state !== 'done')) {
    set(i.id, { state: 'sending', error: undefined })
    try { await send(i); set(i.id, { state: 'done' }) }
    catch (e) { set(i.id, { state: e instanceof PhotoRefused ? 'failed' : 'unknown', error: e instanceof Error ? e.message : String(e) }) }
  }
  return now
}
export const notSent = <F>(items: PhotoItem<F>[]) => items.filter(i => i.state !== 'done')
