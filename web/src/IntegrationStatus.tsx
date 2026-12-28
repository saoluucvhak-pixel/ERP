import { useCallback, useEffect, useState } from 'react'
import { get } from './api'
import { ErrorBox } from './common'
import { useAction } from './hooks'
import { formatDateTime } from './money'
import { navStore } from './nav'

interface Row { key: string; name: string; state: 'Ok' | 'Warn' | 'Error' | 'Off'; mode: 'Real' | 'Test' | 'None'; at: string | null; detail: string; problem: string | null; screen: string; section: string | null }
const STATE_VI = { Ok: 'Đang chạy', Warn: 'Cần xem', Error: 'Lỗi', Off: 'Chưa dùng' } as const
const MODE_VI = { Real: 'Thật', Test: 'Thử nghiệm', None: '' } as const

/** Tình trạng các kết nối ra ngoài và việc chạy nền: chỉ hiện trạng thái, thời điểm, lỗi và nơi khắc phục. Sửa ở đúng khối hoặc đúng màn. */
export function IntegrationStatus() {
  const [rows, setRows] = useState<Row[]>([])
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => setRows(await get<Row[]>('/admin/integrations'))), [run])
  useEffect(() => { load() }, [load])
  const fix = (r: Row) => {
    if (r.screen === 'admin' && r.section) document.querySelector(`[data-section="${r.section}"]`)?.scrollIntoView({ block: 'start' })
    else navStore.go?.(r.screen, r.screen === 'einvoice' ? 'Sales' : undefined)
  }
  return <section className="panel" data-section="integrations" aria-label="Tình trạng tích hợp">
    <div className="toolbar"><h3>Tình trạng tích hợp</h3><button disabled={busy} onClick={load}>Kiểm tra lại</button></div>
    <ErrorBox error={error} />
    <div className="scroll"><table className="grid">
      <thead><tr><th>Kết nối</th><th>Trạng thái</th><th>Chế độ</th><th>Lần gần nhất</th><th>Tình hình</th><th /></tr></thead>
      <tbody>{rows.map(r => <tr key={r.key}><td>{r.name}</td>
        <td style={{ color: r.state === 'Error' ? 'var(--danger)' : undefined }}>{STATE_VI[r.state]}</td><td>{MODE_VI[r.mode]}</td><td>{r.at ? formatDateTime(r.at) : ''}</td>
        <td style={{ whiteSpace: 'normal' }}>{r.detail}{r.problem && <div className={r.state === 'Error' ? 'msg error' : 'muted'}>{r.problem}</div>}</td>
        <td><button onClick={() => fix(r)}>Mở nơi sửa</button></td></tr>)}
        {!busy && !error && rows.length === 0 && <tr><td colSpan={6} className="muted">Chưa có kết nối nào để kiểm tra.</td></tr>}</tbody>
    </table></div>
  </section>
}
