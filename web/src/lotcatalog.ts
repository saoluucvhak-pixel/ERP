// Tồn theo lô (ERP 22): danh mục vật tư theo dõi lô có trạng thái riêng. Chỉ khi danh mục tải xong, không có vật tư theo dõi lô và báo cáo lô cũng trống mới nói "chưa có vật tư nào
// theo dõi lô"; tải lỗi, thiếu quyền hay đang tải thì nói đúng tình trạng, không hướng dẫn đổi cấu hình.
import { ApiError, isStaleContext } from './api.ts'

export interface LotItem { id: string; code: string; name: string; tracksLot?: boolean; tracksSerial?: boolean }
export type LotCatalog = { state: 'loading' } | { state: 'error'; message: string; forbidden: boolean } | { state: 'ready'; items: LotItem[] }

export function catalogOf(items: LotItem[]): LotCatalog {
  return { state: 'ready', items: items.filter(i => i.tracksLot || i.tracksSerial) }
}

export function catalogError(e: unknown): LotCatalog {
  if (isStaleContext(e)) throw e
  const forbidden = e instanceof ApiError && e.status === 403
  return { state: 'error', forbidden, message: forbidden ? 'Bạn không có quyền xem danh mục vật tư.' : `Không tải được danh mục vật tư${e instanceof Error && e.message ? `: ${e.message}` : '.'}` }
}

/** Màn chỉ hiện lời "chưa có vật tư nào theo dõi lô" khi điều đó chắc chắn đúng. `lotRows`: số dòng báo cáo lô đã tải (null là chưa tải xong). */
export function noLotItems(catalog: LotCatalog, lotRows: number | null): boolean {
  return catalog.state === 'ready' && catalog.items.length === 0 && lotRows === 0
}

export const catalogItems = (catalog: LotCatalog): LotItem[] => (catalog.state === 'ready' ? catalog.items : [])
