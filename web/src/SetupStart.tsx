import { useCallback, useEffect, useState } from 'react'
import { get, put } from './api'
import { ErrorBox } from './common'
import { useAction } from './hooks'
import { formatDate } from './money'
import { navStore } from './nav'
import { ACTION_NEEDS, missingText } from './openingaccess'
import { hasPermission, usePermission } from './perms'
import { stepTarget, type SetupChecklist } from './setupsteps'

/** Chín việc thiết lập ban đầu của công ty theo đúng thứ tự làm. Máy chủ xét tình trạng từ dữ liệu hiện có, không có ô tự đánh dấu "đã xong". */
export function SetupStart({ go }: { go: (tab: string) => void }) {
  const [data, setData] = useState<SetupChecklist | null>(null)
  const allowed = usePermission('config.manage')
  // Danh sách thiết lập do máy chủ đọc theo quyền xem chứng từ: thiếu quyền thì nói rõ, không gọi để nhận lỗi từ chối (rà soát đợt 23).
  const readable = usePermission('voucher.view'), why = readable ? undefined : missingText(ACTION_NEEDS.checklist, hasPermission)
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => setData(await get<SetupChecklist>('/settings/setup-checklist'))), [run])
  useEffect(() => { if (readable) load() }, [load, readable])
  const setVat = (v: string) => run(async () => { await put('/settings/vat-frequency', { quarterly: v === 'quarter' }); await load() })
  const done = data?.steps.filter(s => s.done).length ?? 0
  return (
    <section className="panel">
      <h3>Thiết lập ban đầu của công ty</h3>
      <ErrorBox error={error} />
      {why && <p className="muted" role="status">Danh sách việc thiết lập đọc từ chứng từ của công ty. {why} Các mục ở thanh bên vẫn mở theo quyền của từng mục.</p>}
      {data && <>
        <p>{done === data.steps.length ? `Đã xong cả ${data.steps.length} việc.` : `Đã xong ${done}/${data.steps.length} việc.`} <span className="muted">Làm lần lượt từ trên xuống vì việc sau dựa vào việc trước. Tình trạng tính đến ngày {formatDate(data.asOf)}.</span></p>
        <table className="grid"><thead><tr><th>#</th><th>Việc</th><th>Tình trạng</th><th /></tr></thead><tbody>
          {data.steps.map((s, i) => { const to = stepTarget(s.key, data.hasFiscalYear)
            return <tr key={s.key} data-step={s.key}><td>{i + 1}</td><td style={{ whiteSpace: 'normal' }}>{s.title}</td>
              <td style={{ whiteSpace: 'normal' }}><span className={`badge ${s.done ? 'Posted' : 'Locked'}`}>{s.done ? 'Đã xong' : 'Chưa xong'}</span> <span className="muted">{s.detail}</span></td>
              <td>{s.key === 'vat' ? <select aria-label="Kỳ kê khai thuế GTGT" disabled={busy || !allowed} title={allowed ? undefined : 'Đổi kỳ kê khai cần quyền thiết lập (config.manage)'}
                value={data.vatQuarterly == null ? '' : data.vatQuarterly ? 'quarter' : 'month'} onChange={e => setVat(e.target.value)}>
                {data.vatQuarterly == null && <option value="">chọn kỳ</option>}<option value="month">Theo tháng</option><option value="quarter">Theo quý</option></select>
                : to && <button onClick={() => ('tab' in to ? go(to.tab) : navStore.go?.(to.screen))}>{to.label}</button>}</td></tr> })}
        </tbody></table>
        <p className="muted">Danh sách chỉ để theo dõi, không chặn thao tác nào. Phân hệ công ty không dùng (ví dụ kho) thì có thể để "Chưa xong".</p></>}
    </section>
  )
}
