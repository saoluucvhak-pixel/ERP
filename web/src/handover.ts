/** Phần tính của biên bản bàn giao công trình: chia chi phí còn lại cho từng tài sản. */
import { addMoney, parseMoney, subMoney } from './money.ts'

export interface CostParts { building: string; toInstall: string; ready: string; tools: string; other: string; total: string }
export type HandoverKind = 'Building' | 'EquipmentToInstall' | 'EquipmentReady' | 'Tools' | 'Other'
export const HANDOVER_KINDS: readonly { key: HandoverKind; sum: keyof CostParts; label: string }[] = [
  { key: 'Building', sum: 'building', label: 'Xây lắp' }, { key: 'EquipmentToInstall', sum: 'toInstall', label: 'Thiết bị cần lắp' }, { key: 'EquipmentReady', sum: 'ready', label: 'Thiết bị không cần lắp' }, { key: 'Tools', sum: 'tools', label: 'Công cụ, dụng cụ' }, { key: 'Other', sum: 'other', label: 'Chi phí khác' },
]
export interface AssetDraft { name: string; assetAccountId: string; parts: Record<HandoverKind, string> }
export const emptyAsset = (name: string): AssetDraft => ({ name, assetAccountId: '', parts: { Building: '', EquipmentToInstall: '', EquipmentReady: '', Tools: '', Other: '' } })

/** Phần còn lại của từng nội dung sau khi trừ các tài sản đang nhập; ô chưa đọc được coi như chưa nhập. */
export const leftAfter = (remaining: CostParts, assets: AssetDraft[]) => Object.fromEntries(HANDOVER_KINDS.map(k => [k.key, subMoney(remaining[k.sum], addMoney(assets.map(a => parseMoney(a.parts[k.key]) ?? '0')))])) as Record<HandoverKind, string>

export function handoverBody(head: { date: string; workItem: string; note: string }, assets: AssetDraft[]): { body?: object; error?: string } {
  if (!head.date) return { error: 'Chọn ngày bàn giao.' }
  if (!head.workItem.trim()) return { error: 'Ghi hạng mục bàn giao.' }
  const rows = []
  for (const [i, a] of assets.entries()) {
    if (!a.name.trim()) return { error: `Tài sản ${i + 1}: ghi tên tài sản.` }
    if (!a.assetAccountId) return { error: `Tài sản ${i + 1}: chọn tài khoản nguyên giá.` }
    const parts = []
    for (const k of HANDOVER_KINDS) {
      if (!a.parts[k.key].trim()) continue
      const amount = parseMoney(a.parts[k.key])
      if (amount === null) return { error: `Tài sản ${i + 1}: ${k.label} không phải số hợp lệ.` }
      if (amount !== '0') parts.push({ kind: k.key, amount })
    }
    if (parts.length === 0) return { error: `Tài sản ${i + 1}: nhập giá trị bàn giao.` }
    rows.push({ name: a.name.trim(), assetAccountId: a.assetAccountId, parts })
  }
  return { body: { date: head.date, workItem: head.workItem.trim(), note: head.note.trim() || null, assets: rows } }
}
