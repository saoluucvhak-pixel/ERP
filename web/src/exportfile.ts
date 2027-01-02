const plain = (s: string) => s.normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/đ/g, 'd').replace(/Đ/g, 'D')

/** Tên tệp gợi ý: mã đơn vị, mã mẫu và kỳ, trạng thái. Chỉ chữ không dấu, số, gạch nối, gạch dưới để lưu được trên mọi máy. */
export function exportFileName(companyCode: string, base: string, status = ''): string {
  return [companyCode, base, status].map(s => plain(s).replace(/[^A-Za-z0-9-]+/g, '_').replace(/^_+|_+$/g, '')).filter(Boolean).join('_')
}

const CHANGED = 'Danh sách vừa thay đổi trong lúc tải nên chưa tạo tệp. Bấm Tải lại rồi làm lại.'

/**
 * Lấy hết các trang của một danh sách. Máy chủ không giữ ảnh chụp giữa các trang, nên tổng khác đi hoặc có dòng lặp nghĩa là danh sách đã đổi:
 * dừng và bắt làm lại, không trả một tập dữ liệu trộn hai thời điểm. `expected` là số dòng người dùng đang thấy trên màn.
 */
export async function loadEveryPage<T>(page: (skip: number, take: number) => Promise<{ items: T[]; total: number }>, key: (x: T) => string, { size = 1000, expected, version }: { size?: number; expected?: number; version?: () => Promise<string> } = {}): Promise<T[]> {
  const before = await version?.()
  if (version && !before) throw new Error(CHANGED)
  const all: T[] = [], seen = new Set<string>()
  let total = -1, pages = 0
  do {
    const d = await page(all.length, size)
    if (total >= 0 && d.total !== total) throw new Error(CHANGED)
    total = d.total
    if (expected !== undefined && total !== expected) throw new Error(`Danh sách nay có ${total} dòng, màn đang hiện ${expected} dòng. Bấm Tải lại để xem trước khi xuất hoặc in.`)
    for (const x of d.items) { if (seen.has(key(x))) throw new Error(CHANGED); seen.add(key(x)); all.push(x) }
    if (d.items.length === 0 && all.length < total) throw new Error(CHANGED)
    pages++
  } while (all.length < total)
  if (all.length !== total) throw new Error(CHANGED)
  // Đọc lại từng trang để phát hiện thay đổi nội dung dù số dòng và mã vẫn giữ nguyên.
  if (pages > 1) {
    for (let offset = 0; offset < total;) {
      const d = await page(offset, size)
      if (d.total !== total || !d.items.length || JSON.stringify(d.items) !== JSON.stringify(all.slice(offset, offset + d.items.length))) throw new Error(CHANGED)
      offset += d.items.length
    }
  }
  if (version && await version() !== before) throw new Error(CHANGED)
  return all
}

/**
 * Các dòng người dùng đã đánh dấu, theo bản máy chủ vừa trả. Dòng mới phát sinh không thuộc lựa chọn nên không ảnh hưởng;
 * dòng đã đổi phiên bản hoặc không còn đọc được thì `problem` nêu số để người dùng xem lại trước khi in, xuất.
 */
export function chosenNow<T extends { id: string; number: string; rowVersion: number }>(chosen: T[], read: T[]): { docs: T[]; problem: string | null } {
  const now = new Map(read.map(d => [d.id, d])), names = (l: T[]) => l.slice(0, 5).map(d => d.number).join(', ') + (l.length > 5 ? ` và ${l.length - 5} chứng từ khác (${l.length} tất cả)` : '')
  const gone = chosen.filter(d => !now.has(d.id)), changed = chosen.filter(d => now.has(d.id) && now.get(d.id)!.rowVersion !== d.rowVersion)
  const said = [changed.length ? `Đã thay đổi từ lúc chọn: ${names(changed)}.` : '', gone.length ? `Không còn đọc được: ${names(gone)}.` : ''].filter(Boolean)
  return { docs: chosen.flatMap(d => now.get(d.id) ?? []), problem: said.length ? `${said.join(' ')} Lựa chọn đã cập nhật theo số mới, xem lại rồi bấm lần nữa.` : null }
}
