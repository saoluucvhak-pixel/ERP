import { useCallback, useEffect, useState } from 'react'
import { get, post } from './api'
import { ErrorBox, ExportButton } from './common'
import { useAction } from './hooks'
import { useFresh } from './fresh'
import { formatDateTime, formatMoney } from './money'
import { usePermission } from './perms'
import { appendixCell, appendixRows, type AppendixColumn, type AppendixSection } from './taxappendix'

interface Item { key: string; code: string; title: string; people: boolean; canOpen: boolean; verified: boolean }
interface View { key: string; code: string; title: string; circular: string; note: string | null; useLabel: string; verified: boolean; lock: { at: string; packageHash: string } | null; issues: string[]; sections: AppendixSection[]
  reconcile: { label: string; formCodes: string; appendix: string | null; form: string | null; difference: string | null; matched: boolean }[] }
export interface XmlAppendix { code: string; fileName: string; draftRows: number; fileRows: number; warnings: string[]; differences: { row: string; code: string; label: string; draft: string | null; file: string | null; difference: string }[] }

/** Phụ lục của hồ sơ quyết toán: hồ sơ còn lập, soát thì tính lại từ sổ lúc mở; từ lúc duyệt thì hiện đúng bản đã khóa. */
export function TaxAppendices({ id, version, canExport, head }: { id: string; version: number; canExport: boolean; head: string }) {
  const [items, setItems] = useState<Item[]>([])
  const [open, setOpen] = useState('')
  const { value: view, load } = useFresh<View>(`${id}|${version}|${open}`)
  const { busy, error, run } = useAction()
  const mayExportData = usePermission('data.export')
  useEffect(() => { run(async () => setItems(await get(`/tax/dossiers/${id}/appendices`))) }, [run, id])
  const reload = useCallback(() => { if (open) run(() => load(() => get(`/tax/dossiers/${id}/appendix?key=${encodeURIComponent(open)}`))) }, [run, load, id, open])
  useEffect(() => { reload() }, [reload, version])
  const saveXml = () => run(async () => {
    const f = await post<{ fileName: string; xml: string }>(`/tax/dossiers/${id}/export-xml`)
    const url = URL.createObjectURL(new Blob([f.xml], { type: 'application/xml' }))
    const a = Object.assign(document.createElement('a'), { href: url, download: f.fileName })
    a.click(); URL.revokeObjectURL(url)
  })
  return <section className="panel" aria-label="Phụ lục">
    <div className="toolbar"><h3>Phụ lục</h3>
      {items.map(i => <button key={i.key} aria-pressed={open === i.key} className={open === i.key ? 'primary' : ''} disabled={busy || !i.canOpen} title={i.canOpen ? i.title : 'Cần quyền xem thông tin của từng người'} onClick={() => setOpen(open === i.key ? '' : i.key)}>{i.code}</button>)}
      {items.length === 0 && <span className="muted">Mẫu này không có phụ lục trong phần mềm.</span>}
      {canExport && mayExportData && <button disabled={busy} title="Tệp để đối chiếu lại bằng phần mềm này, cổng thuế không nhận" onClick={saveXml}>Tải bản nháp XML (không để nộp)</button>}</div>
    <ErrorBox error={error} />
    {open && view && <>
      <div className={`msg ${view.verified ? 'ok' : 'error'}`} role="note"><b>{view.useLabel}</b></div>
      <div><b>{view.code}</b> {view.title} <span className="muted">theo {view.circular}</span></div>
      {view.lock && <div className="msg" role="note">Đã khóa cùng tờ khai chính lúc {formatDateTime(view.lock.at)}. Sổ đổi sau đó không làm đổi số ở đây. <span className="muted">Dấu vân tay chung: {view.lock.packageHash.slice(0, 16)}</span></div>}
      {view.note && <div className="muted">{view.note}</div>}
      {view.issues.length > 0 && <div className="msg" role="status"><ul>{view.issues.map(i => <li key={i}>{i}</li>)}</ul></div>}
      {view.reconcile.length > 0 && <div className="scroll"><table className="grid"><thead><tr><th>So với tờ khai chính</th><th>Mã</th><th className="num">Phụ lục</th><th className="num">Tờ khai</th><th>Kết quả</th></tr></thead>
        <tbody>{view.reconcile.map(r => <tr key={r.formCodes}><td style={{ whiteSpace: 'normal' }}>{r.label}</td><td>{r.formCodes}</td><td className="num">{r.appendix && formatMoney(r.appendix)}</td><td className="num">{r.form && formatMoney(r.form)}</td>
          <td style={{ color: r.matched ? 'var(--ok)' : 'var(--danger)' }}>{r.matched ? 'Khớp' : r.difference === null ? 'Chưa đủ số để so' : `Lệch ${formatMoney(r.difference)}`}</td></tr>)}</tbody></table></div>}
      {view.sections.map((s, n) => <div key={s.title}>
        <div className="toolbar"><b>{s.title}</b>
          {canExport && !s.blank && <ExportButton fileName={`Du_thao_${view.code.replace(/\W/g, '_')}_${n + 1}`} sheet={view.code.replace(/\W/g, '-').slice(0, 28)} title={`${view.code} ${view.title}`} subtitle={`${view.useLabel}. ${s.title}. ${head}`} disabled={busy}
            columns={exportColumns(s)} rows={appendixRows(s)} fetchRows={async () => appendixRows((await post<View>(`/tax/dossiers/${id}/export-appendix?key=${encodeURIComponent(view.key)}`)).sections[n])} />}</div>
        {s.blank ? <p className="muted">{s.blank}</p> : <Section s={s} />}</div>)}
    </>}
  </section>
}

