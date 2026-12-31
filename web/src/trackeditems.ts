import { useEffect, useState } from 'react'
import { get } from './api'
import type { LotTracking } from './lots'

/** Vật tư kèm cách theo dõi lô, số sê-ri (từ /items), cho các màn không tự tải danh mục vật tư. */
export interface TrackedItem extends LotTracking { id: string; code: string; unit: string }

/** Danh mục vật tư theo dõi lô hoặc số sê-ri của công ty; lỗi tải thì coi như không có (ô lô không hiện, máy chủ vẫn kiểm khi lưu, ghi sổ). */
export function useTrackedItems(): Map<string, TrackedItem> {
  const [map, setMap] = useState<Map<string, TrackedItem>>(new Map())
  useEffect(() => {
    let stop = false
    get<TrackedItem[]>('/items').then(r => { if (!stop) setMap(new Map(r.filter(i => i.tracksLot || i.tracksSerial).map(i => [i.id, i]))) }).catch(() => { if (!stop) setMap(new Map()) })
    return () => { stop = true }
  }, [])
  return map
}
