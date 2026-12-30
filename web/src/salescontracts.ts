import { useEffect, useState } from 'react'
import { get, isStaleContext } from './api'

/** Hợp đồng bán dùng để gắn chi phí trực tiếp: đang hiệu lực hoặc đã thanh lý (chi phí phát sinh sau thanh lý vẫn tính cho hợp đồng). */
export interface SalesContractRef { id: string; code: string; name: string; status: string }

const OPEN = new Set(['Active', 'Completed'])

/** Danh sách hợp đồng bán cho ô "Hợp đồng bán" trên dòng chi phí. Không xem được hoặc chưa có hợp đồng thì trả rỗng và ô tự ẩn. */
export function useSalesContracts(enabled = true): SalesContractRef[] {
  const [list, setList] = useState<SalesContractRef[]>([])
  useEffect(() => {
    if (!enabled) return
    let live = true
    get<SalesContractRef[]>('/contracts?kind=Sales').then(l => { if (live) setList(l.filter(c => OPEN.has(c.status))) }).catch(e => { if (live && !isStaleContext(e)) setList([]) })
    return () => { live = false }
  }, [enabled])
  return enabled ? list : []
}
