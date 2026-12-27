/** Khai báo và phép tính của các mẫu chứng từ ghi nhận số liệu. Khai báo lấy từ máy chủ (forms.json); phép tính phải ra cùng số với FormCalculator.cs, hai bên chạy chung bộ ca thử tests/form-cases.json. */
export type FieldType = 'text' | 'note' | 'date' | 'choice' | 'money' | 'price' | 'quantity' | 'rate' | 'employee' | 'item' | 'asset' | 'cashAccount' | 'currency'
export interface FormField { key: string; label: string; type: FieldType; required?: boolean; computed?: boolean; server?: boolean; notNegative?: boolean; signed?: boolean; unique?: boolean; source?: boolean
  hint?: string; initial?: string; aliases?: string[]; options?: Record<string, string> }
export interface FormFormula { set: string; sum?: string[]; product?: string[]; divide?: string; carry?: string; when?: string; unless?: string; keep?: boolean }
export interface FormDefinition { no: string; key: string; name: string; area: string; read: string; write: string; header: FormField[]; lines: FormField[]; formulas: FormFormula[]; sensitive?: boolean; sheet?: boolean
  period?: 'Month' | 'Quarter' | 'Range'; department?: boolean; departmentLabel?: string; departmentRequired?: boolean; voucher?: boolean; voucherLabel?: string; partner?: string; partnerRequired?: boolean; source?: boolean; from?: string; note?: string; total?: string }
/** Số ghi dạng thập phân chuẩn ("1234.5"), trống là null. */
export type Row = Record<string, string | null | undefined>

export const isNumber = (f: FormField) => f.type === 'money' || f.type === 'price' || f.type === 'quantity' || f.type === 'rate'

/** Số thập phân đúng tuyệt đối: tử nguyên trên 10^scale. */
interface Dec { n: bigint; scale: number }
const read = (text: string): Dec => { const [i, f = ''] = text.replace('-', '').split('.'), n = BigInt(i + f); return { n: text.startsWith('-') ? -n : n, scale: f.length } }
const plus = (a: Dec, b: Dec): Dec => { const scale = Math.max(a.scale, b.scale), up = (d: Dec) => d.n * 10n ** BigInt(scale - d.scale); return { n: up(a) + up(b), scale } }
/** top / low làm tròn ở `scale` chữ số lẻ, nửa thì ra xa số 0. */
function rounded(top: Dec, low: Dec, scale: number): string {
  let a = top.n * 10n ** BigInt(low.scale + scale), b = low.n * 10n ** BigInt(top.scale)
  if (b < 0n) { a = -a; b = -b }
  const q = ((a < 0n ? -a : a) * 2n + b) / (b * 2n), s = q.toString().padStart(scale + 1, '0')
  const text = scale ? `${s.slice(0, -scale)}.${s.slice(-scale)}`.replace(/\.?0+$/, '') : s
  return a < 0n && q !== 0n ? `-${text}` : text
}
const ONE: Dec = { n: 1n, scale: 0 }

export function totalOf(lines: Row[], key: string): string | null {
  const have = lines.flatMap(l => (l[key] ? [read(l[key])] : []))
  return have.length ? rounded(have.reduce(plus), ONE, 4) : null
}

/** Tính các ô có công thức trên bản chép, không sửa dữ liệu đưa vào. `mark` báo ô vừa được tính thay số gõ tay. */
export function runForm(form: Pick<FormDefinition, 'header' | 'lines' | 'formulas'>, header: Row, lines: Row[], decimals: number, mark?: (set: string, line: number) => void): { header: Row; lines: Row[] } {
  const head: Row = { ...header }, rows = lines.map(l => ({ ...l }))
  const fieldOf = (set: string) => (set[0] === '@' ? form.header.find(f => f.key === set.slice(1)) : form.lines.find(f => f.key === set)), scaleOf = (set: string) => (fieldOf(set)?.type === 'money' ? decimals : 4)
  const apply = (f: FormFormula, line: Row, above: Row | null, at: number) => {
    if ((f.when && !head[f.when]) || (f.unless && head[f.unless])) return
    const row = f.set[0] === '@' ? head : line, key = f.set.replace('@', '')
    if (f.keep && row[key]) return
    const term = (t: string): Dec | null => {
      const name = t.replace(/[%!]$/, ''), v = name[0] === '@' ? head[name.slice(1)] : name[0] === '#' ? totalOf(rows, name.slice(1)) : line[name]
      if (!v) return null
      const d = read(v)
      return t.endsWith('%') ? { n: d.n, scale: d.scale + 2 } : d
    }
    if (f.carry) { if (above) { row[key] = above[f.carry] || null; mark?.(f.set, at) } return }   // dòng đầu do người lập nhập
    if (f.product) {
      const values = f.product.map(term), low = f.divide ? term(f.divide) : ONE
      if (values.some(v => v === null) || !low || low.n === 0n) { if (fieldOf(f.set)?.computed) row[key] = null; return }
      row[key] = rounded(values.reduce<Dec>((a, v) => ({ n: a.n * v!.n, scale: a.scale + v!.scale }), ONE), low, scaleOf(f.set)); mark?.(f.set, at)
      return
    }
    const terms = (f.sum ?? []).map(t => ({ minus: t[0] === '-', needed: t.endsWith('!'), v: term(t.replace(/^-/, '')) }))
    row[key] = terms.some(t => t.needed && !t.v) || terms.every(t => !t.v) ? null
      : rounded(terms.reduce<Dec>((a, t) => (t.v ? plus(a, t.minus ? { ...t.v, n: -t.v.n } : t.v) : a), { n: 0n, scale: 0 }), ONE, scaleOf(f.set))
  }
  rows.forEach((l, i) => form.formulas.filter(f => f.set[0] !== '@').forEach(f => apply(f, l, i ? rows[i - 1] : null, i)))
  form.formulas.filter(f => f.set[0] === '@').forEach(f => apply(f, {}, null, -1))
  return { header: head, lines: rows }
}

/** Ô gõ tay được giữ (`keep`) mà đang đúng bằng số tính ra thì bỏ đi khi mở lại bản nháp, để sửa số lượng thì ô đó tính lại. */
export function releaseKept(form: FormDefinition, header: Row, lines: Row[], decimals: number): Row[] {
  const kept = form.formulas.filter(f => f.keep).map(f => f.set)
  if (!kept.length) return lines
  const bare = lines.map(l => ({ ...l, ...Object.fromEntries(kept.map(k => [k, null])) })), auto = runForm(form, header, bare, decimals).lines
  return lines.map((l, i) => ({ ...l, ...Object.fromEntries(kept.filter(k => auto[i][k] === l[k]).map(k => [k, null])) }))
}
