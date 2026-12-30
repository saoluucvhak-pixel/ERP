import { ItemSelect } from './ItemSelect'
import type { SalesContractRef } from './salescontracts'

/** Chọn hợp đồng bán nhận chi phí trực tiếp của dòng (không bắt buộc). Hợp đồng đang giữ vẫn hiện dù không còn trong danh sách. */
export function SalesContractSelect({ contracts, value, onChange, disabled }: { contracts: SalesContractRef[]; value: string; onChange: (id: string) => void; disabled?: boolean }) {
  const items = contracts.map(c => ({ id: c.id, code: c.code, name: c.status === 'Completed' ? `${c.name} (đã thanh lý)` : c.name }))
  const held = value && !items.some(i => i.id === value) ? [{ id: value, code: '', name: 'Hợp đồng không còn trong danh sách' }] : []
  return <ItemSelect items={[...held, ...items]} value={value} onChange={onChange} ariaLabel="Hợp đồng bán" disabled={disabled} empty="— không gắn —" />
}
