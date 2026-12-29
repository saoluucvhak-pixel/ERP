import { useCallback, useEffect, useMemo, useState } from 'react'
import { get } from './api'
import type { CardKind } from './allocation'
import { usePermission } from './perms'
import { branchOf, effectiveDefaults, fitsKind, type ItemDefaults } from './grouptree'

export type GroupDomain = 'Partner' | 'Item' | 'Asset' | 'Warehouse'

export interface GroupRow { id: string; domain: GroupDomain; code: string; name: string; parentId: string | null; level: number; isActive: boolean; note: string | null; directMembers: number; allMembers: number; children: number; defaultCreditLimit?: string | null; defaultPaymentTermsDays?: number | null; defaultVatRate?: string | null; asset?: AssetDefaults | null; assetKind?: CardKind | null; item?: ItemDefaults | null }

export interface AssetDefaults { assetAccountId?: string | null; accumulatedAccountId?: string | null; expenseAccountId?: string | null; usefulLifeMonths?: number | null; method?: number | null }

export const METHOD_CODE: Record<number, string> = { 1: 'StraightLine', 2: 'TimeBased', 3: 'UnitsOfProduction', 4: 'DecliningBalance' }

export const METHOD_NUM: Record<string, number> = { StraightLine: 1, TimeBased: 2, UnitsOfProduction: 3, DecliningBalance: 4 }

export interface GroupLink { entityId: string; groupId: string; isPrimary?: boolean }

/** Loại danh mục trên màn Nhóm danh mục: nhóm tài sản tách theo ba tab TSCĐ, CCDC, Chi phí trả trước. */
export const CATALOGS: { key: string; domain: GroupDomain; kind?: CardKind; label: string }[] = [
  { key: 'Partner', domain: 'Partner', label: 'Đối tượng' }, { key: 'Item', domain: 'Item', label: 'Vật tư, hàng hóa' },
  { key: 'FixedAsset', domain: 'Asset', kind: 'FixedAsset', label: 'Tài sản cố định' }, { key: 'Tool', domain: 'Asset', kind: 'Tool', label: 'Công cụ dụng cụ' }, { key: 'Prepaid', domain: 'Asset', kind: 'Prepaid', label: 'Chi phí trả trước' },
  { key: 'Warehouse', domain: 'Warehouse', label: 'Kho' },
]

/** Cây nhóm và quan hệ mục – nhóm của một loại danh mục; lọc "thuộc nhóm" tính cả mọi nhóm con. `kind`: chỉ lấy nhóm tài sản dùng được cho loại thẻ đó. */
export function useGroups(domain: GroupDomain, kind?: CardKind) {
  const [all, setTree] = useState<GroupRow[]>([])
  const tree = useMemo(() => all.filter(g => fitsKind(g, kind)), [all, kind])
  const [links, setLinks] = useState<GroupLink[]>([])
  const canView = usePermission('voucher.view')
  const reload = useCallback(async () => {
    if (!canView) { setTree([]); setLinks([]); return }   // máy chủ đòi quyền này; vai trò hẹp (thủ kho) thì không hiện ô lọc theo nhóm
    try {
      setTree(await get<GroupRow[]>(`/groups/${domain}`)); setLinks(await get<GroupLink[]>(`/groups/${domain}/links`))
    } catch { setTree([]); setLinks([]) }
  }, [domain, canView])
  // oxlint-disable-next-line react/set-state-in-effect -- tải cây nhóm khi mở
  useEffect(() => { reload() }, [reload])
  const byId = useMemo(() => Object.fromEntries(all.map(g => [g.id, g])), [all])
  const subtree = useCallback((id: string) => branchOf(all, id), [all])
  const groupsOf = useCallback((entityId: string) => links.filter(l => l.entityId === entityId).map(l => byId[l.groupId]).filter(Boolean), [links, byId])
  const inGroup = useCallback((entityId: string, groupId: string) => { const s = subtree(groupId); return links.some(l => l.entityId === entityId && s.has(l.groupId)) }, [links, subtree])
  /** Mặc định có hiệu lực của nhóm: giá trị của nhóm, thiếu thì kế thừa nhóm cha gần nhất có khai (từng ô riêng). */
  const defaultsOf = useCallback((id: string) => effectiveDefaults(byId, id).value, [byId])
  // Dấu cách cứng: danh sách chọn bỏ dấu cách thường ở đầu dòng nên không thấy cấp nhóm.
  const options = useMemo(() => tree.map(g => ({ value: g.id, label: `${'  '.repeat(g.level)}${g.code} – ${g.name}${g.isActive ? '' : ' (ngừng)'}` })), [tree])
  return { tree, links, reload, byId, groupsOf, inGroup, options, defaultsOf }
}

/** Ô chọn nhóm đối tượng và nhóm vật tư cho các danh sách lọc ở máy chủ; công ty chưa lập nhóm thì không hiện. */
export const groupSelects = (partners: { options: { value: string; label: string }[] } | null, items: { options: { value: string; label: string }[] } | null, kind?: 'Sales' | 'Purchase') => [
  ...(partners?.options.length ? [{ key: 'partnerGroupId', label: kind === 'Sales' ? 'Nhóm khách hàng' : kind === 'Purchase' ? 'Nhóm nhà cung cấp' : 'Nhóm đối tượng', options: partners.options }] : []),
  ...(items?.options.length ? [{ key: 'itemGroupId', label: 'Nhóm vật tư', options: items.options }] : []),
]
