import { useCallback, useEffect, useState } from 'react'
import { get, post } from './api'
import { askText } from './ask'
import { ErrorBox, DoneMsg } from './common'
import { useAction } from './hooks'
import { formatDate, formatMoney } from './money'
import { usePermission } from './perms'
import { reinspectionStatusLabel, rejectedLines } from './reinspection'
import type { Info } from './done'

export interface ReinspectionImpact { rejected: string; inStock: string; issued: string; invoices: string[]; periodLocked: boolean; guidance: string[] }
export interface ReinspectionLine { stockLineNo: number; itemCode: string; itemName: string; unit: string; receivedQty: string; originalAcceptedQty: string; acceptedQty: string; note: string | null; impact: ReinspectionImpact | null }
export interface ReinspectionRow { id: string; number: string; inspectionId: string; inspectionNumber: string; stockDocumentId: string; stockNumber: string; postingDate: string; partnerName: string
  inspectionDate: string; inspector: string; conclusion: string | null; status: string; createdBy: string; decidedAt: string | null; decisionNote: string | null; rowVersion: number; lines: ReinspectionLine[] }

/**
 * ERP 22: biên bản hậu kiểm của phiếu nhập đã ghi sổ. Biên bản lúc ghi sổ giữ nguyên; hậu kiểm do người khác người lập duyệt.
 * Duyệt không đảo phiếu, không đổi số dư: phần không đạt hiện lượng còn tồn, đã xuất, hóa đơn mua và hướng xử lý để lập chứng từ theo nghiệp vụ.
 */
export function ReinspectionsPanel({ tick }: { tick: number }) {
  const canSee = usePermission('voucher.view'), canApprove = usePermission('voucher.approve'), canCancel = usePermission('stock.document')
  const [rows, setRows] = useState<ReinspectionRow[] | null>(null)
  const [info, setInfo] = useState<Info>(null)
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => { setRows(await get<ReinspectionRow[]>('/cycles/procurement/reinspections')) }), [run])
  useEffect(() => { if (canSee) void load() }, [canSee, load, tick])
  if (!canSee) return null
  const act = (msg: string, f: () => Promise<unknown>) => run(async () => { await f(); setInfo(msg); await load() })
  return <div className="panel" data-panel="reinspections">
    <strong>Biên bản hậu kiểm (phiếu nhập đã ghi sổ)</strong>
    <p className="muted">Biên bản kiểm nghiệm lúc ghi sổ giữ nguyên làm căn cứ. Hậu kiểm do người khác người lập duyệt; duyệt không đảo phiếu, không đổi số dư kho hay công nợ.</p>
    <ErrorBox error={error} /><DoneMsg done={info} />
    {rows === null ? <p className="muted">Đang tải…</p> : rows.length === 0 ? <p className="muted">Chưa có biên bản hậu kiểm.</p> :
      <div className="scroll"><table className="grid">
        <thead><tr><th>Số</th><th>Phiếu nhập</th><th>Ngày hậu kiểm</th><th>Người hậu kiểm</th><th>Phần không đạt và ảnh hưởng</th><th>Trạng thái</th><th /></tr></thead>
        <tbody>{rows.map(r => {
          const bad = rejectedLines(r.lines)
          return <tr key={r.id}>
            <td>{r.number}<div className="muted">theo {r.inspectionNumber}</div></td>
            <td>{r.stockNumber}<div className="muted">{r.partnerName} · ghi sổ {formatDate(r.postingDate)}</div></td>
            <td>{formatDate(r.inspectionDate)}</td>
            <td>{r.inspector}{r.conclusion && <div className="muted">{r.conclusion}</div>}</td>
            <td>{bad.length === 0 ? <span className="muted">Không có thêm hàng không đạt.</span> : bad.map(({ line, less }) => <div key={line.stockLineNo} data-line={line.stockLineNo}>
              <strong>{line.itemCode}</strong>: đạt {formatMoney(line.originalAcceptedQty)} → {formatMoney(line.acceptedQty)} {line.unit} (thêm {formatMoney(less)} không đạt)
              {line.impact && <div className="muted">Còn tồn {formatMoney(line.impact.inStock)}, đã xuất {formatMoney(line.impact.issued)}
                {line.impact.invoices.length > 0 && <>, hóa đơn mua {line.impact.invoices.join(', ')}</>}{line.impact.periodLocked && <>, kỳ đã khóa</>}.
                {line.impact.guidance.map((g, i) => <div key={i}>{g}</div>)}</div>}
            </div>)}</td>
            <td>{reinspectionStatusLabel(r.status)}{r.decisionNote && <div className="muted">{r.decisionNote}</div>}</td>
            <td style={{ display: 'flex', gap: 4 }}>{r.status === 'Pending' && <>
              {canApprove && <button className="primary" disabled={busy} title="Người duyệt phải khác người lập" onClick={async () => {
                const note = await askText('Ghi chú khi duyệt (không bắt buộc):', '', { optional: true })
                if (note !== null) act(`Đã duyệt hậu kiểm ${r.number}.`, () => post(`/cycles/procurement/reinspections/${r.id}/approve?rowVersion=${r.rowVersion}`, { note: note.trim() || null }))
              }}>Duyệt</button>}
              {canCancel && <button className="danger" disabled={busy} onClick={async () => {
                const reason = await askText('Lý do hủy biên bản hậu kiểm:')
                if (reason) act(`Đã hủy hậu kiểm ${r.number}.`, () => post(`/cycles/procurement/reinspections/${r.id}/cancel?rowVersion=${r.rowVersion}`, { reason }))
              }}>Hủy</button>}
            </>}</td>
          </tr>
        })}</tbody>
      </table></div>}
    <div className="toolbar"><button disabled={busy} onClick={() => void load()}>Tải lại</button></div>
  </div>
}
