import { ItemSelect } from './ItemSelect'
import { centerChoices, type CostCenter } from './taxbudget'

/** Chọn bộ phận (không bắt buộc): gõ mã hoặc tên để tìm; bộ phận đang giữ vẫn hiện dù đã ngừng dùng. */
export function CostCenterSelect({ centers, value, onChange, ariaLabel = 'Bộ phận', disabled, empty = '— không gắn —' }: { centers: CostCenter[]; value: string; onChange: (id: string) => void; ariaLabel?: string; disabled?: boolean; empty?: string }) {
  return <ItemSelect items={centerChoices(centers, value)} value={value} onChange={onChange} ariaLabel={ariaLabel} disabled={disabled} empty={empty} />
}
