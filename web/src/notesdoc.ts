const ROMAN: Record<string, number> = { I: 1, V: 5, X: 10, L: 50 }
const roman = (s: string) => [...s].reduce((t, c, i) => t + (ROMAN[c] < (ROMAN[s[i + 1]] ?? 0) ? -ROMAN[c] : ROMAN[c]), 0)

/** Phần của bản thuyết minh mà một mẫu số liệu B09 thuộc về ("B09-DN-V9" → phần V, mục 9); null khi không phải mẫu B09, phần rỗng khi mã không nêu phần. */
function noteTable(code: string): { part: string; no: number } | null {
  if (!/^B09[AB]?-/i.test(code)) return null
  const m = /^B09[AB]?-DNN?(?:KLT)?-([IVXL]+)(\d*)(?:-|$)/i.exec(code)
  return m ? { part: m[1].toUpperCase(), no: Number(m[2] || 0) } : { part: '', no: 0 }
}

type Item<R, N> = { run: R; narrative?: undefined } | { run?: undefined; narrative: N }
export interface PackageDoc<R, N> { statements: R[]; notes: { part: string; items: Item<R, N>[] }[] }

/**
 * Xếp một bộ báo cáo thành một tài liệu (BC06): báo cáo chính theo mã mẫu, rồi bản thuyết minh theo phần I, II…, trong mỗi phần lời và bảng số liệu cùng mục đứng cạnh nhau.
 * Bảng của cả phần đứng đầu phần; mục hoặc bảng không xác định được phần thì nằm cuối, không bị bỏ.
 */
export function arrangePackage<R extends { code: string }, N extends { section: string }>(runs: R[], narratives: N[]): PackageDoc<R, N> {
  const legal = (c: string) => (/^(B0\d|F01)/i.test(c) ? 0 : 1)
  const statements = runs.filter(r => !noteTable(r.code)).sort((a, b) => legal(a.code) - legal(b.code) || a.code.localeCompare(b.code))
  const all: { part: string; no: number; text: 0 | 1; item: Item<R, N> }[] = []
  for (const run of runs) { const t = noteTable(run.code); if (t) all.push({ ...t, text: t.no ? 1 : 0, item: { run } }) }
  for (const narrative of narratives) {
    const m = /^([IVXL]+)(?:\.(\d+))?/.exec(narrative.section)
    all.push({ part: m?.[1] ?? '', no: Number(m?.[2] ?? 0), text: m?.[2] ? 0 : 1, item: { narrative } })
  }
  all.sort((a, b) => (roman(a.part) || 99) - (roman(b.part) || 99) || a.no - b.no || a.text - b.text)
  const notes: PackageDoc<R, N>['notes'] = []
  for (const x of all) { if (notes.at(-1)?.part !== x.part) notes.push({ part: x.part, items: [] }); notes.at(-1)!.items.push(x.item) }
  return { statements, notes }
}
