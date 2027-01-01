import { CARD_TAB, cardKindOf, type AllocationKind, type AllocationDraft, type ChangeDraft, kindText, allocationBody, changeBody } from './allocation'
import { useEffect, useState } from 'react'
import { get, put, type Account } from './api'
import { ErrorBox, Modal, PartnerSelect } from './common'
import { useAction, useCatalog } from './hooks'
import { ItemSelect } from './ItemSelect'
import { formatDate, formatMoney, formatMonth, today } from './money'
import { QtyInput } from './QtyInput'
import { hasPermission } from './perms'

export interface AllocationAsset { id: string; code: string; name: string; class: 'FixedAsset' | 'Tool'; kind?: AllocationKind | null; quantity?: string | null; quantityUnit?: string | null; contractRef?: string | null; supplierId?: string | null; parentAssetId?: string | null; sourceRepairId?: string | null; status?: string; rowVersion?: number }
interface HistoryRow { sequence: number; effectiveFrom: string | null; kind: AllocationKind | null; quantity: string | null; quantityUnit: string | null; contractRef: string | null; isBaseline: boolean; isCorrection: boolean; reason: string | null; createdAt: string; approvedBy: string | null }
/** `fixedKind`: form lập thẻ ở tab nào thì đúng loại của tab đó nên không hỏi lại. */
export function AllocationFields({ value, onChange, fixedKind }: { value: AllocationDraft; fixedKind?: boolean; onChange: (v: AllocationDraft) => void }) {
  const { partners } = useCatalog()
  const set = (p: Partial<AllocationDraft>) => onChange({ ...value, ...p })
  return <>
    {!fixedKind && <label>Loại phân bổ<select aria-label="Loại phân bổ" value={value.kind} onChange={e => set({ kind: e.target.value as AllocationDraft['kind'] })}>
      <option value="">— chọn —</option><option value="Tool">Công cụ dụng cụ</option><option value="Prepaid">Chi phí trả trước (thuê, bảo hiểm, dịch vụ)</option></select></label>}
    {value.kind === 'Tool' && <>
      <label>Số lượng<QtyInput aria-label="Số lượng CCDC" inputMode="decimal" value={value.quantity} onChange={e => set({ quantity: e.target.value })} /></label>
      <label>Đơn vị<input aria-label="Đơn vị CCDC" value={value.quantityUnit} maxLength={30} onChange={e => set({ quantityUnit: e.target.value })} /></label></>}
    {value.kind === 'Prepaid' && <>
      <label>Số hợp đồng / đơn bảo hiểm<input aria-label="Hợp đồng trả trước" value={value.contractRef} maxLength={100} onChange={e => set({ contractRef: e.target.value })} /></label>
      <label>Nhà cung cấp<PartnerSelect partners={partners} value={value.supplierId} onChange={supplierId => set({ supplierId })} /></label>
      <ParentFields value={value} set={set} /></>}
  </>
}

/** Tài sản cố định mà khoản trả trước thuộc về, và phiếu sửa chữa đã tập hợp chi phí đại tu. Không bắt buộc. */
function ParentFields({ value, set }: { value: AllocationDraft; set: (p: Partial<AllocationDraft>) => void }) {
  const [assets, setAssets] = useState<{ id: string; code: string; name: string; class: string; status: string }[]>([])
  const [repairs, setRepairs] = useState<{ owner: string; rows: { id: string; number: string; description: string; status: string }[] }>({ owner: '', rows: [] })
  const { error, run } = useAction()
  const parent = value.parentAssetId ?? ''
  useEffect(() => { void run(async () => setAssets(await get(`/assets?asOf=${today()}`))) }, [run])
  useEffect(() => {
    if (!parent) return
    let live = true
    void run(async () => { const rows = await get<typeof repairs.rows>(`/assets/repairs?assetId=${parent}`); if (live) setRepairs({ owner: parent, rows }) })
    return () => { live = false }
  }, [parent, run])
  return <>
    <ErrorBox error={error} />
    <label>Thuộc tài sản cố định (đại tu, bảo hiểm)<ItemSelect ariaLabel="Thuộc tài sản cố định" items={assets.filter(a => a.class === 'FixedAsset' && (a.status === 'Active' || a.id === parent))} value={parent} onChange={parentAssetId => set({ parentAssetId, sourceRepairId: '' })} empty="— không gắn —" /></label>
    {parent && <label>Từ phiếu sửa chữa<select aria-label="Phiếu sửa chữa của khoản đại tu" value={value.sourceRepairId ?? ''} onChange={e => set({ sourceRepairId: e.target.value })}><option value="">— không gắn —</option>
      {repairs.owner === parent && repairs.rows.filter(r => !['Cancelled', 'Rejected'].includes(r.status)).map(r => <option key={r.id} value={r.id}>{r.number} · {r.description}</option>)}</select></label>}
  </>
}

