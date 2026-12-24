import { useCallback, useEffect, useState } from 'react'
import { get, post } from './api'
import { askForm } from './ask'
import { ErrorBox, Modal } from './common'
import { useAction } from './hooks'
import { useFresh } from './fresh'
import { formatDate, today } from './money'
import { parseOutline } from './narrative'
import { usePermission } from './perms'
import { PrintCompany, PrintJob } from './print'

interface Row { id: string; section: string; title: string; content: string; responsiblePerson: string | null; sourceReference: string | null; relatedLines: string | null; version: number
  status: 'Draft' | 'Approved' | 'Superseded'; carriedOver: boolean; reviewedAfterCarry: boolean; createdByName: string; approvedByName: string | null; approvedAt: string | null; rowVersion: number }
interface Edit { rowVersion: number | null; isNew: boolean; section: string; title: string; content: string; responsiblePerson: string; sourceReference: string; relatedLines: string; carriedOver: boolean; reviewedAfterCarry: boolean }

const STATUS = { Draft: 'Nháp', Approved: 'Đã duyệt', Superseded: 'Bản cũ' } as const
const shift = (iso: string) => `${Number(iso.slice(0, 4)) - 1}${iso.slice(4) === '-02-29' ? '-02-28' : iso.slice(4)}`

/** Phần văn bản của thuyết minh báo cáo tài chính: đề mục lấy từ khung của mẫu, nội dung ngoài sổ do người dùng soạn, người khác duyệt. */
export function Narratives() {
  const year = today().slice(0, 4)
  const [from, setFrom] = useState(`${year}-01-01`), [to, setTo] = useState(`${year}-12-31`)
  const [old, setOld] = useState(false)
  const [edit, setEdit] = useState<Edit | null>(null)
  const [printing, setPrinting] = useState(false)
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  const canEdit = usePermission('catalog.manage'), canApprove = usePermission('period.lock')
  const { value: rows, ready, load } = useFresh<Row[]>(`${from}|${to}|${old}`)
  const reload = useCallback(() => run(async () => { if (from && to) await load(() => get<Row[]>(`/report-narratives?from=${from}&to=${to}&includeOld=${old}`)) }), [run, load, from, to, old])
  useEffect(() => { reload() }, [reload])

  const open = (r: Row) => setEdit({ rowVersion: r.status === 'Draft' ? r.rowVersion : null, isNew: false, section: r.section, title: r.title, content: r.content, responsiblePerson: r.responsiblePerson ?? '',
    sourceReference: r.sourceReference ?? '', relatedLines: r.relatedLines ?? '', carriedOver: r.status === 'Draft' && r.carriedOver, reviewedAfterCarry: r.reviewedAfterCarry })
  const save = () => {
    if (!edit || busy || !edit.section.trim() || !edit.title.trim()) return
    const { rowVersion, isNew: _new, carriedOver: _carried, ...text } = edit
    void run(async () => { await post('/report-narratives', { input: { fromDate: from, toDate: to, ...text }, rowVersion }); setEdit(null); setInfo(`Đã lưu bản nháp mục ${edit.section}.`); await reload() })
  }
  const hasDraft = (section: string) => (rows ?? []).some(r => r.section === section && r.status === 'Draft')
  const approved = (rows ?? []).filter(r => r.status === 'Approved')
  const pending = (rows ?? []).filter(r => r.status === 'Draft').length

  return (
    <>
      {!edit && <ErrorBox error={error} />}
      {info && !error && <div className="msg ok">{info}</div>}
      <section className="panel">
        <div className="form-row">
          <label>Kỳ từ <input type="date" value={from} onChange={e => setFrom(e.target.value)} /></label>
          <label>đến <input type="date" value={to} onChange={e => setTo(e.target.value)} /></label>
          <label><input type="checkbox" checked={old} onChange={e => setOld(e.target.checked)} /> Hiện cả bản cũ</label>
        </div>
        <div className="toolbar">
          {canEdit && <>
            <button className="primary" disabled={busy} onClick={() => { setInfo(''); setEdit({ rowVersion: null, isNew: true, section: '', title: '', content: '', responsiblePerson: '', sourceReference: '', relatedLines: '', carriedOver: false, reviewedAfterCarry: false }) }}>Thêm mục</button>
            <label>Lấy đề mục từ tệp khung (.md, .txt) <input type="file" accept=".md,.txt" disabled={busy} onChange={e => {
              const f = e.target.files?.[0]; e.target.value = ''
              if (f) run(async () => {
                const items = parseOutline(await f.text())
                if (items.length === 0) throw new Error('Tệp không có đề mục dạng "## I. Tên phần" và "1. Tên mục".')
                const r = await post<{ count: number }>('/report-narratives/outline', { fromDate: from, toDate: to, items })
                setInfo(`Đã thêm ${r.count} đề mục, giữ nguyên ${items.length - r.count} mục đã có.`); await reload()
              })
            }} /></label>
            <button disabled={busy} onClick={async () => {
              const a = await askForm({ title: 'Chép nội dung đã duyệt của kỳ trước', note: 'Chỉ chép vào mục còn trống của kỳ đang mở, thành bản nháp. Phải đọc lại từng mục rồi mới duyệt được.', ok: 'Chép',
                fields: [{ key: 'f', label: 'Kỳ trước, từ ngày', type: 'date', initial: shift(from) }, { key: 't', label: 'Đến ngày', type: 'date', initial: shift(to) }] })
              if (a) run(async () => { const r = await post<{ count: number }>('/report-narratives/carry-over', { sourceFrom: a.f, sourceTo: a.t, fromDate: from, toDate: to }); setInfo(`Đã chép ${r.count} mục thành bản nháp.`); await reload() })
            }}>Chép từ kỳ trước…</button></>}
          <button disabled={!ready || approved.length === 0} title="Chỉ in các mục đã duyệt" onClick={() => setPrinting(true)}>In {approved.length} mục đã duyệt</button>
        </div>
        {rows && <p className="muted">{rows.length === 0 ? 'Kỳ này chưa có mục nào.' : `${approved.length} mục đã duyệt, ${pending} mục còn là bản nháp.`} Bảng số liệu của thuyết minh chạy ở tab "Chạy báo cáo".</p>}
        {rows && rows.length > 0 && <div className="scroll"><table className="grid">
          <thead><tr><th>Mục</th><th>Nội dung</th><th>Chỉ tiêu liên quan</th><th>Phụ trách, căn cứ</th><th>Trạng thái</th><th /></tr></thead>
          <tbody>{rows.map(r => <tr key={r.id}>
            <td>{r.section}</td>
            <td style={{ whiteSpace: 'pre-wrap', minWidth: 260 }}><b>{r.title}</b>{r.content ? <div>{r.content}</div> : <div className="muted">Chưa có nội dung</div>}</td>
            <td>{r.relatedLines}</td><td style={{ whiteSpace: 'normal' }}>{r.responsiblePerson}{r.sourceReference && <div className="muted">{r.sourceReference}</div>}</td>
            <td>{STATUS[r.status]} · bản {r.version}<div className="muted">{r.approvedByName ? `${r.approvedByName} duyệt` : r.createdByName}</div>
              {r.status === 'Draft' && r.carriedOver && !r.reviewedAfterCarry && <div style={{ color: 'var(--danger)' }}>Chép từ kỳ trước, chưa rà</div>}</td>
            <td><div className="form-row">
              {canEdit && r.status !== 'Superseded' && !(r.status === 'Approved' && hasDraft(r.section)) && <button disabled={busy} onClick={() => { setInfo(''); open(r) }}>{r.status === 'Draft' ? 'Sửa' : 'Lập bản mới'}</button>}
              {canApprove && r.status === 'Draft' && r.content && <button disabled={busy} onClick={() => run(async () => { await post(`/report-narratives/${r.id}/approve`, { rowVersion: r.rowVersion }); setInfo(`Đã duyệt mục ${r.section}.`); await reload() })}>Duyệt</button>}
            </div></td></tr>)}</tbody></table></div>}
      </section>
      {edit && <Modal title={edit.isNew ? 'Thêm mục thuyết minh' : `Mục ${edit.section}`} busy={busy} onClose={() => setEdit(null)}
        footer={<><button disabled={busy} onClick={() => setEdit(null)}>Đóng</button><button className="primary" disabled={busy || !edit.section.trim() || !edit.title.trim()} onClick={save}>{busy ? 'Đang lưu…' : 'Lưu bản nháp'}</button></>}>
        <ErrorBox error={error} />
        <div className="form-grid">
          <label>Đề mục <input value={edit.section} disabled={!edit.isNew} maxLength={30} placeholder="I.1" onChange={e => setEdit({ ...edit, section: e.target.value })} /></label>
          <label>Tên mục <input value={edit.title} maxLength={300} onChange={e => setEdit({ ...edit, title: e.target.value })} /></label>
          <label>Người phụ trách <input value={edit.responsiblePerson} maxLength={200} onChange={e => setEdit({ ...edit, responsiblePerson: e.target.value })} /></label>
          <label>Tài liệu căn cứ <input value={edit.sourceReference} maxLength={500} onChange={e => setEdit({ ...edit, sourceReference: e.target.value })} /></label>
          <label>Chỉ tiêu liên quan trên báo cáo <input value={edit.relatedLines} maxLength={200} placeholder="B01: 131" onChange={e => setEdit({ ...edit, relatedLines: e.target.value })} /></label>
        </div>
        <label>Nội dung <textarea rows={10} style={{ width: '100%' }} value={edit.content} onChange={e => setEdit({ ...edit, content: e.target.value })} /></label>
        {edit.carriedOver && <label><input type="checkbox" checked={edit.reviewedAfterCarry} onChange={e => setEdit({ ...edit, reviewedAfterCarry: e.target.checked })} /> Đã đọc lại, nội dung đúng với kỳ này</label>}
      </Modal>}
      {printing && <PrintJob onDone={() => setPrinting(false)}>
        <h2><PrintCompany /></h2><h3>Thuyết minh báo cáo tài chính, phần diễn giải</h3><p>Kỳ {formatDate(from)} – {formatDate(to)}{pending > 0 ? ` · còn ${pending} mục chưa duyệt, không có trong bản in này` : ''}</p>
        {approved.map(r => <section key={r.id}><h4>{r.section}. {r.title}</h4><p style={{ whiteSpace: 'pre-wrap' }}>{r.content}</p></section>)}
      </PrintJob>}
    </>
  )
}
