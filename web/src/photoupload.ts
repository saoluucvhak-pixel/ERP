import { newIdempotencyKey, session } from './api'
import { PhotoRefused, type PhotoItem } from './photoqueue'

/** Thu nhỏ ảnh chụp từ camera (cạnh dài tối đa 1600 px, JPEG 0,8) trước khi gửi: tiết kiệm đường truyền LAN / Wi-Fi và dung lượng lưu trữ. */
export async function shrinkImage(file: File, maxSide = 1600, quality = 0.8): Promise<Blob> {
  if (!/^image\/(jpeg|png|webp)$/.test(file.type)) return file          // định dạng khác (ví dụ HEIC) để máy chủ từ chối với thông báo rõ ràng
  try {
    const bmp = await createImageBitmap(file)
    const scale = Math.min(1, maxSide / Math.max(bmp.width, bmp.height))
    if (scale === 1 && file.size < 1_500_000) { bmp.close(); return file }
    const canvas = document.createElement('canvas')
    canvas.width = Math.round(bmp.width * scale); canvas.height = Math.round(bmp.height * scale)
    canvas.getContext('2d')!.drawImage(bmp, 0, 0, canvas.width, canvas.height)
    bmp.close()
    const blob = await new Promise<Blob | null>(res => canvas.toBlob(res, 'image/jpeg', quality))
    return blob && blob.size < file.size ? blob : file
  } catch { return file }
}

/** Gửi một ảnh lên phiếu (thân yêu cầu là chính ảnh; máy chủ kiểm tra chữ ký tệp, tối đa 8 MB). */
/** Loại phiếu nhận ảnh đính kèm; hồ sơ tạm ứng và đợt quyết toán nhận cả PDF (hóa đơn, biên lai scan). */
export type PhotoEntity = 'maintenance_request' | 'asset_repair' | 'advance' | 'advance_settlement'
export const takesPdf = (e: PhotoEntity) => e === 'advance' || e === 'advance_settlement'

export async function uploadPhoto(entityType: PhotoEntity, entityId: string, file: File, uploadId: string) {
  const blob = await shrinkImage(file)
  const q = new URLSearchParams({ fileName: file.name || 'anh.jpg', uploadId })
  const headers: Record<string, string> = { 'Content-Type': blob.type || 'application/octet-stream', 'X-Device': 'web' }
  if (session.token) headers.Authorization = `Bearer ${session.token}`
  if (session.companyId) headers['X-Company-Id'] = session.companyId
  let res: Response
  try { res = await fetch(`/api/attachments/${entityType}/${entityId}?${q}`, { method: 'POST', headers, body: blob }) }
  catch { throw new Error('Không kết nối được máy chủ ERP để gửi ảnh.') }
  if (!res.ok) { const d = await res.json().catch(() => null); throw new (res.status >= 500 ? Error : PhotoRefused)(d?.message ?? `Gửi ảnh không được (mã ${res.status}).`) }
}

export const photoItems = (files: File[]): PhotoItem[] => files.map(file => ({ id: newIdempotencyKey(), name: file.name || 'ảnh chụp', file, state: 'waiting' }))
