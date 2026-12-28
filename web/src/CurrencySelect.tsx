import { useCurrencies } from './currencies'

/**
 * Chọn loại tiền: trống là đồng tiền hạch toán. `blank` đổi chữ của lựa chọn trống khi trống có nghĩa khác, khi đó VND là một lựa chọn riêng.
 * Danh sách lấy từ danh mục loại tiền của phần mềm (`useCurrencies`), không viết cứng; mã đang chọn mà không còn trong danh sách vẫn hiện.
 */
export function CurrencySelect({ value, onChange, blank, disabled, label = 'Loại tiền' }: { value: string; onChange: (code: string) => void; blank?: string; disabled?: boolean; label?: string }) {
  const foreign = useCurrencies().map(c => c.code).filter(c => c !== 'VND')
  const codes = [...(blank ? ['VND'] : []), ...foreign, ...(value && value !== 'VND' && !foreign.includes(value) ? [value] : [])]
  return <select aria-label={label} value={value} disabled={disabled} onChange={e => onChange(e.target.value)}>
    <option value="">{blank ?? 'VND'}</option>{codes.map(c => <option key={c}>{c}</option>)}</select>
}
