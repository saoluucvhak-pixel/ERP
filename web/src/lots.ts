/** Nhập lô, số sê-ri trên một dòng phiếu kho dạng chữ: hàm thuần, máy chủ vẫn kiểm mọi điều kiện khi lưu và ghi sổ. */
import { formatDate, formatMoney, parseMoney } from './money.ts'

export interface LotPick { code: string; quantity: string; manufacturedDate?: string | null; expiryDate?: string | null }

/** Ngày gõ dạng 31/12/2027 hoặc 2027-12-31; trả yyyy-mm-dd, sai thì null. */
export function parseDay(text: string): string | null {
  const t = text.trim()
  const vn = /^(\d{1,2})\/(\d{1,2})\/(\d{4})$/.exec(t), iso = /^(\d{4})-(\d{2})-(\d{2})$/.exec(t)
  const [y, m, d] = vn ? [Number(vn[3]), Number(vn[2]), Number(vn[1])] : iso ? [Number(iso[1]), Number(iso[2]), Number(iso[3])] : [0, 0, 0]
  if (!y) return null
  const date = new Date(Date.UTC(y, m - 1, d))
  if (date.getUTCFullYear() !== y || date.getUTCMonth() !== m - 1 || date.getUTCDate() !== d) return null
  return `${y}-${String(m).padStart(2, '0')}-${String(d).padStart(2, '0')}`
}

/**
 * Lô: mỗi lô cách nhau dấu chấm phẩy, trong lô là "mã: số lượng: ngày sản xuất: hạn dùng" (hai ngày có thể bỏ). Số sê-ri: các số cách nhau dấu phẩy, chấm phẩy hoặc xuống dòng.
 * Trống là không ghi lô (phiếu xuất, chuyển kho thì máy chủ tự chọn lô hạn gần nhất).
 */
export function parseLots(text: string, serial: boolean): { lots: LotPick[] } | { error: string } {
  const t = text.trim()
  if (!t) return { lots: [] }
  if (serial) {
    const codes = t.split(/[,;\n]+/).map(x => x.trim()).filter(Boolean)
    const dup = codes.find((c, i) => codes.findIndex(x => x.toUpperCase() === c.toUpperCase()) !== i)
    if (dup) return { error: `Số sê-ri ${dup} ghi hai lần.` }
    return { lots: codes.map(code => ({ code, quantity: '1' })) }
  }
  const lots: LotPick[] = []
  for (const part of t.split(/[;\n]+/).map(x => x.trim()).filter(Boolean)) {
    const [code, qty, made, exp, ...rest] = part.split(':').map(x => x.trim())
    if (!code || rest.length) return { error: `"${part}" chưa đúng dạng mã: số lượng: ngày sản xuất: hạn dùng.` }
    const q = qty ? parseMoney(qty) : null
    if (!q || q.startsWith('-') || q === '0') return { error: `Lô ${code}: số lượng không hợp lệ.` }
    const m = made ? parseDay(made) : null, e = exp ? parseDay(exp) : null
    if (made && !m) return { error: `Lô ${code}: ngày sản xuất "${made}" không hợp lệ.` }
    if (exp && !e) return { error: `Lô ${code}: hạn dùng "${exp}" không hợp lệ.` }
    if (lots.some(l => l.code.toUpperCase() === code.toUpperCase())) return { error: `Lô ${code} ghi hai lần.` }
    lots.push({ code, quantity: q, manufacturedDate: m, expiryDate: e })
  }
  return { lots }
}

/** Ngược lại của <see cref="parseLots"/>: hiện lại lô đã lưu để sửa. */
export function formatLots(lots: LotPick[] | null | undefined, serial: boolean): string {
  if (!lots?.length) return ''
  if (serial) return lots.map(l => l.code).join(', ')
  return lots.map(l => [l.code, formatMoney(l.quantity), ...(l.manufacturedDate || l.expiryDate ? [formatDate(l.manufacturedDate ?? null), formatDate(l.expiryDate ?? null)] : [])].join(': ').replace(/: $/, '')).join('; ')
}

/** Tổng số lượng của các lô, theo chuỗi số như máy chủ trả. */
export const lotTotal = (lots: LotPick[]) => lots.reduce((s, l) => s + Number(l.quantity), 0)
