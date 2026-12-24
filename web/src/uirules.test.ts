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
