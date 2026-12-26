import { formatMoney } from './money'
import { quantitiesText, totalsNote, type DraftTotals } from './linetotals'

/** Dòng tổng tạm tính ngay dưới bảng nhập, để soát trước khi bấm Lưu. Số chính thức do máy chủ tính khi lưu. */
export function DraftTotalsLine({ totals: t, currency, taxed = true }: { totals: DraftTotals; currency?: string | null; taxed?: boolean }) {
  const note = totalsNote(t)
  return <p className="draft-totals" role="status" aria-label="Tạm tính">Tạm tính: số lượng <b>{quantitiesText(t) || '0'}</b> · tiền hàng <b>{formatMoney(t.net)}</b>
    {taxed && <> · thuế <b>{formatMoney(t.tax)}</b> · tổng cộng <b>{formatMoney(t.total)}</b></>} {currency || 'đồng'}{note && <span className="muted"> (chưa gồm {note})</span>}</p>
}
