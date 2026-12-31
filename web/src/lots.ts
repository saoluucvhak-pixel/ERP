/** Nhập lô, số sê-ri trên một dòng phiếu kho dạng chữ: hàm thuần, máy chủ vẫn kiểm mọi điều kiện khi lưu và ghi sổ. */
import { addMoney, formatDate, formatMoney, optionalQuantity, parseMoney, subMoney } from './money.ts'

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

/** Cách theo dõi của vật tư như /items trả: chỉ hai cờ này quyết định có ô lô hay không. */
export interface LotTracking { tracksLot?: boolean; tracksSerial?: boolean }
export const tracksLots = (it: LotTracking | null | undefined): boolean => !!it && (!!it.tracksLot || !!it.tracksSerial)

/**
 * Ô lô trên phiếu do màn khác lập: `receipt` nhập hàng có lô mới (thành phẩm, phế liệu), `issue` xuất kho (lô để trống thì tự chọn lô hạn gần nhất, số sê-ri bắt buộc),
 * `return` trả theo chứng từ gốc (để trống thì máy chủ lấy khi chỉ có một cách hiểu, không thì báo các lô còn trả được).
 */
export type LotUse = 'receipt' | 'issue' | 'return'

export function lotPlaceholder(serial: boolean, use: LotUse): string {
  if (serial) return 'S001, S002'
  if (use === 'receipt') return 'L01: 60: 01/01/2026: 31/12/2027'
  return use === 'issue' ? 'trống là tự chọn lô hạn gần nhất' : 'trống là lấy theo chứng từ gốc'
}

/**
 * Đọc ô lô của một dòng: vật tư không theo dõi lô, số sê-ri thì null (không gửi gì, vật tư thường không đổi). Gõ sai thì báo lỗi kèm tên dòng, không coi như để trống.
 * Đã ghi lô thì tổng phải bằng số lượng dòng (khi biết); số sê-ri khi xuất, lô khi nhập là bắt buộc. Máy chủ vẫn kiểm lại mọi điều kiện.
 */
export function lineLots(text: string, item: LotTracking | null | undefined, quantity: string | null, use: LotUse, label: string): LotPick[] | null {
  if (!tracksLots(item)) return null
  const serial = !!item!.tracksSerial
  const r = parseLots(text, serial)
  if ('error' in r) throw new Error(`${label}: ${r.error}`)
  if (r.lots.length === 0) {
    if (use === 'receipt') throw new Error(`${label}: ghi ${serial ? 'số sê-ri' : 'mã lô (kèm ngày sản xuất, hạn dùng nếu có)'} của hàng nhập.`)
    if (use === 'issue' && serial) throw new Error(`${label}: ghi số sê-ri của hàng xuất.`)
    return null
  }
  if (quantity != null) {
    const total = addMoney(r.lots.map(l => l.quantity))
    if (subMoney(total, quantity) !== '0') throw new Error(`${label}: tổng theo ${serial ? 'số sê-ri' : 'lô'} là ${formatMoney(total)}, khác số lượng ${formatMoney(quantity)}.`)
  }
  return r.lots
}

/** Các lô còn lấy được (máy chủ trả) dạng chữ để hiện cạnh ô: "A01 (5), B02 (3)"; số sê-ri chỉ hiện số. */
export const lotOptionsText = (options: LotPick[], serial: boolean): string =>
  options.map(o => (serial ? o.code : `${o.code} (${formatMoney(o.quantity)})`)).join(', ')

/** Điền ô lô từ các lô còn lấy được, lần lượt theo thứ tự máy chủ trả cho đến đủ số lượng (trống số lượng là lấy hết). Không đủ thì lấy hết phần có, máy chủ sẽ báo thiếu. */
export function fillLots(options: LotPick[], quantity: string | null, serial: boolean): string {
  const picked: LotPick[] = []
  let left = quantity
  for (const o of options) {
    if (left != null && (left === '0' || left.startsWith('-'))) break
    const take = left == null || subMoney(o.quantity, left).startsWith('-') ? o.quantity : left
    picked.push({ code: o.code, quantity: take })
    if (left != null) left = subMoney(left, take)
  }
  return formatLots(picked, serial)
}

/** Số lượng đang gõ ở ô bên cạnh, chỉ để điền, gợi ý lô: trống, 0 hay gõ sai thì chưa có số (lúc lập phiếu, `optionalQuantity` mới báo lỗi rõ cho người dùng). */
export function typedQuantity(text: string): string | null {
  try { return optionalQuantity(text) } catch { return null }
}