/** Xác nhận loại và bổ sung thông tin quản lý cho thẻ đã có. Không đổi số phân bổ, tài khoản hay thời gian. */
export function AllocationInfoEditor({ asset, onClose }: { asset: AllocationAsset; onClose: (saved?: string) => void }) {
  const [draft, setDraft] = useState<AllocationDraft>({ kind: asset.kind ?? '', quantity: asset.quantity ? formatMoney(asset.quantity) : '', quantityUnit: asset.quantityUnit ?? '', contractRef: asset.contractRef ?? '', supplierId: asset.supplierId ?? '', parentAssetId: asset.parentAssetId ?? '', sourceRepairId: asset.sourceRepairId ?? '' })
  const { busy, error, run } = useAction()
  const loading = useAction()
  const activated = !!asset.status && asset.status !== 'Draft'
  const allowed = !activated || hasPermission('voucher.approve')
  const [change, setChange] = useState<ChangeDraft>({ correction: false, effectiveFrom: today(), reason: '' })
  const [history, setHistory] = useState<HistoryRow[]>([])
  const load = loading.run
  useEffect(() => { if (activated) void load(async () => setHistory(await get<HistoryRow[]>(`/assets/${asset.id}/allocation-history`))) }, [load, asset.id, activated])
  return (
    <Modal title={`${asset.code} – ${asset.name}`} onClose={() => onClose()}>
      <p className="muted">Chỉ là thông tin quản lý: không đổi nguyên giá, tài khoản, thời gian hay số đã phân bổ.{activated && ' Thẻ đã ghi tăng: giá trị cũ được giữ lại, sổ ở các ngày trước ngày hiệu lực không đổi.'}</p>
      <ErrorBox error={error ?? loading.error} />
      {!allowed && <p className="msg">Sửa thông tin thẻ đã ghi tăng cần quyền duyệt; bạn chỉ xem được.</p>}
      <div className="form-grid"><AllocationFields value={draft} onChange={setDraft} />
        {activated && <>
          <label>Cách sửa<select aria-label="Cách sửa thông tin thẻ" value={change.correction ? 'fix' : 'change'} onChange={e => setChange({ ...change, correction: e.target.value === 'fix', effectiveFrom: e.target.value === 'fix' ? '' : today() })}>
            <option value="change">Thay đổi thực tế từ một ngày</option><option value="fix">Sửa nhầm</option></select></label>
          <label>Hiệu lực từ<input type="date" aria-label="Ngày hiệu lực thông tin thẻ" value={change.effectiveFrom} onChange={e => setChange({ ...change, effectiveFrom: e.target.value })} title={change.correction ? 'Để trống: sửa từ đầu' : undefined} /></label>
          <label>Lý do<input aria-label="Lý do sửa thông tin thẻ" value={change.reason} maxLength={500} onChange={e => setChange({ ...change, reason: e.target.value })} /></label>
        </>}
      </div>
      <button className="primary" disabled={busy || !draft.kind || !allowed} onClick={() => run(async () => {
        await put(`/assets/${asset.id}/allocation-info`, { ...allocationBody(draft), ...(activated ? changeBody(change) : {}), rowVersion: asset.rowVersion })
        onClose(`Đã lưu loại và thông tin của ${asset.code}.${draft.kind && draft.kind !== cardKindOf(asset) ? ` Thẻ đã chuyển sang tab ${CARD_TAB[draft.kind]}.` : ''}`) })}>Lưu</button>
      {history.length > 0 && <div className="scroll"><table className="grid" aria-label="Lịch sử thông tin thẻ"><thead><tr><th>Hiệu lực từ</th><th>Loại</th><th className="num">Số lượng</th><th>Đơn vị</th><th>Hợp đồng</th><th>Lý do</th><th>Người duyệt</th></tr></thead>
        <tbody>{history.map(h => <tr key={h.sequence}><td>{h.effectiveFrom ? formatDate(h.effectiveFrom) : 'từ đầu'}</td><td>{kindText({ class: asset.class, kind: h.kind })}</td><td className="num">{h.quantity ? formatMoney(h.quantity) : ''}</td><td>{h.quantityUnit ?? ''}</td><td>{h.contractRef ?? ''}</td>
          <td>{h.isBaseline ? 'Giá trị trước lần sửa đầu tiên' : `${h.isCorrection ? 'Sửa nhầm: ' : ''}${h.reason ?? ''}`}</td><td>{h.approvedBy ?? ''}</td></tr>)}</tbody></table></div>}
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
      <div className="scroll"><table className="grid"><thead><tr><th>Mã</th><th>Tên</th><th>Loại</th><th className="num">Nguyên giá</th><th className="num">Giá trị thu hồi</th><th className="num">Hao mòn trước khi chuyển sang</th><th className="num">Cơ sở phân bổ</th><th className="num">Lũy kế phải ghi</th><th className="num">Đã ghi</th>
        <th className="num">Kỳ này</th><th className="num">Còn lại</th><th>Ghi vào / lý do bằng 0</th></tr></thead>
        <tbody>{preview.rows.map(r => <tr key={r.assetId}><td>{r.code}</td><td>{r.name}</td><td>{kindText(r)}</td><td className="num">{formatMoney(r.originalCost)}</td><td className="num">{formatMoney(r.residualValue)}</td><td className="num">{formatMoney(r.openingAccumulated)}</td>
          <td className="num">{formatMoney(r.scheduleBase)}</td><td className="num">{formatMoney(r.target)}</td><td className="num">{formatMoney(r.booked)}</td><td className="num"><b>{formatMoney(r.amount)}</b></td><td className="num">{formatMoney(r.remainingAfter)}</td>
          <td>{r.reason ?? r.parts.map(p => `${code(p.accountId)}${p.label ? ` ${p.label}` : ''}: ${formatMoney(p.amount)}`).join('; ')}</td></tr>)}
          {preview.rows.length === 0 && <tr><td colSpan={12} className="muted">Không có thẻ đang dùng.</td></tr>}
          {preview.rows.length > 0 && <tr><td colSpan={9}><b>Cộng</b></td><td className="num"><b>{formatMoney(preview.total)}</b></td><td colSpan={2} /></tr>}</tbody></table></div>
    </section>
  )
}
