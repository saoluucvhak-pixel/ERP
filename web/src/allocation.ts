import { parseMoney } from './money.ts'

/** Lớp "Tool" ở máy chủ gồm hai loại nghiệp vụ dùng chung bộ máy phân bổ; thẻ cũ chưa có loại thì hiện "cần xác nhận", không tự đoán. */
export type AllocationKind = 'Tool' | 'Prepaid'

/** Ba loại thẻ người dùng nhìn thấy, mỗi loại một tab: gộp lớp và loại phân bổ của máy chủ. */
export type CardKind = 'FixedAsset' | AllocationKind
/** Tab của một thẻ. Thẻ cũ chưa xác nhận loại ở tab Công cụ dụng cụ, chờ người dùng xác nhận chứ không tự đoán. */
export const cardKindOf = (a: { class: 'FixedAsset' | 'Tool'; kind?: AllocationKind | null }): CardKind => (a.class === 'FixedAsset' ? 'FixedAsset' : a.kind ?? 'Tool')
export const CARD_TAB: Record<CardKind, string> = { FixedAsset: 'Tài sản cố định', Tool: 'Công cụ dụng cụ', Prepaid: 'Chi phí trả trước' }

export interface AllocationDraft { kind: '' | AllocationKind; quantity: string; quantityUnit: string; contractRef: string; supplierId: string
  /** Tài sản cố định và phiếu sửa chữa mà khoản trả trước này thuộc về (đại tu, phí bảo hiểm). */ parentAssetId?: string; sourceRepairId?: string }

export const kindText = (a: { class: 'FixedAsset' | 'Tool'; kind?: AllocationKind | null }) =>
  a.class === 'FixedAsset' ? 'TSCĐ' : a.kind === 'Tool' ? 'CCDC' : a.kind === 'Prepaid' ? 'Chi phí trả trước' : 'CCDC / trả trước (cần xác nhận)'

/** Dữ liệu gửi máy chủ; ném lỗi khi chưa chọn loại hoặc số lượng sai. */
export function allocationBody(d: AllocationDraft) {
  if (!d.kind) throw new Error('Chọn loại: công cụ dụng cụ hay chi phí trả trước.')
  if (d.kind === 'Prepaid') return { kind: d.kind, contractRef: d.contractRef.trim() || null, supplierId: d.supplierId || null, parentAssetId: d.parentAssetId || null, sourceRepairId: d.sourceRepairId || null }
  const quantity = d.quantity.trim() ? parseMoney(d.quantity) : null
  if (d.quantity.trim() && quantity == null) throw new Error('Số lượng không hợp lệ.')
  return { kind: d.kind, quantity, quantityUnit: d.quantityUnit.trim() || null }
}

/** Cách sửa thẻ đã ghi tăng: thay đổi thực tế từ một ngày, hoặc sửa nhầm (bỏ trống ngày = từ đầu). */
export interface ChangeDraft { correction: boolean; effectiveFrom: string; reason: string }

/** Phần gửi kèm khi sửa thẻ đã ghi tăng; ném lỗi khi thiếu lý do hoặc thiếu ngày của một thay đổi thực tế. */
export function changeBody(c: ChangeDraft) {
  const reason = c.reason.trim()
  if (!reason) throw new Error('Ghi lý do sửa thông tin thẻ.')
  if (!c.correction && !c.effectiveFrom) throw new Error('Chọn ngày hiệu lực của thay đổi.')
  return { correction: c.correction, effectiveFrom: c.effectiveFrom || null, reason }
}
