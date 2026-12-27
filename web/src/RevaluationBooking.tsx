import { useEffect, useState } from 'react'
import { post } from './api'
import { ErrorBox, Modal, ModalClose } from './common'
import type { Done } from './done'
import { voucherLink } from './done'
import { useAction } from './hooks'
import { formatDate, formatMoney } from './money'
import { QtyInput } from './QtyInput'
import type { RecordRow } from './recordforms'
import { REASONS, type RevaluationPreview, type RevaluationReason, remainingBody } from './revaluation'

/** Lập chứng từ kế toán nháp từ biên bản đánh giá lại đã chốt: chọn lý do, xem thẻ và định khoản sẽ đổi thế nào, rồi mới lập. Thẻ chỉ đổi khi chứng từ được ghi sổ. */
export function RevaluationBooking({ record, onDone, onClose }: { record: RecordRow; onDone: (done: Done) => void; onClose: () => void }) {
  const [reason, setReason] = useState<RevaluationReason | ''>(''), [left, setLeft] = useState<Record<string, string>>({}), [sent, setSent] = useState<Record<string, string>>({})
  const [seen, setSeen] = useState<{ key: string; data: RevaluationPreview } | null>(null), [round, setRound] = useState(0)
  const { busy, error, setError, run } = useAction()
  const key = JSON.stringify([reason, sent, round]), fresh = seen?.key === key ? seen.data : null, view = seen?.data, typing = JSON.stringify(left) !== JSON.stringify(sent)

  useEffect(() => {
    if (!reason) return
    let live = true
    const body = remainingBody(sent)
    if (!body) return
    void run(async () => { const data = await post<RevaluationPreview>(`/form-records/${record.id}/revaluation/preview`, { reason, remaining: body }); if (live) setSeen({ key, data }) })
    return () => { live = false }
  }, [run, record.id, reason, sent, key])
  const apply = () => { if (!typing) return; if (remainingBody(left)) setSent(left); else setError(new Error('Thời gian, sản lượng còn lại phải là số lớn hơn 0.')) }
  const ready = !!fresh && !typing && fresh.problems.length === 0 && fresh.lines.length > 0
  const save = () => run(async () => {
    if (!ready || !fresh) return
    const v = await post<{ id: string; number: string }>(`/form-records/${record.id}/revaluation`, { reason, remaining: remainingBody(sent), fingerprint: fresh.fingerprint, rowVersion: record.rowVersion })
    onDone({ text: `Đã lập chứng từ nháp ${v.number} từ biên bản ${record.number}. Thẻ tài sản đổi giá trị khi chứng từ được duyệt và ghi sổ.`, links: [voucherLink(v.id, v.number)] })
  }, { exclusive: true })

  return <Modal title={`Hạch toán biên bản ${record.number}`} onClose={onClose} busy={busy} dirty={Object.values(left).some(Boolean)}
    footer={<><ModalClose disabled={busy} /><button className="primary" disabled={busy || !ready} onClick={save}>Lập chứng từ nháp</button></>}>
    <label>Lý do đánh giá lại <select aria-label="Lý do đánh giá lại" value={reason} disabled={busy} onChange={e => setReason(e.target.value as RevaluationReason | '')}><option value="">Chọn lý do</option>{REASONS.map(r => <option key={r.value} value={r.value}>{r.label}</option>)}</select></label>
    <p className="muted">{REASONS.find(r => r.value === reason)?.effect ?? 'Lý do quyết định tài khoản nhận phần chênh lệch giá trị còn lại. Có thể đóng hộp này và lập sau ở nút Lập chứng từ trên dòng của biên bản.'}</p>
    <ErrorBox error={error} />
    {!!error && !!reason && <button disabled={busy} onClick={() => setRound(n => n + 1)}>Xem lại</button>}
    {view && reason && <>
      {view.problems.length > 0 && <div className="msg error" role="alert">Chưa lập được chứng từ:<ul>{view.problems.map(p => <li key={p}>{p}</li>)}</ul></div>}
      {view.rows.length > 0 && <div className="scroll"><table className="grid"><thead><tr><th>Tài sản</th><th className="num">Nguyên giá</th><th className="num">Hao mòn</th><th className="num">Chênh lệch còn lại</th><th>Tính theo giá mới từ</th><th>Còn lại sau đánh giá</th></tr></thead>
        <tbody>{view.rows.map(r => { const units = r.method === 'UnitsOfProduction', now = units ? r.remainingUnits : r.method === 'TimeBased' ? null : r.remainingMonths
          return <tr key={r.assetId}><td>{r.code} {r.name}</td><td className="num">Cũ {formatMoney(r.oldCost)}<br />Mới {formatMoney(r.newCost)}</td><td className="num">Cũ {formatMoney(r.oldWear)}<br />Mới {formatMoney(r.newWear)}</td><td className="num">{formatMoney(r.netChange)}</td><td>{formatDate(r.scheduleStart)}</td>
            <td><QtyInput style={{ width: 90 }} aria-label={`${units ? 'Sản lượng' : 'Số tháng'} còn lại ${r.code}`} value={left[r.assetId] ?? ''} placeholder={now == null ? '' : formatMoney(String(now))} onChange={e => setLeft(x => ({ ...x, [r.assetId]: e.target.value }))} onBlur={apply} /> {units ? 'sản lượng' : 'tháng'}{r.method === 'TimeBased' && r.scheduleEnd ? ` (đến ${formatDate(r.scheduleEnd)})` : ''}</td></tr> })}</tbody></table></div>}
      {view.rows.length > 0 && <p className="muted">Để trống ô còn lại thì giữ thời gian, sản lượng còn lại của thẻ.{typing && <> <button disabled={busy} onClick={apply}>Tính lại</button></>}</p>}
      {view.lines.length > 0 ? <table className="grid"><thead><tr><th>Tài khoản</th><th>Diễn giải</th><th className="num">Nợ</th><th className="num">Có</th></tr></thead>
        <tbody>{view.lines.map((l, i) => <tr key={i}><td>{l.accountCode} {l.accountName}</td><td>{l.description}</td><td className="num">{l.side === 'D' ? formatMoney(l.amount) : ''}</td><td className="num">{l.side === 'C' ? formatMoney(l.amount) : ''}</td></tr>)}</tbody></table>
        : <p className="muted">Không có bút toán phải lập.</p>}
      {view.notes.map(n => <p key={n} className="muted">{n}</p>)}
    </>}
  </Modal>
}
