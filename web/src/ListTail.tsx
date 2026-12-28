/**
 * Dòng cuối của danh sách lọc ở máy chủ: rỗng thì chỉ cách xem chứng từ cũ hơn, còn thì cho tải thêm. `sums`: dòng cộng của TOÀN BỘ kết quả lọc
 * do máy chủ cộng (đợt 6), hiện cả khi mới tải một phần, nên không bao giờ là tổng của riêng các dòng đang thấy.
 */
export function ListTail({ list, cols, none, sums }: {
  list: { list: unknown[]; rows: unknown[]; total: number; loaded: boolean; busy: boolean; hasMore: boolean; changed?: boolean; more: () => unknown; reload?: () => unknown; f: { from: string; to: string }; patch: (p: { from: string; to: string }) => void }
  cols: number; none: string; sums?: string | null
}) {
  const dated = !!(list.f.from || list.f.to)
  return <>
    {list.loaded && list.rows.length === 0 && <tr><td colSpan={cols} className="muted">{none} {dated && <button type="button" onClick={() => list.patch({ from: '', to: '' })}>Xem tất cả ngày</button>}</td></tr>}
    {sums && list.loaded && list.rows.length > 0 && <tr className="list-sums"><td colSpan={cols}><b>{sums}</b></td></tr>}
    {list.hasMore && <tr><td colSpan={cols} className="muted">Đang hiển thị {list.list.length}/{list.total}. <button type="button" disabled={list.busy} onClick={() => list.more()}>Tải thêm</button></td></tr>}
    {/* Đã tải hết mà số dòng khác tổng máy chủ đếm lúc này: có dòng mới hoặc dòng đã tải nay rời bộ lọc. Không tự tải lại để khỏi mất chỗ người dùng đang xem. */}
    {list.changed && <tr><td colSpan={cols} className="muted">Danh sách vừa thay đổi trong lúc tải (đang hiển thị {list.list.length} dòng, nay có {list.total} dòng khớp bộ lọc). {list.reload && <button type="button" disabled={list.busy} onClick={() => list.reload!()}>Tải lại</button>}</td></tr>}
  </>
}
