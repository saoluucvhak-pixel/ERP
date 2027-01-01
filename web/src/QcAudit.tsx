import { useState } from 'react'
import { get } from './api'
import { ErrorBox } from './common'
import { useAction } from './hooks'
import { formatDate, formatMoney } from './money'

interface QcAuditRow { stockDocumentId: string; stockNumber: string; postingDate: string; partnerName: string; lineNo: number; itemCode: string; itemName: string; unit: string; quantity: string
  ruleKnown: boolean; issue: 'Missing' | 'Partial' | 'LineChanged' | 'ReplacedAfterPosting' | 'CancelledAfterPosting'; inspectionNumber: string | null; acceptedQty: string | null; detail: string }

const ISSUE_VI: Record<QcAuditRow['issue'], string> = {
  Missing: 'Thiếu biên bản', Partial: 'Đạt thiếu', LineChanged: 'Biên bản khác dòng phiếu', ReplacedAfterPosting: 'Biên bản lập sau khi ghi sổ', CancelledAfterPosting: 'Biên bản bị hủy sau khi ghi sổ',
}

/**
 * ERP 22: phiếu nhập từ nhà cung cấp đã ghi sổ mà vật tư bắt buộc kiểm tra chất lượng lúc ghi nhưng biên bản nay thiếu, đạt thiếu, khác dòng, bị hủy hay bị thay sau khi ghi.
 * Chỉ đọc: không đảo phiếu, không sửa số dư; người dùng xem chứng từ và xử lý theo nghiệp vụ đã duyệt.
 */
export function QcAuditPanel() {
  const [rows, setRows] = useState<QcAuditRow[] | null>(null)
  const { busy, error, run } = useAction()
  const show = () => run(async () => { setRows(null); setRows(await get<QcAuditRow[]>('/cycles/procurement/qc-audit')) })
  return (
    <details className="panel" data-section="qc-audit">
      <summary><strong>Đối chiếu phiếu đã ghi sổ với biên bản kiểm nghiệm</strong></summary>
      <p className="muted">Phiếu nhập đã ghi sổ của vật tư bắt buộc kiểm tra chất lượng (theo quy định lúc ghi) mà biên bản nay thiếu, đạt thiếu, khác dòng, bị hủy hay bị thay. Danh sách chỉ để xem, không sửa chứng từ.</p>
      <div className="toolbar"><button disabled={busy} onClick={show}>{rows ? 'Kiểm tra lại' : 'Kiểm tra'}</button>{busy && <span className="muted" role="status">Đang kiểm tra…</span>}</div>
      <ErrorBox error={error} retry={show} />
      {rows && rows.length === 0 && <p className="muted" role="status">Không có phiếu nào lệch.</p>}
      {rows && rows.length > 0 && <div className="scroll"><table className="grid" aria-label="Phiếu lệch kiểm nghiệm"><thead><tr><th>Phiếu</th><th>Ngày ghi</th><th>Nhà cung cấp</th><th>Dòng</th><th>Vật tư</th>
        <th className="num">Số nhập</th><th className="num">Đạt</th><th>Vấn đề</th><th>Chi tiết</th></tr></thead>
        <tbody>{rows.map((r, i) => <tr key={`${r.stockDocumentId}|${r.lineNo}|${r.issue}|${i}`}><td>{r.stockNumber}</td><td>{formatDate(r.postingDate)}</td><td>{r.partnerName}</td><td>{r.lineNo}</td>
          <td title={r.itemName}>{r.itemCode}</td><td className="num">{formatMoney(r.quantity)} {r.unit}</td><td className="num">{r.acceptedQty == null ? '' : formatMoney(r.acceptedQty)}</td>
          <td>{ISSUE_VI[r.issue]}{!r.ruleKnown && <div className="muted">Chưa rõ quy định lúc ghi (thiếu lịch sử bật, tắt)</div>}</td><td>{r.detail}</td></tr>)}</tbody></table></div>}
    </details>
  )
}
