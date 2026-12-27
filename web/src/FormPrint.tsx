import { Fragment, useState } from 'react'
import { post } from './api'
import { exportText, type Cell, type Column } from './cells'
import { ErrorBox, HeadRows } from './common'
import { exportFileName } from './exportfile'
import { useAction } from './hooks'
import { loadPart } from './loadpart'
import { formatMoney, today } from './money'
import { usePermission } from './perms'
import { PrintJob } from './print'
import type { PrintData } from './printdata'
import { PrintDoc, Signs } from './printdoc'
import { hasLongWord, planTable } from './printlayout'
import { columnLabel } from './tablehead'
import { departmentLine, excelForm, HAND_DATE, voucherHead, WIDE_FORMS, type FormLine, type VoucherForm } from './voucherform'

/** `lead`: chỗ trống ở cuối dòng của mẫu trống là một đường chấm kéo hết dòng. */
const Line = ({ line, lead }: { line: FormLine; lead?: boolean }) => (typeof line === 'string' ? (lead && /…{9,}$/.test(line) ? <p className="lead-dots"><span>{line.replace(/…+$/, '')}</span></p> : <p>{line}</p>) : <p>{line.label}: {line.strong ? <b>{line.value}</b> : line.value}</p>)
const cellText = (v: Cell, c: Column) => (v == null ? '' : c.numeric && v !== 'x' ? formatMoney(v) : exportText(v))

/** Bản in của một chứng từ theo mẫu: bảng rộng thì in ngang rồi mới tách cột, chữ không nhỏ hơn 9 pt. */
export function FormSheet({ form, data }: { form: VoucherForm; data: PrintData }) {
  const layout = data.layout, text = form.tables.map(t => [...t.rows, ...(t.totals ?? [])].map(r => t.columns.map((c, i) => cellText(r[i], c))))
  const plan = (o: typeof layout.orientation) => form.tables.map((t, k) => planTable(t.columns.map(c => ({ header: columnLabel(c), numeric: c.numeric })), text[k], { ...layout, orientation: o }, t.breakAt))
  const asked = layout.orientation === 'auto' && WIDE_FORMS.includes(form.no ?? '') ? 'landscape' : layout.orientation
  const first = plan(asked), landscape = first.some(p => p.orientation === 'landscape') || asked === 'landscape', plans = landscape ? plan('landscape') : first
  const legal = voucherHead(form.no, data.regime), date = <p className="sign-date">{HAND_DATE}</p>
  const lines = (ls: FormLine[] = []) => ls.map((l, i) => <Line key={i} line={l} lead={form.blank} />)
  return <PrintDoc data={data} title={form.title} legal={legal} department={departmentLine(form.no, form.department)} refs={form.refs.map((l, i) => <Line key={i} line={l} />)} sub={<div className="center">{form.date}</div>} stamp={form.stamp} signers={form.signers}
    orientation={landscape ? 'landscape' : 'portrait'} fontSize={Math.min(Number(layout.fontSize), ...plans.map(p => p.fontSize))} note={form.no ? 'dùng cho năm không theo Thông tư 99' : 'Phụ lục I Thông tư 99 không có mẫu này'}
    before={form.signDate && date} tail={<>{lines(form.tail)}{form.tailSigners && <>{date}<Signs signers={form.tailSigners} /></>}</>}>
    {lines(form.lines)}
    {form.unit && <div className="unit">Đơn vị tính tiền: {form.unit}</div>}
    {form.tables.map((t, k) => <Fragment key={k}>
      {k > 0 && <h2>{t.name}</h2>}
      {plans[k].parts.map((part, n) => <table key={n} className={form.blank ? 'by-hand' : undefined}><HeadRows columns={t.columns} part={part} />
        <tbody>{text[k].map((r, j) => <tr key={j} className={j >= t.rows.length ? 'total' : undefined}>{part.map(i => <td key={i} className={r[i] === 'x' ? 'center' : t.columns[i].numeric ? 'num' : hasLongWord(r[i]) ? 'text' : undefined}>{r[i]}</td>)}</tr>)}</tbody></table>)}
    </Fragment>)}
    {lines(form.after)}
  </PrintDoc>
}

export interface LoadedForm { form: VoucherForm; data: PrintData }
/** Nút In và Xuất Excel của một chứng từ. `load` đọc số liệu ngay lúc bấm, nên hai bản luôn là số đang có trên máy chủ. */
export function FormButtons({ load, label, fileName, printLabel = 'In', excelLabel = 'Xuất Excel', sensitive, disabled }: { load: () => Promise<LoadedForm>; label: string; fileName: string; printLabel?: string; excelLabel?: string; sensitive?: boolean; disabled?: boolean }) {
  const [printing, setPrinting] = useState(false), [info, setInfo] = useState('')
  const canExport = usePermission('data.export')
  const { busy, error, run } = useAction()
  const toExcel = () => run(async () => {
    setInfo('')
    const { downloadReport } = await loadPart(import('./xlsx')), { form, data } = await load(), x = excelForm(form, data.regime)
    // Máy chủ kiểm quyền và ghi nhật ký ngay trước khi tạo tệp; bị từ chối thì không có tệp.
    const head = await post<{ companyCode: string; companyName: string; taxCode: string | null }>('/exports', { fileName, sheet: x.sheet, rows: x.rows.length + (x.info.sections ?? []).reduce((n, s) => n + s.rows.length, 0), sensitive })
    const file = exportFileName(head.companyCode, fileName), own = data.facts.company
    downloadReport(file, x.sheet, x.columns, x.rows, { ...x.info, company: own.name, taxCode: own.taxCode, signers: (data.layout.signers ?? form.signers).map(s => s.title), at: new Date().toLocaleString('vi-VN') })
    setInfo(`Đã tạo ${file}.xlsx.`)
  }, { exclusive: true })
  return <>
    <button disabled={disabled || busy} onClick={() => { setInfo(''); setPrinting(true) }}>{printLabel}</button>
    {canExport && <button disabled={disabled || busy} onClick={toExcel}>{excelLabel}</button>}
    {info && !error && <span className="muted" role="status">{info}</span>}
    <ErrorBox error={error} />
    {printing && <PrintJob onDone={() => setPrinting(false)} load={load} label={label}>{d => <FormSheet {...d} />}</PrintJob>}
  </>
}

/** In, xuất một bảng theo tháng: chọn tháng rồi bấm. `load` nhận ngày đầu tháng. */
export function MonthFormButtons({ load, name, ...rest }: { load: (month: string) => Promise<LoadedForm>; /** Tên tệp, thêm tháng phía sau. */ name: string; label: string; printLabel: string; excelLabel: string }) {
  const [month, setMonth] = useState(() => today().slice(0, 7)), ok = /^\d{4}-\d{2}$/.test(month)
  return <><label>Tháng<input type="month" value={month} onChange={e => setMonth(e.target.value)} /></label>
    <FormButtons {...rest} label={`${rest.label} ${month}`} fileName={`${name}_${month}`} disabled={!ok} load={() => load(`${month}-01`)} /></>
}
