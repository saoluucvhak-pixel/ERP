import { useEffect, useState } from 'react'

/** Print timestamp: refreshed right before the browser prints, so the footer shows when it was printed, not when the sheet was mounted. */
export function PrintedAt() {
  const [at, setAt] = useState(() => new Date().toLocaleString('vi-VN'))
  useEffect(() => {
    const refresh = () => setAt(new Date().toLocaleString('vi-VN'))
    window.addEventListener('beforeprint', refresh)
    return () => window.removeEventListener('beforeprint', refresh)
  }, [])
  return <>{at}</>
}
