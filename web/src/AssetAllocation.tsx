import { useState } from 'react'
import { put, type Account } from './api'
import { ErrorBox, Modal, PartnerSelect, useAction, useCatalog } from './common'
import { formatDate, formatMoney, formatMonth, parseMoney } from './money'
import { QtyInput } from './QtyInput'

/** Lớp "Tool" ở máy chủ gồm hai loại nghiệp vụ dùng chung bộ máy phân bổ; thẻ cũ chưa có loại thì hiện "cần xác nhận", không tự đoán. */
export type AllocationKind = 'Tool' | 'Prepaid'
export interface AllocationAsset { id: string; code: string; name: string; class: 'FixedAsset' | 'Tool'; kind?: AllocationKind | null; quantity?: string | null; quantityUnit?: string | null; contractRef?: string | null; supplierId?: string | null }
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

export function AllocationFields({ value, onChange }: { value: AllocationDraft; onChange: (v: AllocationDraft) => void }) {
  const { partners } = useCatalog()
  const set = (p: Partial<AllocationDraft>) => onChange({ ...value, ...p })
  return <>
    <label>Loại phân bổ<select aria-label="Loại phân bổ" value={value.kind} onChange={e => set({ kind: e.target.value as AllocationDraft['kind'] })}>
      <option value="">— chọn —</option><option value="Tool">Công cụ dụng cụ</option><option value="Prepaid">Chi phí trả trước (thuê, bảo hiểm, dịch vụ)</option></select></label>
    {value.kind === 'Tool' && <>
      <label>Số lượng<QtyInput aria-label="Số lượng CCDC" inputMode="decimal" value={value.quantity} onChange={e => set({ quantity: e.target.value })} /></label>
      <label>Đơn vị<input aria-label="Đơn vị CCDC" value={value.quantityUnit} maxLength={30} onChange={e => set({ quantityUnit: e.target.value })} /></label></>}
    {value.kind === 'Prepaid' && <>
      <label>Số hợp đồng / đơn bảo hiểm<input aria-label="Hợp đồng trả trước" value={value.contractRef} maxLength={100} onChange={e => set({ contractRef: e.target.value })} /></label>
      <label>Nhà cung cấp<PartnerSelect partners={partners} value={value.supplierId} onChange={supplierId => set({ supplierId })} /></label></>}
  </>
}

/** Xác nhận loại và bổ sung thông tin quản lý cho thẻ đã có. Không đổi số phân bổ, tài khoản hay thời gian. */
export function AllocationInfoEditor({ asset, onClose }: { asset: AllocationAsset; onClose: (saved?: string) => void }) {
  const [draft, setDraft] = useState<AllocationDraft>({ kind: asset.kind ?? '', quantity: asset.quantity ? formatMoney(asset.quantity) : '', quantityUnit: asset.quantityUnit ?? '', contractRef: asset.contractRef ?? '', supplierId: asset.supplierId ?? '' })
  const { busy, error, run } = useAction()
  return (
    <Modal title={`${asset.code} – ${asset.name}`} onClose={() => onClose()}>
      <p className="muted">Chỉ là thông tin quản lý: không đổi nguyên giá, tài khoản, thời gian hay số đã phân bổ.</p>
      <ErrorBox error={error} />
      <div className="form-grid"><AllocationFields value={draft} onChange={setDraft} /></div>
      <button className="primary" disabled={busy || !draft.kind} onClick={() => run(async () => { await put(`/assets/${asset.id}/allocation-info`, allocationBody(draft)); onClose(`Đã lưu loại và thông tin của ${asset.code}.`) })}>Lưu</button>
    </Modal>
  )
}

export interface DepreciationPreview {
  periodStart: string; periodEnd: string; total: string; blocking: string[]; fingerprint: string
  rows: { assetId: string; code: string; name: string; class: 'FixedAsset' | 'Tool'; kind: AllocationKind | null; originalCost: string; residualValue: string; openingAccumulated: string; scheduleBase: string; unitsThisPeriod: string | null
    target: string; booked: string; amount: string; remainingAfter: string; reason: string | null; parts: { accountId: string; label: string | null; amount: string }[] }[]
}

/** Bảng xem trước do máy chủ tính bằng đúng phép tính lúc ghi sổ. */
export function DepreciationPreviewTable({ preview, accounts }: { preview: DepreciationPreview; accounts: Account[] }) {
  const code = (id: string) => accounts.find(a => a.id === id)?.code ?? '?'
  return (
    <section aria-label="Xem trước khấu hao" style={{ overflowX: 'auto' }}>
      <h4>Xem trước kỳ {formatMonth(preview.periodStart)} <span className="muted">· chưa ghi sổ; đến ngày {formatDate(preview.periodEnd)}</span></h4>
      {preview.blocking.map(b => <div key={b} className="msg error">{b}</div>)}
      <table className="grid"><thead><tr><th>Mã</th><th>Tên</th><th>Loại</th><th className="num">Nguyên giá</th><th className="num">Giá trị thu hồi</th><th className="num">Hao mòn trước khi chuyển sang</th><th className="num">Cơ sở phân bổ</th><th className="num">Lũy kế phải ghi</th><th className="num">Đã ghi</th>
        <th className="num">Kỳ này</th><th className="num">Còn lại</th><th>Ghi vào / lý do bằng 0</th></tr></thead>
        <tbody>{preview.rows.map(r => <tr key={r.assetId}><td>{r.code}</td><td>{r.name}</td><td>{kindText(r)}</td><td className="num">{formatMoney(r.originalCost)}</td><td className="num">{formatMoney(r.residualValue)}</td><td className="num">{formatMoney(r.openingAccumulated)}</td>
          <td className="num">{formatMoney(r.scheduleBase)}</td><td className="num">{formatMoney(r.target)}</td><td className="num">{formatMoney(r.booked)}</td><td className="num"><b>{formatMoney(r.amount)}</b></td><td className="num">{formatMoney(r.remainingAfter)}</td>
          <td>{r.reason ?? r.parts.map(p => `${code(p.accountId)}${p.label ? ` ${p.label}` : ''}: ${formatMoney(p.amount)}`).join('; ')}</td></tr>)}
          {preview.rows.length === 0 && <tr><td colSpan={12} className="muted">Không có thẻ đang dùng.</td></tr>}
          {preview.rows.length > 0 && <tr><td colSpan={9}><b>Cộng</b></td><td className="num"><b>{formatMoney(preview.total)}</b></td><td colSpan={2} /></tr>}</tbody></table>
    </section>
  )
}
