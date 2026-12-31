import { useState } from 'react'
import { get } from './api'
import { fillLots, formatLots, lotOptionsText, lotPlaceholder, type LotPick, type LotTracking, type LotUse } from './lots'
import { formatMoney } from './money'

/**
 * Ô ghi lô, số sê-ri của một dòng trên phiếu do màn khác lập (lệnh sản xuất, giao hàng, sửa chữa, trả hàng). Cùng cách gõ với màn Kho (`parseLots`).
 * `options`: các lô còn trả được do máy chủ tính, bấm "Điền lô" để điền theo số lượng. `suggest`: gợi ý lô xuất theo hạn dùng gần nhất ở kho (như màn Kho).
 */
export function LotField({ item, value, onChange, use, label, quantity, options, suggest, disabled, onError }: {
  item: LotTracking & { id: string; unit?: string }; value: string; onChange: (text: string) => void; use: LotUse; label: string; quantity: string | null
  options?: LotPick[] | null; suggest?: { warehouseId: string; date: string } | null; disabled?: boolean; onError?: (e: unknown) => void
}) {
  const serial = !!item.tracksSerial
  const [busy, setBusy] = useState(false)
  const pull = async () => {
    if (!suggest || !quantity) return
    setBusy(true)
    try {
      const r = await get<{ lots: LotPick[]; shortfall: string }>(`/stock/lots/suggest?${new URLSearchParams({ warehouseId: suggest.warehouseId, itemId: item.id, quantity, date: suggest.date })}`)
      onChange(formatLots(r.lots, serial))
      if (r.shortfall !== '0') onError?.(new Error(`${label}: các lô còn tồn thiếu ${formatMoney(r.shortfall)}${item.unit ? ` ${item.unit}` : ''}.`))
    } catch (e) { onError?.(e) } finally { setBusy(false) }
  }
  return (
    <span style={{ display: 'inline-flex', flexWrap: 'wrap', gap: 4, alignItems: 'center' }}>
      <input aria-label={label} size={26} value={value} disabled={disabled} placeholder={lotPlaceholder(serial, use)} onChange={e => onChange(e.target.value)}
        title={serial ? 'Số sê-ri cách nhau dấu phẩy' : 'Lô: mã: số lượng: ngày sản xuất: hạn dùng, các lô cách nhau dấu chấm phẩy'} />
      {options && options.length > 0 && <>
        <button type="button" disabled={disabled} onClick={() => onChange(fillLots(options, quantity, serial))}>Điền lô</button>
        <span className="muted">còn trả được: {lotOptionsText(options, serial)}</span></>}
      {options && options.length === 0 && <span className="muted">chứng từ gốc không còn lô trả được</span>}
      {suggest && <button type="button" disabled={disabled || busy || !quantity} onClick={pull}>Gợi ý lô</button>}
    </span>
  )
}
