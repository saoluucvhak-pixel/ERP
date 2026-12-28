import { useCallback, useEffect, useState } from 'react'
import { get, post } from './api'
import { askForm, askText } from './ask'
import { ErrorBox, Modal, ModalClose } from './common'
import { useAction } from './hooks'
import { formatDate, today } from './money'

interface Suspension { id: string; fromDate: string; resumedDate: string | null; pauseDepreciation: boolean; documentNo: string | null; reason: string; cancelledAt: string | null; cancelReason: string | null }

/** Lịch sử tạm dừng sử dụng của tài sản và ghi lần dừng mới, có hoặc không ngừng trích khấu hao. */
export function AssetSuspendModal({ asset, onChanged, onClose }: { asset: { id: string; code: string; name: string }; onChanged: () => void; onClose: () => void }) {
  const blank = { fromDate: today(), resumedDate: '', documentNo: '', reason: '', pause: false }
  const [f, setF] = useState(blank)
  const [rows, setRows] = useState<Suspension[] | null>(null)
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => setRows((await get<{ suspensions: Suspension[] }>(`/assets/${asset.id}`)).suspensions)), [run, asset.id])
  useEffect(() => { load() }, [load])
  const act = (msg: string, fn: () => Promise<unknown>) => run(async () => { await fn(); setInfo(msg); onChanged(); await load() }, { exclusive: true })
  const open = rows?.some(s => !s.cancelledAt && !s.resumedDate)
  const save = () => act('Đã ghi lần tạm dừng.', async () => { await post(`/assets/${asset.id}/suspensions`, { fromDate: f.fromDate, pauseDepreciation: f.pause, reason: f.reason, documentNo: f.documentNo || null, resumedDate: f.resumedDate || null }); setF(blank) })
  const resume = async (s: Suspension) => {
    const v = await askForm({ title: `Đưa ${asset.code} vào sử dụng lại`, note: 'Ngày đầu tiên dùng lại; khấu hao trích tiếp từ kỳ có ngày này.', fields: [{ key: 'date', label: 'Ngày dùng lại', type: 'date', initial: s.resumedDate ?? today() }] })
    if (v) act('Đã ghi ngày dùng lại.', () => post(`/assets/suspensions/${s.id}/resume`, { date: v.date }))
  }
  return <Modal title={`Tạm dừng sử dụng: ${asset.code} – ${asset.name}`} onClose={onClose} busy={busy} dirty={!!f.reason} footer={<><button className="primary" disabled={busy || !f.reason.trim() || open} title={open ? 'Tài sản đang tạm dừng; ghi ngày dùng lại trước' : undefined} onClick={save}>Ghi tạm dừng</button><ModalClose disabled={busy} /></>}>
    <ErrorBox error={error} />
    {info && !error && <div className="msg ok">{info}</div>}
    <div className="scroll"><table className="grid"><thead><tr><th>Từ ngày</th><th>Dùng lại</th><th>Khấu hao</th><th>Số văn bản</th><th>Lý do</th><th /></tr></thead>
      <tbody>{rows?.map(s => <tr key={s.id} style={s.cancelledAt ? { textDecoration: 'line-through', opacity: 0.6 } : undefined} title={s.cancelReason ?? undefined}><td>{formatDate(s.fromDate)}</td><td>{s.resumedDate ? formatDate(s.resumedDate) : 'đang dừng'}</td><td>{s.pauseDepreciation ? 'Ngừng trích' : 'Vẫn trích'}</td><td>{s.documentNo}</td><td style={{ whiteSpace: 'normal' }}>{s.reason}</td>
        <td>{!s.cancelledAt && <><button disabled={busy} onClick={() => resume(s)}>{s.resumedDate ? 'Sửa ngày dùng lại' : 'Dùng lại'}</button> <button disabled={busy} onClick={async () => { const reason = await askText('Lý do hủy lần tạm dừng:'); if (reason) act('Đã hủy lần tạm dừng.', () => post(`/assets/suspensions/${s.id}/cancel`, { reason })) }}>Hủy</button></>}</td></tr>)}
        {rows?.length === 0 && <tr><td colSpan={6} className="muted">Chưa có lần tạm dừng nào.</td></tr>}</tbody></table></div>
    <h4>Ghi lần tạm dừng</h4>
    <div className="form-grid">
      <label>Dừng từ ngày<input type="date" value={f.fromDate} onChange={e => setF({ ...f, fromDate: e.target.value })} /></label>
      <label>Dùng lại từ ngày (nếu đã biết)<input type="date" value={f.resumedDate} onChange={e => setF({ ...f, resumedDate: e.target.value })} /></label>
      <label>Số văn bản<input value={f.documentNo} maxLength={50} onChange={e => setF({ ...f, documentNo: e.target.value })} /></label>
      <label>Lý do<input aria-label="Lý do tạm dừng" value={f.reason} maxLength={250} onChange={e => setF({ ...f, reason: e.target.value })} /></label>
      <label><input type="checkbox" checked={f.pause} onChange={e => setF({ ...f, pause: e.target.checked })} /> Ngừng trích khấu hao trong thời gian dừng</label>
    </div>
    <p className="muted">{f.pause ? 'Các ngày, tháng tạm dừng không trích khấu hao và lịch kéo dài thêm tương ứng.' : 'Mức trích không đổi: dùng cho sửa chữa, dừng theo mùa vụ trong kế hoạch.'}</p>
  </Modal>
}
