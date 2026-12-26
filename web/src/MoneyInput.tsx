import { useRef, type ComponentProps } from 'react'
import { moneyOnBlur, typedText } from './money'
import { QtyInput } from './QtyInput'

type Props = Omit<ComponentProps<'input'>, 'value' | 'onChange'> & { value: string; onChange: (e: { target: { value: string } }) => void; /** Ô tăng, giảm: nhận số có dấu trừ đứng đầu. */ signed?: boolean }

/** Ô số tiền: giữ nguyên chữ trong lúc gõ, rời ô mới tách nhóm nghìn nếu là số hợp lệ. Số chưa ai sửa thì để yên, để form không bị coi là đang nhập dở. */
export function MoneyInput({ value, onChange, onBlur, signed = false, className = 'num', ...rest }: Props) {
  const typed = useRef(false)
  return <input inputMode="decimal" className={className} {...rest} value={value} onChange={e => { typed.current = true; onChange({ target: { value: typedText(value, e.target, e.nativeEvent) } }) }}
    onBlur={e => { const shown = moneyOnBlur(value, signed); if (typed.current && shown !== value) onChange({ target: { value: shown } }); typed.current = false; onBlur?.(e) }} />
}

/** Ô đơn giá: giá tiền đồng tách nhóm nghìn như ô tiền; giá ngoại tệ có thể có ba chữ số lẻ nên "1.500" phải hỏi lại như ô số lượng. */
export const PriceInput = ({ currency, ...rest }: Omit<Props, 'signed'> & { currency?: string | null }) => currency ? <QtyInput className="num" {...rest} ask /> : <MoneyInput {...rest} />
