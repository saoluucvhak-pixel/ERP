import { useEffect, useState } from 'react'
import { get, isStaleContext } from './api'
import type { CostCenter } from './taxbudget'

/** Danh mục bộ phận cho ô chọn trên dòng chứng từ, hóa đơn, ngân sách. Không xem được (thiếu quyền) hoặc chưa khai thì trả danh sách rỗng và ô chọn tự ẩn. */
export function useCostCenters(): CostCenter[] {
  const [list, setList] = useState<CostCenter[]>([])
  useEffect(() => {
    let live = true
    get<CostCenter[]>('/cost-centers').then(l => { if (live) setList(l) }).catch(e => { if (live && !isStaleContext(e)) setList([]) })
    return () => { live = false }
  }, [])
  return list
}
