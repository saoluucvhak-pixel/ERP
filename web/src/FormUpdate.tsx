import { useEffect } from 'react'
import { get, post } from './api'
import { ErrorBox, Modal } from './common'
import { plainSource } from './legalform'
import { changePart, type FormComparison } from './formupdates'
import { useFresh } from './fresh'
import { useAction } from './hooks'

/** So mẫu công ty đang có với bản đi kèm phần mềm, rồi lấy bản mới về làm bản nháp. Bản đã xác minh vẫn dùng cho tới khi bản nháp được xác minh. */
export function FormUpdateModal({ code, onClose, onTaken }: { code: string; onClose: () => void; onTaken: (text: string) => void }) {
  const { busy, error, run } = useAction()
  const { value: seen, load } = useFresh<FormComparison>(code)
  useEffect(() => { void run(() => load(() => get<FormComparison>(`/report-library/updates/${code}`))) }, [run, load, code])
  const take = () => {
    if (!seen || seen.blocked || busy) return
    void run(async () => {
      const d = await post<{ version: number }>(`/report-library/updates/${code}`, { fingerprint: seen.fingerprint })
      onTaken(`Đã lấy bản mới của mẫu ${code} thành bản nháp phiên bản ${d.version}. Đối chiếu văn bản gốc rồi xác minh ở tab Mẫu báo cáo.`)
    })
  }
  return (
    <Modal title={`Bản mới của mẫu ${code}`} busy={busy} onClose={onClose} quick
      footer={<><button onClick={onClose}>Đóng</button><button className="primary" disabled={busy || !seen || !!seen.blocked} onClick={take}>Lấy bản mới làm bản nháp</button></>}>
      <ErrorBox error={error} />
      {!seen && !error && <p className="muted">Đang so sánh…</p>}
      {seen && <>
        <p><strong>{seen.name}</strong></p>
        {seen.blocked && <p className="msg error">{seen.blocked}</p>}
        {seen.state === 'Edited' && <p>Công ty đã tự sửa mẫu này. Bản mới không có phần công ty đã sửa; phiên bản cũ vẫn được giữ để tra lại.</p>}
        {seen.changes.length > 0 && <div className="scroll"><table className="grid">
          <thead><tr><th>Chỉ tiêu</th><th>Phần khác nhau</th><th>Công ty đang có (phiên bản {seen.version})</th><th>Bản mới</th></tr></thead>
          <tbody>{seen.changes.map((c, i) => <tr key={i}><td style={{ whiteSpace: 'normal' }}>{c.lineCode} {c.lineName}</td><td style={{ whiteSpace: 'normal' }}>{changePart(c)}</td>
            <td style={{ whiteSpace: 'normal', overflowWrap: 'anywhere' }}>{plainSource(c.before)}</td><td style={{ whiteSpace: 'normal', overflowWrap: 'anywhere' }}>{plainSource(c.after)}</td></tr>)}</tbody></table></div>}
        {!seen.blocked && <p className="muted">Lấy bản mới chỉ tạo bản nháp. Mẫu đã xác minh vẫn được dùng cho tới khi bản nháp này được xác minh. Báo cáo đã chốt không đổi.</p>}
      </>}
    </Modal>
  )
}
