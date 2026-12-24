import type { KeyboardEvent } from 'react'

/** Enter đi tới ô kế tiếp, Shift+Enter lùi lại. Không bắt phím khi đang ghép dấu tiếng Việt, trong ô nhiều dòng, trên nút, hoặc khi có hộp thoại đang mở. */
export const moveStep = (e: { key: string; shiftKey: boolean; ctrlKey?: boolean; altKey?: boolean; metaKey?: boolean; isComposing?: boolean; keyCode?: number }, tag: string, type: string): 1 | -1 | 0 =>
  e.key !== 'Enter' || e.isComposing || e.keyCode === 229 || e.ctrlKey || e.altKey || e.metaKey || !(tag === 'SELECT' || tag === 'INPUT') || ['checkbox', 'radio', 'button', 'submit', 'file'].includes(type) ? 0 : e.shiftKey ? -1 : 1

/** Gắn vào khung biểu mẫu: `<div className="panel" onKeyDown={enterMoves}>`. */
export function enterMoves(e: KeyboardEvent<HTMLElement>) {
  const at = e.target as HTMLInputElement
  const step = e.defaultPrevented ? 0 : moveStep({ key: e.key, shiftKey: e.shiftKey, ctrlKey: e.ctrlKey, altKey: e.altKey, metaKey: e.metaKey, isComposing: e.nativeEvent.isComposing, keyCode: e.nativeEvent.keyCode }, at.tagName, at.type)
  if (!step) return
  const fields = [...e.currentTarget.querySelectorAll<HTMLInputElement>('input, select')].filter(x => !x.disabled && !x.readOnly && x.offsetParent !== null && !['checkbox', 'radio', 'file'].includes(x.type))
  const next = fields[fields.indexOf(at) + step]
  e.preventDefault()
  if (!next || !fields.includes(at)) return
  next.focus(); if (next.tagName === 'INPUT' && next.type !== 'date') next.select()
}
