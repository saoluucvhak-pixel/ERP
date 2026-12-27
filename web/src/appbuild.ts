import { useSyncExternalStore } from 'react'

/** Máy chủ gửi kèm mọi trả lời "mã.tệp-giao-diện" (AppBuild.cs). Trang đang mở là bản cũ khi mã đổi giữa chừng, hoặc khi tệp giao diện máy chủ phục vụ khác tệp trang này đang chạy. */
export function isOldBuild(server: string, first: string, running: string): boolean {
  const serving = server.slice(server.indexOf('.') + 1)
  return server !== first || !!serving && !!running && serving !== running
}

/** Tên tệp mã chính của trang đang mở; trống khi chạy bằng vite dev. */
const runningScript = () => typeof document === 'undefined' ? '' : document.querySelector('script[type="module"][src*="/assets/"]')?.getAttribute('src')?.split('/').pop() ?? ''

let first: string | null = null
let old = false
const listeners = new Set<() => void>()

export function markOldBuild() { if (!old) { old = true; for (const l of listeners) l() } }

export function noteBuild(server: string | null | undefined) {
  if (!server || old) return
  first ??= server
  if (isOldBuild(server, first, runningScript())) markOldBuild()
}

const subscribe = (l: () => void) => { listeners.add(l); return () => { listeners.delete(l) } }
export const useOldBuild = () => useSyncExternalStore(subscribe, () => old)

/** Theo dõi /sw.js: có bản mới thay bản đang dùng thì trang này là bản cũ. Lần cài đầu tiên (chưa có bản nào) không tính. */
export function watchServiceWorker(reg: ServiceWorkerRegistration, sw: ServiceWorkerContainer) {
  reg.addEventListener('updatefound', () => {
    const next = reg.installing
    if (next && sw.controller) next.addEventListener('statechange', () => { if (next.state === 'installed' || next.state === 'activated') markOldBuild() })
  })
}

/** Bỏ khung ứng dụng đã lưu, lấy /sw.js mới rồi tải lại. Còn nội dung chưa lưu thì trình duyệt tự hỏi trước khi rời trang. */
export async function reloadToNewBuild() {
  try {
    if ('caches' in window) for (const k of await caches.keys()) if (k.startsWith('hak-shell')) await caches.delete(k)
    await (await navigator.serviceWorker?.getRegistration())?.update()
  } catch { /* máy chủ hoặc trình duyệt từ chối: vẫn tải lại */ }
  location.reload()
}
