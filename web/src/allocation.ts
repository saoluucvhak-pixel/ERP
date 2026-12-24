import { parseMoney } from './money'

/** Lớp "Tool" ở máy chủ gồm hai loại nghiệp vụ dùng chung bộ máy phân bổ; thẻ cũ chưa có loại thì hiện "cần xác nhận", không tự đoán. */
export type AllocationKind = 'Tool' | 'Prepaid'

export interface AllocationDraft { kind: '' | AllocationKind; quantity: string; quantityUnit: string; contractRef: string; supplierId: string }

export const kindText = (a: { class: 'FixedAsset' | 'Tool'; kind?: AllocationKind | null }) =>
  a.class === 'FixedAsset' ? 'TSCĐ' : a.kind === 'Tool' ? 'CCDC' : a.kind === 'Prepaid' ? 'Chi phí trả trước' : 'CCDC / trả trước (cần xác nhận)'

/** Dữ liệu gửi máy chủ; ném lỗi khi chưa chọn loại hoặc số lượng sai. */
export function allocationBody(d: AllocationDraft) {
  if (!d.kind) throw new Error('Chọn loại: công cụ dụng cụ hay chi phí trả trước.')
  if (d.kind === 'Prepaid') return { kind: d.kind, contractRef: d.contractRef.trim() || null, supplierId: d.supplierId || null }
  const quantity = d.quantity.trim() ? parseMoney(d.quantity) : null
  if (d.quantity.trim() && quantity == null) throw new Error('Số lượng không hợp lệ.')
  return { kind: d.kind, quantity, quantityUnit: d.quantityUnit.trim() || null }
}
