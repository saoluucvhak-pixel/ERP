import { PRODUCT_NAME } from './brand'
import { PrintedAt } from './common'
import { formatDate, formatMoney } from './money'
import { arrangePackage } from './notesdoc'
import { PrintCompany, PrintJob } from './print'
import { cells, hasValue, valueHeaders, type Run } from './reportrun'

interface Note { id: string; section: string; title: string; content: string; version: number; status: string }
export interface PrintedPackage { typeName: string; fromDate: string; toDate: string; runs: Run[]; narratives: Note[]; status: string }

const period = (r: Run) => `Kỳ ${formatDate(r.fromDate)} – ${formatDate(r.toDate)}${r.compareTo ? ` · so sánh ${formatDate(r.compareFrom)} – ${formatDate(r.compareTo)}` : ''}`

function Table({ r }: { r: Run }) {
  return <>
    {r.lines.some(l => l.error) && <p><b>Còn {r.lines.filter(l => l.error).length} chỉ tiêu chưa lập được, để trống trong bảng.</b></p>}
    {!r.verified && <p><i>Mẫu {r.code} chưa được xác minh.</i></p>}
    <table><thead><tr><th>Chỉ tiêu</th><th>Mã số</th><th>Thuyết minh</th>{valueHeaders(r).map(h => <th key={h}>{h}</th>)}</tr></thead>
      <tbody>{r.lines.map(l => <tr key={l.lineNo} style={{ fontWeight: l.bold ? 600 : undefined }}><td style={{ paddingLeft: 6 + 12 * l.indent }}>{l.name}</td>
        <td className="center">{/^H\d+$/.test(l.code) && !hasValue(l) ? '' : l.code}</td><td>{l.note}</td>{cells(r, l).map((v, i) => <td key={i} className="num">{v === null ? '' : formatMoney(v)}</td>)}</tr>)}</tbody></table></>
}

const Signs = () => <div className="signs"><div><b>Người lập</b><br /><i>(Ký, họ tên)</i></div><div><b>Kế toán trưởng</b><br /><i>(Ký, họ tên)</i></div><div><b>Người đại diện theo pháp luật</b><br /><i>(Ký, họ tên, đóng dấu)</i></div></div>

/** Một bản in cho cả bộ (BC06): báo cáo chính, rồi bản thuyết minh có bảng số liệu và phần lời cùng mục đứng cạnh nhau. */
export function PackagePrint({ data, onDone }: { data: PrintedPackage; onDone: () => void }) {
  const doc = arrangePackage(data.runs, data.narratives)
  const foot = <div className="foot">{data.typeName} · {data.status} · In từ {PRODUCT_NAME} lúc <PrintedAt /></div>
  return <PrintJob onDone={onDone}>
    {doc.statements.map(r => <div className="copy" key={r.definitionId}>
      <div><b><PrintCompany /></b></div><h1>{r.name}</h1><div className="center">{r.legalReference ?? r.code}</div><div className="center">{period(r)}</div>
      <Table r={r} /><Signs />{foot}</div>)}
    {doc.notes.length > 0 && <div className="copy">
      <div><b><PrintCompany /></b></div><h1>Bản thuyết minh báo cáo tài chính</h1><div className="center">Kỳ {formatDate(data.fromDate)} – {formatDate(data.toDate)}</div>
      {doc.notes.map(p => <section key={p.part}><h3>{p.part ? `Phần ${p.part}` : 'Nội dung khác'}</h3>
        {p.items.map(i => i.run ? <div key={i.run.definitionId}><h4>{i.run.name}</h4><div>{period(i.run)}</div><Table r={i.run} /></div>
          : <div key={i.narrative.id}><h4>{i.narrative.section}. {i.narrative.title}{i.narrative.status === 'Approved' ? '' : ' (bản nháp, chưa duyệt)'}</h4><p style={{ whiteSpace: 'pre-wrap' }}>{i.narrative.content || '(chưa có nội dung)'}</p></div>)}</section>)}
      <Signs />{foot}</div>}
  </PrintJob>
}
