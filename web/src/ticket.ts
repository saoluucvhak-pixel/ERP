/** Vé một lần do biểu tượng trên máy đưa qua phần sau dấu # của địa chỉ (trình duyệt không gửi phần này lên mạng). */
export function ticketFromHash(hash: string): string | null {
  const m = /^#direct=([A-Za-z0-9._-]{1,200})$/.exec(hash)
  return m ? m[1] : null
}

/** Lấy vé rồi xóa ngay khỏi thanh địa chỉ và lịch sử; vé chỉ còn trong bộ nhớ của tab này. */
function takeLaunchTicket(): string | null {
  if (typeof window === 'undefined') return null
  const t = ticketFromHash(window.location.hash)
  if (window.location.hash.startsWith('#direct=')) window.history.replaceState(null, '', window.location.pathname + window.location.search)
  return t
}
let ticket = takeLaunchTicket()

export const hasLaunchTicket = () => ticket !== null
/** Vé chỉ dùng được một lần: lấy ra là hết. */
export function consumeLaunchTicket(): string | null { const t = ticket; ticket = null; return t }
