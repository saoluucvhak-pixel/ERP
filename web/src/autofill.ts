/** Ghi nhớ giá trị do nguồn điền (`auto`) để phân biệt với phần người dùng tự nhập: đổi hoặc bỏ nguồn chỉ đụng tới phần tự điền. */
type Draft<K extends string> = Record<K, string> & { auto?: Partial<Record<K, string>> }
type Keys<L> = L extends { auto?: Partial<Record<infer K, string>> } ? K & string : never

/** Ô còn trống hoặc vẫn mang giá trị nguồn trước đã điền. */
const isAuto = <K extends string>(l: Draft<K>, k: K) => l[k].trim() === '' || (l.auto?.[k] != null && l[k] === l.auto[k])

/** Điền các trường từ nguồn; ô người dùng đã tự nhập được giữ. */
export function fill<L extends { auto?: object }>(line: L, values: Partial<Record<Keys<L>, string>>): L {
  const l = line as unknown as Draft<string>, out: Draft<string> = { ...l, auto: { ...l.auto } } as Draft<string>
  for (const [k, v] of Object.entries(values) as [string, string][]) { if (isAuto(l, k)) (out as Record<string, unknown>)[k] = v; out.auto![k] = v }
  return out as unknown as L
}
/** Bỏ nguồn: xóa đúng phần nguồn đã điền. */
export function unfill<L extends { auto?: object }>(line: L): L {
  const l = line as unknown as Draft<string>, out = { ...l, auto: undefined } as unknown as Record<string, unknown>
  for (const k of Object.keys(l.auto ?? {})) if (isAuto(l, k)) out[k] = ''
  return out as unknown as L
}
