import { useEffect, useState } from 'react'
import { get } from './api'

/** Một loại tiền trong danh mục của phần mềm (máy chủ khai, kiểm khi lưu). */
export interface CurrencyRef { code: string; name: string; decimalPlaces: number }

let cache: Promise<CurrencyRef[]> | null = null
/** Danh mục loại tiền dùng chung cho mọi ô chọn loại tiền: lấy từ máy chủ, không viết cứng ở từng màn. VND (đồng tiền hạch toán) luôn đứng đầu. */
export function useCurrencies(): CurrencyRef[] {
  const [list, setList] = useState<CurrencyRef[]>([])
  useEffect(() => {
    let live = true
    cache ??= get<CurrencyRef[]>('/currencies').catch(e => { cache = null; throw e })
    cache.then(l => { if (live) setList(l) }).catch(() => { if (live) setList([]) })
    return () => { live = false }
  }, [])
  return list
}

/** Số lẻ khi làm tròn tiền của một loại tiền, như hóa đơn ở máy chủ. Danh mục chưa tải xong thì đoán VND, JPY 0, loại khác 2. */
export function currencyScale(list: CurrencyRef[], code: string | null | undefined): number {
  const c = (code || 'VND').toUpperCase()
  return list.find(x => x.code === c)?.decimalPlaces ?? (c === 'VND' || c === 'JPY' ? 0 : 2)
}
