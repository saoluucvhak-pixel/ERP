import { test } from 'node:test'
import assert from 'node:assert/strict'
import { readdirSync, readFileSync } from 'node:fs'
import { parseSync } from 'vite'

const files = readdirSync(new URL('.', import.meta.url)).filter(f => f.endsWith('.tsx'))
const source = (f: string) => readFileSync(new URL(f, import.meta.url), 'utf8')

// cây cú pháp đọc theo tên trường, không cần kiểu đầy đủ
type Node = Record<string, any>
const isElement = (n: Node, name?: string) => n.type === 'JSXElement' && (!name || n.openingElement.name.name === name)
const attribute = (n: Node, name: string): string => { const a = n.openingElement.attributes.find((x: Node) => x.name?.name === name); return typeof a?.value?.value === 'string' ? a.value.value : JSON.stringify(a?.value ?? '') }
function visit(n: unknown, parents: Node[], see: (n: Node, parents: Node[]) => void) {
  if (Array.isArray(n)) { for (const x of n) visit(x, parents, see); return }
  if (!n || typeof n !== 'object') return
  const node = n as Node
  if (typeof node.type === 'string') see(node, parents)
  const next = isElement(node) ? [...parents, node] : parents
  for (const [k, v] of Object.entries(node)) if (k !== 'type') visit(v, next, see)
}

test('bảng từ 6 cột phải nằm trong vùng cuộn để hàng tiêu đề bám dính', () => {
  const bad: string[] = []
  for (const f of files) {
    const code = source(f)
    visit(parseSync(f, code).program, [], (table, parents) => {
      if (!isElement(table, 'table') || !/\bgrid\b/.test(attribute(table, 'className'))) return
      let columns = 0, heads = 0
      visit(table.children, [], (n, up) => {
        if (isElement(n, 'thead')) heads++
        if (isElement(n, 'th') && heads === 1 && up.some(p => isElement(p, 'thead'))) columns += Number(/\d+/.exec(attribute(n, 'colSpan'))?.[0] ?? 1)
      })
      if (columns >= 6 && !parents.some(p => /\bscroll\b/.test(attribute(p, 'className')))) bad.push(`${f}:${code.slice(0, table.start).split('\n').length} (${columns} cột)`)
    })
  }
  assert.deepEqual(bad, [])
})