const exportColumns = (s: AppendixSection) => s.lines.length > 0 ? [{ header: 'Mã', width: 8 }, { header: 'Chỉ tiêu', width: 60 }, { header: 'Số tiền', numeric: true, width: 18 }, { header: 'Ghi chú', width: 50 }]
  : s.columns.map(c => ({ header: /^\d/.test(c.code) ? `[${c.code}] ${c.label}` : c.label, numeric: c.kind !== 'text' && c.kind !== 'flag', width: c.kind === 'text' ? 24 : c.kind === 'money' ? 18 : 10 }))

function Section({ s }: { s: AppendixSection }) {
  if (s.lines.length > 0) return <div className="scroll"><table className="grid"><thead><tr><th>Mã</th><th>Chỉ tiêu</th><th className="num">Số tiền</th><th>Nguồn, ghi chú</th></tr></thead>
    <tbody>{s.lines.map(l => <tr key={l.code}><td>[{l.code}]</td><td style={{ whiteSpace: 'normal', minWidth: 220 }}>{l.label}</td><td className="num">{l.amount === null ? '' : formatMoney(l.amount)}</td><td className="muted" style={{ whiteSpace: 'normal', minWidth: 200 }}>{l.note}</td></tr>)}</tbody></table></div>
  if (s.rows.length === 0) return <p className="muted">Không có dòng nào.</p>
  const right = (c: AppendixColumn) => c.kind !== 'text' && c.kind !== 'flag' ? 'num' : undefined
  return <div className="scroll"><table className="grid">
    <thead><tr>{s.columns.map(c => <th key={c.code} className={right(c)} title={c.note ?? undefined} style={{ whiteSpace: 'normal', minWidth: c.kind === 'count' || c.kind === 'flag' ? 60 : 110, verticalAlign: 'bottom' }}>{c.label}{/^\d/.test(c.code) && <div className="muted">[{c.code}]</div>}</th>)}</tr></thead>
    <tbody>{s.rows.map((r, i) => <tr key={i}>{s.columns.map(c => <td key={c.code} className={right(c)}>{appendixCell(c, r[c.code])}</td>)}</tr>)}</tbody>
    {s.columns.some(c => c.total) && <tfoot><tr>{s.columns.map((c, i) => <td key={c.code} className={right(c)}>{i === 0 ? 'Tổng' : c.total && s.totals[c.total] !== null ? formatMoney(s.totals[c.total]!) : ''}{c.total && <div className="muted">[{c.total}]</div>}</td>)}</tr></tfoot>}
  </table></div>
}

/** Kết quả so từng phụ lục trong tệp XML. */
export function XmlAppendices({ rows }: { rows: XmlAppendix[] }) {
  return <>{rows.map(a => <div key={a.fileName}>
    <h3>Phụ lục {a.code}: {a.differences.length === 0 ? 'không ô nào lệch trong phần so được' : `${a.differences.length} ô lệch`} <span className="muted">({a.fileRows} dòng trong tệp, {a.draftRows} dòng của phần mềm)</span></h3>
    <ul>{a.warnings.map((w, i) => <li key={i}>{w}</li>)}</ul>
    {a.differences.length > 0 && <div className="scroll"><table className="grid"><thead><tr><th>Dòng</th><th>Mã</th><th>Chỉ tiêu</th><th className="num">Phần mềm</th><th className="num">Tệp XML</th><th className="num">Chênh lệch</th></tr></thead>
      <tbody>{a.differences.map((d, i) => <tr key={i}><td>{d.row}</td><td>[{d.code}]</td><td style={{ whiteSpace: 'normal' }}>{d.label}</td><td className="num">{d.draft && formatMoney(d.draft)}</td><td className="num">{d.file && formatMoney(d.file)}</td><td className="num">{formatMoney(d.difference)}</td></tr>)}</tbody></table></div>}
  </div>)}</>
}
