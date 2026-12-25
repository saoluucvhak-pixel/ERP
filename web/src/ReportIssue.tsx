import { useEffect, useState } from 'react'
import { get, post } from './api'
import { ErrorBox } from './common'
import { useAction } from './hooks'
import { formatDateTime } from './money'

export interface PackageIssue { id: string; issueNo: number; inForce: boolean; contentSha256: string; reason: string | null; points: string[]; explanation: string; issuedAt: string; issuedBy: string; booksChanged: boolean }
interface IssueReview { blocking: string[]; points: string[]; contentSha256: string; replaces: PackageIssue | null; fingerprint: string }

/** Thông tin một bản đã phát hành. Phát hành không có nghĩa là đã ký số hay đã nộp. */
export function IssueInfo({ issue: i }: { issue: PackageIssue }) {
  return <div className={i.inForce ? 'msg ok' : 'msg'}>
    <b>Đã phát hành lần {i.issueNo}{i.inForce ? '' : ', đã có bản thay thế'}</b>, bởi {i.issuedBy} lúc {formatDateTime(i.issuedAt)}. Mã băm <code>{i.contentSha256.slice(0, 12)}…</code>
    {i.reason && <div>Lý do thay thế: {i.reason}</div>}
    {i.explanation && <div>Giải trình: {i.explanation}</div>}
    {i.inForce && i.booksChanged && <div style={{ color: 'var(--danger)' }}>Sau khi phát hành đã có kỳ được mở lại hoặc có bút toán ghi thêm vào kỳ báo cáo. Khóa sổ lại, chốt bộ mới rồi phát hành bản thay thế.</div>}
  </div>
}

/** Rà điều kiện rồi phát hành đúng một bộ đã chốt. Máy chủ rà lại toàn bộ trong lúc ghi. */
export function IssuePanel({ packageId, onDone, onClose }: { packageId: string; onDone: (text: string) => void; onClose: () => void }) {
  const [review, setReview] = useState<IssueReview | null>(null)
  const [reason, setReason] = useState('')
  const [explanation, setExplanation] = useState('')
  const { busy, error, run } = useAction()
  useEffect(() => { void run(async () => setReview(await get<IssueReview>(`/report-runs/packages/${packageId}/issue-review`))) }, [packageId, run])
  const ready = review !== null && review.blocking.length === 0 && (review.replaces === null || reason.trim() !== '') && (review.points.length === 0 || explanation.trim() !== '')
  return <div className="panel" role="group" aria-label="Phát hành bộ báo cáo">
    <h4>Phát hành bộ báo cáo chính thức</h4>
    <ErrorBox error={error} />
    {!review && !error && <p className="muted">Đang rà điều kiện và tính lại từ sổ…</p>}
    {review && review.blocking.length > 0 && <div className="msg error"><b>Chưa phát hành được ({review.blocking.length}):</b><ul style={{ margin: '4px 0' }}>{review.blocking.map((t, i) => <li key={i}>{t}</li>)}</ul></div>}
    {review && review.blocking.length === 0 && <>
      <p>Các mẫu đã xác minh, sổ đã khóa, số tính lại từ sổ bằng bản đã chốt. Sau khi phát hành thì không sửa hay xóa được; muốn sửa phải phát hành bản thay thế có lý do.</p>
      {review.points.length > 0 && <><div className="msg"><b>Các điểm phải giải trình:</b><ul style={{ margin: '4px 0' }}>{review.points.map((t, i) => <li key={i}>{t}</li>)}</ul></div>
        <label>Giải trình (bắt buộc) <textarea rows={2} style={{ width: '100%' }} value={explanation} onChange={e => setExplanation(e.target.value)} /></label></>}
      {review.replaces && <label>Lý do thay thế bản phát hành lần {review.replaces.issueNo} (bắt buộc) <textarea rows={2} style={{ width: '100%' }} value={reason} onChange={e => setReason(e.target.value)} /></label>}
    </>}
    <div className="toolbar">
      {review && review.blocking.length === 0 && <button className="primary" disabled={busy || !ready} onClick={() => run(async () => {
        const r = await post<{ issueNo: number }>(`/report-runs/packages/${packageId}/issue`, { fingerprint: review.fingerprint, reason: reason.trim() || null, explanation: explanation.trim() || null })
        onDone(`Đã phát hành bộ báo cáo lần ${r.issueNo}.`)
      })}>{review.replaces ? 'Phát hành bản thay thế' : 'Phát hành chính thức'}</button>}
      <button disabled={busy} onClick={onClose}>Đóng</button></div>
  </div>
}
