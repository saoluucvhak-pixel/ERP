import { useState } from 'react'
import { get } from './api'
import { ErrorBox } from './common'
import { useAction } from './hooks'
import { formatDate, formatMoney } from './money'

interface Row { landedCostId: string; number: string; status: string; allocatedOn: string; order: string | null; issueNumber: string; issueLineNo: number; issueDate: string; itemCode: string
  onOrder: string; moved: string; reversedOnOrder: string | null; returns: string[]; where: string[]; kind: 'NotReversed' | 'Confirmed' | 'Suspect'; problem: string | null }

const KIND_VI = { NotReversed: 'Chưa đảo: nếu đảo, phần này trừ ở nơi hàng đang nằm', Confirmed: 'Sai lệch đã đối chiếu: lệnh bị trừ thừa khi đảo', Suspect: 'Nghi vấn: chưa đối chiếu được' } as const

/**
 * ERP 22: bảng phân bổ cước mà phần đã vào lệnh rồi theo vật tư trả lại kho sau lần phân bổ (kể cả hàng trả lại đã xuất hết). Chỉ đọc: không đảo, không ghi bù;
 * người có quyền xem báo cáo xem chứng từ rồi xử lý bằng chứng từ điều chỉnh theo nghiệp vụ đã duyệt.
 */
export function ReturnedFreightPanel() {
  const [rows, setRows] = useState<Row[] | null>(null)
  const { busy, error, run } = useAction()
  const show = () => run(async () => { setRows(null); setRows(await get<Row[]>('/landed-costs/returned-after')) })
  return (
    <details className="panel" data-section="returned-freight">
      <summary><strong>Cước theo vật tư lệnh trả lại sau lần phân bổ</strong></summary>
      <p className="muted">Bảng phân bổ mà phần cước đã vào lệnh sản xuất rồi theo vật tư lệnh trả lại kho. Danh sách chỉ để xem, không sửa chứng từ; số là phần đã rời lệnh, nơi đang nằm tính theo tồn hiện tại.</p>
      <div className="toolbar"><button disabled={busy} onClick={show}>{rows ? 'Kiểm tra lại' : 'Kiểm tra'}</button>{busy && <span className="muted" role="status">Đang kiểm tra…</span>}</div>
      <ErrorBox error={error} retry={show} />
      {rows && rows.length === 0 && <p className="muted" role="status">Không có bảng phân bổ nào cần xem.</p>}
      {rows && rows.length > 0 && <div className="scroll"><table className="grid" aria-label="Cước theo vật tư trả lại"><thead><tr><th>Bảng phân bổ</th><th>Ngày phân bổ</th><th>Lệnh, phiếu xuất</th><th>Vật tư</th>
        <th className="num">Đã vào lệnh</th><th className="num">Đã rời lệnh</th><th>Phiếu trả</th><th>Đang nằm ở</th><th>Tình trạng</th></tr></thead>
        <tbody>{rows.map((r, i) => <tr key={`${r.landedCostId}|${r.issueNumber}|${r.issueLineNo}|${i}`}><td>{r.number}</td><td>{formatDate(r.allocatedOn)}</td>
          <td>{r.order ?? ''} · {r.issueNumber} dòng {r.issueLineNo} ({formatDate(r.issueDate)})</td><td>{r.itemCode}</td><td className="num">{formatMoney(r.onOrder)}</td><td className="num">{formatMoney(r.moved)}</td>
          <td>{r.returns.join(', ')}</td><td>{r.where.join('; ')}</td><td>{KIND_VI[r.kind]}{r.problem && <div className="muted">{r.problem}</div>}
            {r.kind === 'Confirmed' && r.reversedOnOrder && <div className="muted">Khi đảo đã gỡ ở lệnh {formatMoney(r.reversedOnOrder.replace(/^-/, ''))}</div>}</td></tr>)}</tbody></table></div>}
    </details>
  )
}
