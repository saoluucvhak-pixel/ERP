import { useEffect, useId, useRef, useState, type KeyboardEvent } from 'react'
import { createPortal } from 'react-dom'
import { itemLabel, openRows, settled, startRow, step, type SearchItem } from './itemsearch'
import { isSaveKey } from './shortcuts'

const EMPTY: SearchItem = { id: '', code: '', name: '' }
interface Place { left: number; width: number; top?: number; bottom?: number; height: number }

/**
 * Ô chọn có tìm, dùng cho vật tư, tài khoản, đối tượng: gõ mã hoặc tên không dấu để tìm. Mũi tên chọn dòng, Enter hoặc Tab nhận dòng đang sáng, Esc bỏ phần đang gõ.
 * Rời ô khi chữ gõ chưa khớp đúng một mục thì ô về trống chứ không giữ lại mục cũ, để không lưu nhầm mục người dùng đã định đổi.
 * Danh sách đưa vào phải lọc sẵn mục ngừng dùng bằng `choices`.
 */
export function ItemSelect<T extends SearchItem>({ items, value, onChange, ariaLabel, empty = '— chọn —', disabled, title, width }:
  { items: T[]; value: string; onChange: (id: string) => void; ariaLabel?: string; empty?: string; disabled?: boolean; title?: string; width?: number }) {
  const id = useId(), box = useRef<HTMLInputElement>(null)
  const [text, showText] = useState<string | null>(null)   // null: chưa gõ gì, ô hiện mục đang chọn
  // Enter nhận dòng rồi chuyển ô ngay trong cùng một lần bấm: lúc rời ô, chữ trên màn chưa kịp cập nhật nên phải đọc bản này.
  const typing = useRef<string | null>(null)
  const setText = (t: string | null) => { typing.current = t; showText(t) }
  const [place, setPlace] = useState<Place | null>(null)   // null: danh sách đang đóng
  const [at, setAt] = useState(0)
  const [ask, setAsk] = useState(false)
  const selected = items.find(i => i.id === value), label = selected ? itemLabel(selected).trim() : ''   // danh sách dạng cây thụt đầu dòng, trong ô thì không
  const found = openRows<SearchItem>(items, text ?? '', value), rows = text?.trim() ? found.hits : [EMPTY, ...found.hits]

  const locate = () => {
    const r = box.current?.getBoundingClientRect()
    if (!r) return
    const below = window.innerHeight - r.bottom - 8, above = r.top - 8, up = below < 220 && above > below
    setPlace({ left: Math.max(4, Math.min(r.left, window.innerWidth - Math.max(r.width, 320) - 4)), width: Math.max(r.width, 320), height: Math.min(320, up ? above : below), ...(up ? { bottom: window.innerHeight - r.top + 2 } : { top: r.bottom + 2 }) })
  }
  const show = () => { if (disabled || place) return; setAt(startRow(rows, value)); locate() }
  const shut = () => { setText(null); setPlace(null); setAsk(false) }
  const take = (next: string) => { shut(); if (next !== value) onChange(next) }
  const shown = !!place
  useEffect(() => {
    if (!shown) return
    window.addEventListener('scroll', locate, true); window.addEventListener('resize', locate)
    return () => { window.removeEventListener('scroll', locate, true); window.removeEventListener('resize', locate) }
  }, [shown])

  const onKeyDown = (e: KeyboardEvent<HTMLInputElement>) => {
    if (e.nativeEvent.isComposing) return
    if (isSaveKey(e)) {
      if (text === null) { setPlace(null); return }
      const one = text.trim() ? settled(items, text) : EMPTY
      if (one) take(one.id)
      else { e.preventDefault(); e.stopPropagation(); setAsk(true); locate() }   // chưa rõ mục nào thì chưa lưu
    } else if (['ArrowDown', 'ArrowUp', 'PageDown', 'PageUp'].includes(e.key)) {
      e.preventDefault()
      if (!place) show(); else setAt(step(e.key, at, rows.length))
    } else if (e.key === 'Escape' && (place || text !== null)) { e.preventDefault(); e.stopPropagation(); shut() }
    else if ((e.key === 'Enter' || e.key === 'Tab') && place) {
      if (rows[at]) take(rows[at].id)
      else if (text === null) shut()   // chưa gõ, chưa chọn dòng: giữ nguyên mục đang chọn
      else if (e.key === 'Enter') e.preventDefault()   // không có mục nào khớp: ở lại ô để sửa chữ gõ
    }
  }
  return <>
    <input ref={box} type="text" role="combobox" className="item-select" style={width ? { width } : undefined} autoComplete="off" spellCheck={false} disabled={disabled} title={title ?? (label || undefined)} placeholder={empty} data-value={value}
      aria-label={ariaLabel} aria-autocomplete="list" aria-expanded={shown} aria-controls={shown ? id : undefined} aria-activedescendant={shown && rows[at] ? `${id}-${at}` : undefined}
      value={text ?? label} onFocus={e => e.target.select()} onClick={show} onKeyDown={onKeyDown}
      onChange={e => { setText(e.target.value); setAt(0); setAsk(false); locate() }}
      onBlur={() => { if (typing.current !== null) take(settled(items, typing.current)?.id ?? ''); else setPlace(null) }} />
    {place && createPortal(<ul id={id} role="listbox" className="item-list" aria-label={ariaLabel ?? 'Danh sách'} style={{ left: place.left, width: place.width, top: place.top, bottom: place.bottom, maxHeight: place.height }} onMouseDown={e => e.preventDefault()}>
      {ask && <li role="presentation" className="note danger">Chọn một dòng trong danh sách rồi lưu lại.</li>}
      {rows.map((r, i) => <li key={r.id || 'empty'} id={`${id}-${i}`} role="option" aria-selected={r.id === value} data-value={r.id} className={i === at ? 'at' : undefined} ref={i === at ? el => el?.scrollIntoView({ block: 'nearest' }) : undefined}
        onClick={() => take(r.id)}>{r === EMPTY ? empty : itemLabel(r)}</li>)}
      {rows.length === 0 && <li role="presentation" className="note">Không có mục nào khớp “{text?.trim()}”.</li>}
      {found.more > 0 && <li role="presentation" className="note">Còn {found.more} mục, gõ thêm để thu hẹp.</li>}
    </ul>, document.body)}
  </>
}
