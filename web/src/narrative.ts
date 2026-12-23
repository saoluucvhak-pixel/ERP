export interface OutlineItem { section: string; title: string }

/**
 * Đọc khung thuyết minh dạng văn bản (.md, .txt): dòng "## I. Tên phần" mở một phần, các dòng "1. Tên mục" bên dưới thành mục I.1, I.2…
 * Gợi ý sau dấu "— HAK:" / "— ERP:" không thuộc tên mục. Dòng không theo dạng này được bỏ qua.
 */
export function parseOutline(text: string): OutlineItem[] {
  const out: OutlineItem[] = []
  let part = '', partTitle = '', count = 0
  const flush = () => { if (part && count === 0) out.push({ section: part, title: partTitle }) }   // phần không có mục con: chính nó là một mục
  for (const raw of text.split(/\r?\n/)) {
    const line = raw.trim()
    const head = /^#{1,4}\s*([IVXL]+)\.\s*(.+)$/.exec(line)
    if (head) { flush(); part = head[1]; partTitle = head[2].trim(); count = 0; continue }
    const item = /^(\d{1,3})\.\s+(.+)$/.exec(line)
    if (!item || !part) continue
    const title = item[2].split(/\s+—\s+(?:HAK|ERP):/)[0].trim().replace(/\.$/, '')
    if (title) { out.push({ section: `${part}.${Number(item[1])}`, title: title.slice(0, 300) }); count++ }
  }
  flush()
  const seen = new Set<string>()
  return out.filter(i => !seen.has(i.section) && seen.add(i.section))
}
