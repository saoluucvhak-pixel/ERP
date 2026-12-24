import { useCallback, useEffect, useRef, useState } from 'react'
import { refuseReason, type ActionOptions } from './actions'
import { get, isStaleContext, type Account, type Partner } from './api'
import { hasPermission } from './perms'

/** Runs an async action, tracking busy state and the last error. */
export function useAction() {
  const [inFlight, setInFlight] = useState(0)
  const [error, setError] = useState<unknown>(null)
  const count = useRef(0)   // số thao tác đang chạy, đọc được ngay trong cùng một lần bấm (state chỉ cập nhật sau render)
  const run = useCallback(async <T,>(fn: () => Promise<T>, opts?: ActionOptions): Promise<T | undefined> => {
    const refused = refuseReason(opts, count.current, hasPermission)
    if (refused) { if (refused.reason === 'permission') setError(refused); return undefined }
    // Đếm số thao tác đang chạy: thao tác thứ nhất xong không được làm "hết bận" khi thao tác thứ hai còn chạy.
    count.current++; setInFlight(n => n + 1); setError(null)
    try { return await fn() } catch (e) { if (!isStaleContext(e)) setError(e); return undefined } finally { count.current--; setInFlight(n => n - 1) }
  }, [])
  return { busy: inFlight > 0, error, setError, run }
}

export function useCatalog() {
  const [accounts, setAccounts] = useState<Account[]>([])
  const [partners, setPartners] = useState<Partner[]>([])
  useEffect(() => {
    get<Account[]>('/accounts').then(setAccounts).catch(e => { if (!isStaleContext(e)) setAccounts([]) })
    get<Partner[]>('/partners').then(setPartners).catch(e => { if (!isStaleContext(e)) setPartners([]) })
  }, [])
  return { accounts, partners, postable: accounts.filter(a => a.isPostable && a.isActive) }
}
