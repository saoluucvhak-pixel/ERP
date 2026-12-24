import { get } from './api.ts'
import { askForm } from './ask.ts'

export type SimilarKind = 'Partner' | 'Item' | 'Warehouse' | 'PartnerGroup' | 'ItemGroup' | 'AssetGroup' | 'WarehouseGroup'
export interface SimilarEntry { id: string; code: string; name: string; isActive: boolean; reason: 'SameName' | 'CloseName' | 'SameTaxCode' }

const REASON_VI: Record<SimilarEntry['reason'], string> = { SameName: 'trùng tên', CloseName: 'tên gần giống', SameTaxCode: 'trùng mã số thuế' }

export const similarNote = (hits: SimilarEntry[]) =>
  `Danh mục đã có: ${hits.map(h => `${h.code} – ${h.name} (${REASON_VI[h.reason]}${h.isActive ? '' : ', ngừng dùng'})`).join('; ')}. Nếu là cùng một mục thì bấm Xem lại và dùng mục đã có, để số liệu không bị tách đôi.`

/** Hỏi lại khi tên (hoặc mã số thuế) gần trùng mục đã có. true = không có gì đáng ngờ hoặc người dùng vẫn muốn lưu. */
export async function confirmSimilar(kind: SimilarKind, name: string, opts: { taxCode?: string | null; excludeId?: string } = {}): Promise<boolean> {
  const q = new URLSearchParams({ kind, name })
  if (opts.taxCode?.trim()) q.set('taxCode', opts.taxCode.trim())
  if (opts.excludeId) q.set('excludeId', opts.excludeId)
  const hits = await get<SimilarEntry[]>(`/catalog/similar?${q}`)
  return hits.length === 0 || await askForm({ title: 'Có thể đã có trong danh mục', note: similarNote(hits), ok: 'Vẫn lưu', cancel: 'Xem lại' }) !== null
}
