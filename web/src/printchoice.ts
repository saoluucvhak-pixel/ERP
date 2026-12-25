import type { PrintLayout } from './printlayout.ts'

/** Phần từng người tự chọn khi in; null là theo mẫu công ty. */
export type PrintChoice = { [K in 'paper' | 'orientation' | 'fontSize' | 'color' | 'copies']: PrintLayout[K] | null }
export const FONT_SIZES = ['9', '9.5', '10', '10.5', '11', '11.5', '12']

const NONE: PrintChoice = { paper: null, orientation: null, fontSize: null, color: null, copies: null }
/** Bản ghi của máy chủ đủ năm ô. Cỡ chữ về dạng gọn ("11.0" thành "11") để khớp với danh sách chọn. */
export const choiceOf = (c: Partial<PrintChoice>): PrintChoice => ({ ...NONE, ...c, fontSize: c.fontSize ? String(Number(c.fontSize)) : null })
/** Cách in thật: ô nào người dùng không chọn thì theo công ty. */
export const mergeChoice = (company: PrintLayout, c: PrintChoice): PrintLayout => ({ ...company, ...Object.fromEntries(Object.entries(c).filter(([, v]) => v !== null)) })