test('không dùng hộp confirm / prompt của trình duyệt', () => {
  const bad = files.filter(f => /window\.(confirm|prompt)\(|(?<![.\w])prompt\(/.test(source(f)))
  assert.deepEqual(bad, [])
})

const fields = (name: string, bad: (n: Node, code: string) => boolean) => files.flatMap(f => {
  const code = source(f), found: string[] = []
  visit(parseSync(f, code).program, [], n => { if (isElement(n, name) && bad(n, code)) found.push(`${f}:${code.slice(0, n.start).split('\n').length}`) })
  return found
})

test('ô số tiền dùng MoneyInput, ô số lượng và tỷ lệ dùng QtyInput, ô số nguyên khai inputMode numeric', () => {
  const own = /^(MoneyInput|QtyInput)\.tsx/, notMoney = /^PrintTemplates\.tsx/   // cỡ chữ in, không phải số liệu kế toán
  assert.deepEqual(fields('input', n => attribute(n, 'inputMode') === 'decimal' || /\bnum\b/.test(attribute(n, 'className')) && !/numeric/.test(attribute(n, 'inputMode'))).filter(x => !own.test(x) && !notMoney.test(x)), [])
})

test('ô nhập không lặng lẽ xóa ký tự người dùng gõ', () => {
  assert.deepEqual(files.filter(f => /e\.target\.value\.replace\(\/(\\D|\[\^0-9)/.test(source(f))), [])
})

test('chọn vật tư dùng ItemSelect để tìm được theo mã và tên', () => {
  assert.deepEqual(fields('select', (n, code) => /\b(items|fgItems|rawItems)\b[^{}]*\.map\(|choices\(items/.test(code.slice(n.start, n.end))), [])
})

test('chọn tài khoản, đối tượng dùng AccountSelect, PartnerSelect để tìm được theo mã và tên', () => {
  const own = /^Procurement\.tsx/   // nhà cung cấp chưa duyệt vẫn hiện nhưng không chọn được, kèm lý do
  assert.deepEqual(fields('select', (n, code) => /\b(accounts|partners|suppliers|customers|employees)\b[^{}]*\.map\(/.test(code.slice(n.start, n.end))).filter(x => !own.test(x)), [])
})

test('không cộng trừ tiền bằng số thực', () => {
  assert.deepEqual(files.filter(f => /String\(Number\([^)]*\) [-+] Number\(/.test(source(f))), [])
})

const text = (n: Node, code: string) => code.slice(n.start, n.end)
const at = (f: string, code: string, n: Node) => `${f}:${code.slice(0, n.start).split('\n').length}`

test('nhãn ghi số tiền, giá, số lượng thì ô bên trong là ô số chuẩn, không phải ô chữ', () => {
  const bad = files.flatMap(f => {
    const code = source(f), found: string[] = []
    visit(parseSync(f, code).program, [], n => {
      if (!isElement(n, 'label')) return
      const label = n.children.filter((c: Node) => c.type === 'JSXText').map((c: Node) => c.value).join(' ')
      if (!/^\s*(Giá (?!trị nào)|Đơn giá|Số tiền|Số lượng|SL |Tỷ giá|Tỷ lệ|Hạn mức|Lãi suất|Thuế suất)/.test(label)) return
      for (const c of n.children) if (isElement(c, 'input') && !/date|checkbox|file/.test(attribute(c, 'type')) && attribute(c, 'inputMode') !== 'numeric') found.push(`${at(f, code, n)} ${label.trim()}`)
    })
    return found
  })
  assert.deepEqual(bad, [])
})

test('hộp hỏi nhanh có số tiền, số lượng thì ô khai type money hoặc quantity', () => {
  const bad = files.flatMap(f => {
    const code = source(f), found: string[] = []
    visit(parseSync(f, code).program, [], n => {
      const get = (o: Node, k: string) => o.properties?.find((p: Node) => p.key?.name === k)?.value
      const numeric = (o: Node) => { const c = get(o, 'check'); return c && /parse(Signed)?Money|parseRate|isAmount|positive/.test(text(c, code)) }
      const typed = (o: Node) => { const t = get(o, 'type'); return !!t && /money|quantity/.test(text(t, code)) }
      if (n.type === 'ObjectExpression' && numeric(n) && !typed(n)) found.push(at(f, code, n))
      if (n.type === 'CallExpression' && /^(ask|askText)$/.test(n.callee.name ?? '') && /^['`](Số tiền|Số lượng|Số lỗ|Đơn giá|Độ khô)/.test(n.arguments[0] ? text(n.arguments[0], code) : '') && !(n.arguments[2] && typed(n.arguments[2]))) found.push(at(f, code, n))
    })
    return found
  })
  assert.deepEqual([...new Set(bad)], [])
})

test('không tự viết cách đọc số trên màn: "1.500" phải hiểu giống nhau ở mọi nơi', () => {
  assert.deepEqual(files.filter(f => /\[\.,\]\\d|\[,\.\]\\d|\.replace\((','|\/,\/g?), '\.'\)/.test(source(f))), [])
})

test('số tháng, số kỳ người dùng gõ không đọc bằng Number (gõ sai thành trống hoặc thành 1)', () => {
  assert.deepEqual(files.filter(f => /Number\((f\.(usefulLifeMonths|remainingLifeMonths)|gen\.installments)\)/.test(source(f))), [])
})

test('chữ hiện cho người dùng không có dấu ghi nhớ của người viết phần mềm hay đường dẫn trong mã nguồn', () => {
  const found: string[] = []
  for (const f of files) {
    const code = source(f)
    visit(parseSync(f, code).program, [], n => {
      const shown = n.type === 'JSXText' || n.type === 'Literal' && typeof n.value === 'string' ? String(n.value) : n.type === 'TemplateElement' ? String(n.value?.cooked) : ''
      if (/CẦN XÁC MINH|legal\/|tệp mục/.test(shown)) found.push(`${at(f, code, n)} ${shown.trim().slice(0, 60)}`)
    })
  }
  assert.deepEqual(found, [])
})

test('ô đánh dấu nằm cùng hàng với chữ của nó', () => {
  const css = readFileSync(new URL('index.css', import.meta.url), 'utf8')
  assert.match(css, /label:has\(> input\[type=checkbox\]\)[^{]*\{[^}]*flex-direction: row/)
})
