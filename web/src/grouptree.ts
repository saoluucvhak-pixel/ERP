import { matchesQuery } from './filter.ts'
import type { AssetDefaults, GroupRow } from './groupdata.ts'
import type { CardKind } from './allocation.ts'

/** Nhóm tài sản dùng được cho loại thẻ này: nhóm của đúng loại và nhóm dùng chung (lập trước khi tách ba tab). */
export const fitsKind = (g: Pick<GroupRow, 'assetKind'>, kind?: CardKind) => !kind || !g.assetKind || g.assetKind === kind

/** Mã nhóm và mọi nhóm con, cháu của nó. */
export function branchOf(tree: Pick<GroupRow, 'id' | 'parentId'>[], id: string): Set<string> {
  const set = new Set([id])
  for (let grew = true; grew;) { grew = false; for (const g of tree) if (g.parentId && set.has(g.parentId) && !set.has(g.id)) { set.add(g.id); grew = true } }
  return set
}

/**
 * Các dòng của cây đang thấy: nhánh đã thu gọn thì ẩn nhóm con. Khi tìm (không dấu, nhiều từ) thì bỏ qua thu gọn, hiện nhóm khớp cùng các nhóm cha của nó để biết nhóm nằm ở đâu.
 */
export function visibleTree<T extends Pick<GroupRow, 'id' | 'parentId' | 'code' | 'name'>>(tree: T[], closed: Set<string>, q: string): T[] {
  const byId = new Map(tree.map(g => [g.id, g]))
  const above = (g: T) => { const out: T[] = []; for (let p = g.parentId ? byId.get(g.parentId) : undefined; p; p = p.parentId ? byId.get(p.parentId) : undefined) out.push(p); return out }
  if (!q.trim()) return tree.filter(g => !above(g).some(p => closed.has(p.id)))
  const keep = new Set<string>()
  for (const g of tree) if (matchesQuery(`${g.code} ${g.name}`, null, q)) { keep.add(g.id); above(g).forEach(p => keep.add(p.id)) }
  return tree.filter(g => keep.has(g.id))
}

export interface ItemDefaults { unit?: string | null; inventoryAccountId?: string | null; revenueAccountId?: string | null; expenseAccountId?: string | null }
export type Defaults = AssetDefaults & ItemDefaults & { vatRate?: string | null; creditLimit?: string | null; termsDays?: number | null }
const ownDefaults = (g: GroupRow): Defaults => ({ ...g.asset, ...g.item, expenseAccountId: g.asset?.expenseAccountId ?? g.item?.expenseAccountId, vatRate: g.defaultVatRate, creditLimit: g.defaultCreditLimit, termsDays: g.defaultPaymentTermsDays })

/** Mặc định có hiệu lực của nhóm: giá trị của chính nhóm, ô nào trống thì lấy của nhóm cha gần nhất có khai. `from` là mã nhóm đã cho giá trị đó. */
export function effectiveDefaults(byId: Record<string, GroupRow>, id: string): { value: Defaults; from: Record<string, string> } {
  const value: Record<string, unknown> = {}, from: Record<string, string> = {}
  for (let g: GroupRow | undefined = byId[id]; g; g = g.parentId ? byId[g.parentId] : undefined) {
    if (!g.isActive) continue
    for (const [k, v] of Object.entries(ownDefaults(g))) if (v != null && v !== '' && !(k in value)) { value[k] = v; from[k] = g.code }
  }
  return { value, from }
}
