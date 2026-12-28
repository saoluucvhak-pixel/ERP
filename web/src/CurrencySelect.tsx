const CODES = ['USD', 'EUR', 'CNY', 'JPY']

/** Chọn loại tiền: trống là đồng tiền hạch toán. `blank` đổi chữ của lựa chọn trống khi trống có nghĩa khác, khi đó VND là một lựa chọn riêng. */
export function CurrencySelect({ value, onChange, blank, disabled, label = 'Loại tiền' }: { value: string; onChange: (code: string) => void; blank?: string; disabled?: boolean; label?: string }) {
  return <select aria-label={label} value={value} disabled={disabled} onChange={e => onChange(e.target.value)}>
    <option value="">{blank ?? 'VND'}</option>{(blank ? ['VND', ...CODES] : CODES).map(c => <option key={c}>{c}</option>)}</select>
}
