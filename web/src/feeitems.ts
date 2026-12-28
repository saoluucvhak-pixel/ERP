import { useEffect, useState } from 'react'
import { get, isStaleContext } from './api'

export interface FeeItem { id: string; code: string; name: string; isActive: boolean; isPassThroughFee?: boolean }
/** Mặt hàng khai là phí thu hộ, đang dùng: chọn được trên dòng hóa đơn bán. Thiếu quyền xem danh mục thì danh sách rỗng và ô chọn tự ẩn. */
export function usePassThroughItems(enabled: boolean): FeeItem[] {
  const [list, setList] = useState<FeeItem[]>([])
  useEffect(() => {
    if (!enabled) return
    let live = true
    get<FeeItem[]>('/items').then(l => { if (live) setList(l.filter(i => i.isPassThroughFee && i.isActive)) }).catch(e => { if (live && !isStaleContext(e)) setList([]) })
    return () => { live = false }
  }, [enabled])
  return enabled ? list : []
}
