import type { ReactNode } from 'react'
import { PRODUCT_NAME } from './brand'
import { formatDate, formatMoney } from './money'
import { arrangePackage } from './notesdoc'
import { PrintJob } from './print'
import { functionalUnit, loadTablePrint, sheetStyle, type PrintData } from './printdata'
import { Signs } from './printdoc'
import { PrintedAt } from './printedat'
import { planTable, STANDARD, type TablePlan } from './printlayout'
import { cells, hasValue, isAtDate, valueHeaders, type Run, type RunLine } from './reportrun'

interface Note { id: string; section: string; title: string; content: string; version: number; status: string }
export interface PrintedPackage { typeName: string; fromDate: string; toDate: string; runs: Run[]; narratives: Note[]; status: string }

/** Báo cáo tình hình tài chính lập tại một ngày; các báo cáo khác lập cho một kỳ. */
const period = (r: Run) => isAtDate(r.code)
  ? `Tại ngày ${formatDate(r.toDate)}${r.compareTo ? ` · so sánh ngày ${formatDate(r.compareTo)}` : ''}`
  : `Từ ngày ${formatDate(r.fromDate)} đến ngày ${formatDate(r.toDate)}${r.compareTo ? ` · so sánh ${formatDate(r.compareFrom)} đến ${formatDate(r.compareTo)}` : ''}`

const code = (l: RunLine) => (/^H\d+$/.test(l.code) && !hasValue(l) ? '' : l.code)
const text = (r: Run, l: RunLine) => [l.name, code(l), l.note ?? '', ...cells(r, l).map(v => (v === null ? '' : formatMoney(v)))]
/** Mẫu pháp định: chỉ phần mềm chọn khổ giấy và tách nhóm cột; nhãn, mã số, thứ tự cột giữ nguyên theo mẫu. */
const plan = (r: Run): TablePlan => planTable([{ header: 'Chỉ tiêu' }, { header: 'Mã số' }, { header: 'Thuyết minh' }, ...valueHeaders(r).map(header => ({ header, numeric: true }))], r.lines.map(l => text(r, l)), STANDARD)

function Tables({ r, unit, p }: { r: Run; unit: string; p: TablePlan }) {
  const heads = ['Chỉ tiêu', 'Mã số', 'Thuyết minh', ...valueHeaders(r)]
  return <>
    {r.lines.some(l => l.error) && <p><b>Còn {r.lines.filter(l => l.error).length} chỉ tiêu chưa lập được, để trống trong bảng.</b></p>}
    {!r.verified && <p><i>Mẫu {r.code} chưa được xác minh.</i></p>}
    <div className="unit">Đơn vị tính: {unit}</div>
    {p.parts.map((part, k) => <div key={k}>
      {p.parts.length > 1 && <div><i>{r.name}, phần cột {k + 1}/{p.parts.length}</i></div>}
      <table><thead><tr>{part.map(i => <th key={i}>{heads[i]}</th>)}</tr></thead>
        <tbody>{r.lines.map(l => { const row = text(r, l); return <tr key={l.lineNo} style={{ fontWeight: l.bold ? 600 : undefined }}>{part.map(i => <td key={i} className={i === 1 ? 'center' : i > 2 ? 'num' : undefined} style={i === 0 ? { paddingLeft: 6 + 12 * l.indent } : undefined}>{row[i]}</td>)}</tr> })}</tbody></table></div>)}</>
}

const SIGNERS = [{ title: 'Người lập', note: 'Ký, họ tên' }, { title: 'Kế toán trưởng', note: 'Ký, họ tên' }, { title: 'Người đại diện theo pháp luật', note: 'Ký, họ tên, đóng dấu' }]
const Close = ({ foot }: { foot: ReactNode }) => <div className="close"><p style={{ textAlign: 'right' }}><i>Lập, ngày …… tháng …… năm ………</i></p><Signs signers={SIGNERS} />{foot}</div>

/** Tên pháp nhân lấy từ bản đã chạy hoặc đã chốt. Địa chỉ, mã số thuế chỉ có trong danh mục hiện nay nên chỉ in khi tên chưa đổi. */
function Head({ d, name, form, legal }: { d: PrintData; name: string; form: string; legal?: string | null }) {
  const now = d.facts.company, same = now.name === name
  return <div className="legal"><div><b>{name}</b>{same && now.address && <div>Địa chỉ: {now.address}</div>}{same && now.taxCode && <div>Mã số thuế: {now.taxCode}</div>}</div>
    <div><b>Mẫu số {form}</b>{legal && legal !== form && <div>({legal})</div>}</div></div>
}

/** Một bản in cho cả bộ (BC06): báo cáo chính, rồi bản thuyết minh có bảng số liệu và phần lời cùng mục đứng cạnh nhau. */
export function PackagePrint({ data, onDone }: { data: PrintedPackage; onDone: () => void }) {
  const doc = arrangePackage(data.runs, data.narratives)
  const foot = <div className="foot">{data.typeName} · {data.status} · In từ {PRODUCT_NAME} lúc <PrintedAt /></div>
  const company = data.runs[0]?.companyName, noteRun = data.runs.find(r => r.code.startsWith('B09'))
  return <PrintJob onDone={onDone} load={loadTablePrint} label={`${data.typeName}, kỳ ${formatDate(data.fromDate)} – ${formatDate(data.toDate)}`}>{d => <>
    {doc.statements.map(r => { const p = plan(r); return <div className="copy" key={r.definitionId} style={sheetStyle(STANDARD, p.orientation, p.fontSize)}>
      <Head d={d} name={r.companyName} form={r.code} legal={r.legalReference} /><h1>{r.name}</h1><div className="center">{period(r)}</div>
      <Tables r={r} unit={functionalUnit(d)} p={p} /><Close foot={foot} /></div> })}
    {doc.notes.length > 0 && <div className="copy" style={sheetStyle(STANDARD, 'portrait')}>
      <Head d={d} name={company ?? d.facts.company.name} form={noteRun ? noteRun.code.replace(/^(B09-DNN|B09-DN(?:KLT)?).*/, '$1') : 'B09'} legal={noteRun?.legalReference} />
      <h1>Bản thuyết minh báo cáo tài chính</h1><div className="center">Từ ngày {formatDate(data.fromDate)} đến ngày {formatDate(data.toDate)}</div>
      {doc.notes.map(part => <section key={part.part}><h3>{part.part ? `Phần ${part.part}` : 'Nội dung khác'}</h3>
        {part.items.map(i => { if (!i.run) return <div key={i.narrative.id}><h4>{i.narrative.section}. {i.narrative.title}{i.narrative.status === 'Approved' ? '' : ' (bản nháp, chưa duyệt)'}</h4><p style={{ whiteSpace: 'pre-wrap' }}>{i.narrative.content || '(chưa có nội dung)'}</p></div>
          const p = plan(i.run); return <div key={i.run.definitionId} style={sheetStyle(STANDARD, p.orientation, p.fontSize)}><h4>{i.run.name}</h4><div>{period(i.run)}</div><Tables r={i.run} unit={functionalUnit(d)} p={p} /></div> })}</section>)}
      <Close foot={foot} /></div>}
  </>}</PrintJob>
}
