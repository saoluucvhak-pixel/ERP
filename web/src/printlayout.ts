/** Cách trình bày bản in: chọn chiều giấy, cỡ chữ và tách nhóm cột. Hàm thuần, không đụng trình duyệt. */
export interface PrintSigner { title: string; note: string }
export interface PrintLayout { paper: 'A4' | 'A5' | 'A3'; orientation: 'auto' | 'portrait' | 'landscape'; /** pt, chuỗi thập phân như mọi số khác của máy chủ. */ fontSize: string; color: 'mono' | 'brand'; showAddress: boolean; showTaxCode: boolean
  signers: PrintSigner[] | null; footer: string; copies: number; /** Tệp logo trong thư viện của công ty. */ logoId: string | null }
export const STANDARD: PrintLayout = { paper: 'A4', orientation: 'auto', fontSize: '10.5', color: 'mono', showAddress: true, showTaxCode: true, signers: null, footer: '', copies: 1, logoId: null }

export interface SheetColumn { header: string; numeric?: boolean }
export interface TablePlan { orientation: 'portrait' | 'landscape'; fontSize: number; /** Chỉ số cột của từng phần; các cột khóa được lặp ở mọi phần. */ parts: number[][] }

/** Chữ nội dung không nhỏ hơn mức này; hết chỗ thì tách cột chứ không thu nhỏ tiếp. */
export const MIN_FONT = 9
const PAPER = { A5: [148, 210], A4: [210, 297], A3: [297, 420] } as const
const MARGIN = 24, CELL = 3.6   // lề hai bên; đệm và viền một ô (mm)
/** Bề rộng dùng được của trang (mm). */
export const usableWidth = (paper: PrintLayout['paper'], o: 'portrait' | 'landscape') => PAPER[paper][o === 'portrait' ? 0 : 1] - MARGIN
export const pageName = (paper: PrintLayout['paper'], o: 'portrait' | 'landscape') => `${paper.toLowerCase()}-${o}`

const PT = 0.3528, LONG = 28
/** Bề rộng chữ tính theo em của Times New Roman, lấy dư một chút: chữ số và chữ thường 0,5; chữ hoa, m, w 0,74; dấu chấm, phẩy 0,26. */
const em = (s: string) => [...s].reduce((n, c) => n + (/[.,:;'|il]/.test(c) ? 0.28 : /[mw]/.test(c) || (c !== c.toLowerCase()) ? 0.74 : 0.5), 0)
const words = (s: string) => s.split(/\s+/)
const widest = (s: string) => Math.max(0, ...words(s).map(w => (w.length > LONG ? LONG * 0.5 : em(w))))
export const hasLongWord = (s: string) => words(s).some(w => w.length > LONG)
/** Bề rộng tối thiểu (em) để cột đọc được: số không bao giờ bị ngắt; chữ được xuống dòng giữa các từ. */
function minWidth(c: SheetColumn, cells: (string | null | undefined)[]) {
  const values = cells.map(v => v ?? '')
  let full = 0, word = widest(c.header) * 1.05   // tiêu đề và dòng cộng in đậm
  for (const v of values) { const w = em(v); if (w > full) full = w; if (!c.numeric) word = Math.max(word, widest(v) * 1.05) }
  return c.numeric ? Math.max(full * 1.04, word) : Math.max(word, Math.min(full, 9))
}

/**
 * Ưu tiên khổ dọc, rồi khổ ngang, rồi giảm cỡ chữ đến MIN_FONT; vẫn không đủ thì tách nhóm cột và lặp cột khóa. Chiều giấy đã ấn định trong mẫu thì giữ.
 * `rows` là chữ sẽ in (số đã định dạng). Cột khóa: các cột chữ liền nhau ở đầu bảng, tối đa hai.
 * `breakAt`: cột nên mở đầu phần thứ hai khi phải tách, để nhóm số cần đọc cùng nhau không bị cắt đôi; chỉ dùng khi hai phần đều đủ chỗ.
 */
export function planTable(columns: SheetColumn[], rows: (string | null | undefined)[][], layout: PrintLayout = STANDARD, breakAt?: number): TablePlan {
  const need = columns.map((c, i) => minWidth(c, rows.map(r => r[i])))
  const mm = (i: number, font: number) => need[i] * font * PT + CELL
  const total = (ids: number[], font: number) => ids.reduce((s, i) => s + mm(i, font), 0)
  const all = columns.map((_, i) => i), full = Number(layout.fontSize), small = Math.min(MIN_FONT, full)
  const ways: ('portrait' | 'landscape')[] = layout.orientation === 'auto' ? ['portrait', 'landscape'] : [layout.orientation]
  for (const font of [full, small]) for (const o of ways) if (total(all, font) <= usableWidth(layout.paper, o)) return { orientation: o, fontSize: font, parts: [all] }

  const orientation = ways[ways.length - 1], room = usableWidth(layout.paper, orientation)
  const lead = columns.findIndex(c => c.numeric), keys = all.slice(0, Math.max(1, Math.min(2, lead < 0 ? 1 : lead)))
  while (keys.length > 1 && total(keys, small) > room / 2) keys.pop()
  if (breakAt && breakAt > keys.length) {
    const halves = [all.slice(0, breakAt), [...keys, ...all.slice(breakAt)]]
    if (halves.every(p => total(p, small) <= room)) return { orientation, fontSize: small, parts: halves }
  }
  const parts: number[][] = []
  let part = [...keys]
  for (const i of all.slice(keys.length)) {
    if (part.length > keys.length && total([...part, i], small) > room) { parts.push(part); part = [...keys] }
    part.push(i)
  }
  parts.push(part)
  return { orientation, fontSize: small, parts }
}

/** Chữ đọc sau số tiền bằng chữ. Đồng Việt Nam đọc "đồng"; tiền khác đọc theo tên trong danh mục tiền tệ. */
export const moneyUnit = (code: string, name: string | null | undefined) => (code === 'VND' ? 'đồng' : name?.trim() || code)
/** Chuỗi an toàn để đặt trong content của CSS (dòng nhắc tên chứng từ ở lề trang). */
export const cssText = (s: string) => `"${s.replace(/["\\<>\r\n]/g, ' ').slice(0, 120)}"`
