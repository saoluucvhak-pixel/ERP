interface Doc { fonts?: { ready: Promise<unknown> }; querySelectorAll: (s: string) => ArrayLike<{ complete: boolean; addEventListener: (e: string, f: () => void, o?: { once: boolean }) => void }> }

/** Chờ phông và mọi hình trong trang in (tải xong hoặc lỗi), rồi chờ trình duyệt vẽ xong. */
export async function waitUntilPrintable(doc: Doc, frame: (f: () => void) => unknown = f => requestAnimationFrame(() => f())): Promise<void> {
  await doc.fonts?.ready
  await Promise.all(Array.from(doc.querySelectorAll('.print-sheet img')).filter(i => !i.complete)
    .map(i => new Promise<void>(done => { i.addEventListener('load', done, { once: true }); i.addEventListener('error', done, { once: true }) })))
  await new Promise<void>(done => frame(() => frame(done)))
}

/** Chỉ in nội dung PrintSheet (window.print chờ tới khi hộp thoại in đóng). */
export function printSheet() {
  document.body.classList.add('print-sheet-mode')
  try { window.print() } finally { document.body.classList.remove('print-sheet-mode') }
}
