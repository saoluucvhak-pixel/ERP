import { fold } from './filter.ts'

/** Một đoạn chữ để hiện; `hit` là đoạn khớp chữ đã gõ (tô đậm). */
export interface Mark { text: string; hit: boolean }

/**
 * Tách `text` thành các đoạn để tô đậm phần khớp với từ đã gõ, so không phân biệt hoa thường và dấu ("dam" tô "Dăm").
 * Mỗi chữ của bản gốc ứng với một chữ không dấu, nên đoạn tô giữ đúng chữ có dấu của bản gốc. Từ một chữ không tô (sẽ tô khắp nơi).
 */
export function marks(text: string, query: string): Mark[] {
  const words = [...new Set(fold(query).split(/[^\p{L}\p{N}]+/u).filter(w => w.length > 1))]
  if (!words.length || !text) return text ? [{ text, hit: false }] : []
  const chars = [...text], folded = chars.map(c => { const f = fold(c); return f.length === 1 ? f : c.toLowerCase() }).join('')
  const on = new Array<boolean>(chars.length).fill(false)
  for (const w of words) for (let at = folded.indexOf(w); at >= 0; at = folded.indexOf(w, at + 1)) for (let k = at; k < at + w.length; k++) on[k] = true
  const out: Mark[] = []
  chars.forEach((c, i) => { const last = out.at(-1); if (last && last.hit === on[i]) last.text += c; else out.push({ text: c, hit: on[i] }) })
  return out
}
