/** Dòng cuối của danh sách lọc ở máy chủ: rỗng thì chỉ cách xem chứng từ cũ hơn, còn thì cho tải thêm. */
export function ListTail({ list, cols, none }: {
  list: { list: unknown[]; rows: unknown[]; total: number; loaded: boolean; busy: boolean; hasMore: boolean; more: () => unknown; f: { from: string; to: string }; patch: (p: { from: string; to: string }) => void }
  cols: number; none: string
}) {
  const dated = !!(list.f.from || list.f.to)
  return <>
    {list.loaded && list.rows.length === 0 && <tr><td colSpan={cols} className="muted">{none} {dated && <button type="button" onClick={() => list.patch({ from: '', to: '' })}>Xem tất cả ngày</button>}</td></tr>}
    {list.hasMore && <tr><td colSpan={cols} className="muted">Đang hiển thị {list.list.length}/{list.total}. <button type="button" disabled={list.busy} onClick={() => list.more()}>Tải thêm</button></td></tr>}
  </>
}
