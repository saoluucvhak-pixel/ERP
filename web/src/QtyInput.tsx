import { useId, useRef, useState, type ComponentProps } from 'react'
import { ambiguousChoices, AMBIGUOUS_MARK, formatMoney, qtyOnBlur, typedText } from './money'

type Props = Omit<ComponentProps<'input'>, 'value' | 'onChange'> & { /** false: ô đang mang số tiền VND, dấu chấm nhóm ba luôn là ngăn nghìn nên không hỏi. */ ask?: boolean; value: string; onChange: (e: { target: { value: string } }) => void }

/**
 * Ô số lượng / tỷ giá cho phép từ ba chữ số thập phân: người dùng tự gõ hoặc dán "1.500" thì có hai cách hiểu, phải chọn rõ trước khi lưu.
 * Trong lúc chưa chọn, giá trị đưa lên màn mang dấu đánh dấu nên mọi hàm đọc số đều từ chối (nút Lưu và Ctrl+S báo ô không hợp lệ, không lưu nhầm 1.000 lần).
 * Rời ô thì tách nhóm nghìn như ô tiền; sửa tiếp số đã tách nhóm không bị hỏi lại.
 * Số do phần mềm tự điền (đã định dạng) không đi qua đường này nên không bị hỏi lại.
 */
export function QtyInput({ value, onChange, onBlur, ask = true, ...rest }: Props) {
  const id = useId()
  const [left, setLeft] = useState(false)
  const typed = useRef(false)
  const pending = value.endsWith(AMBIGUOUS_MARK), shown = pending ? value.slice(0, -AMBIGUOUS_MARK.length) : value
  const choices = pending ? ambiguousChoices(shown) : null
  return <>
    <input inputMode="decimal" {...rest} value={shown} aria-invalid={pending || undefined} aria-describedby={pending && left ? id : undefined}
      onChange={e => { setLeft(false); typed.current = true; const t = typedText(value, e.target, e.nativeEvent); onChange({ target: { value: ask && ambiguousChoices(t) ? t + AMBIGUOUS_MARK : t } }) }}
      onBlur={e => { setLeft(true); const grouped = qtyOnBlur(value); if (typed.current && grouped !== value) onChange({ target: { value: grouped } }); typed.current = false; onBlur?.(e) }} />
    {choices && left && <span id={id} role="alert" className="ambiguous">“{shown}” là số nào?
      {choices.map(c => <button key={c.value} type="button" onClick={() => onChange({ target: { value: formatMoney(c.value) } })}>{c.label}</button>)}</span>}
  </>
}
