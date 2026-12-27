import type { ReactNode } from 'react'
import { get } from './api'
import { PRODUCT_NAME } from './brand'
import { legalForm, legalHeads, legalRow, lineCode, noteHeads, noteRef, noteViews, plainSource, type FiscalYear, type LegalForm, type LegalHead } from './legalform'
import { formatDate, formatMoney } from './money'
import { arrangePackage } from './notesdoc'
import { PrintJob } from './print'
import { functionalUnit, loadTablePrint, sheetStyle, type PrintData } from './printdata'
import { Signs } from './printdoc'
import { PrintedAt } from './printedat'
import { planTable, STANDARD, type TablePlan } from './printlayout'
import { cells, isAtDate, type Run } from './reportrun'

interface Note { id: string; section: string; title: string; content: string; version: number; status: string }
export interface PrintedPackage { typeName: string; fromDate: string; toDate: string; runs: Run[]; narratives: Note[]; status: string }

/** Báo cáo tình hình tài chính lập tại một ngày; các báo cáo khác lập cho một kỳ. */
const period = (r: Run) => isAtDate(r.code)
  ? `Tại ngày ${formatDate(r.toDate)}${r.compareTo ? ` · so sánh ngày ${formatDate(r.compareTo)}` : ''}`
  : `Từ ngày ${formatDate(r.fromDate)} đến ngày ${formatDate(r.toDate)}${r.compareTo ? ` · so sánh ${formatDate(r.compareFrom)} đến ${formatDate(r.compareTo)}` : ''}`

type Sheet = PrintData & { years: FiscalYear[] }
/** Niên độ dùng để biết nhãn "Số cuối năm", "Năm nay" có đúng với kỳ đang in hay không; không đọc được thì in ngày thật. */
async function loadSheet(): Promise<Sheet> {
  const [data, periods] = await Promise.all([loadTablePrint(), get<{ fiscalYearId: string; startDate: string; endDate: string }[]>('/periods').catch(() => [])])
  const years = new Map<string, FiscalYear>()
  for (const p of periods) { const y = years.get(p.fiscalYearId); years.set(p.fiscalYearId, { start: y && y.start < p.startDate ? y.start : p.startDate, end: y && y.end > p.endDate ? y.end : p.endDate }) }
  return { ...data, years: [...years.values()] }
}

const isNote = (r: Run) => /^B09/i.test(r.code)
interface Grid { heads: LegalHead[]; rows: string[][]; texts: number; plan: TablePlan }
/** Bảng của một mẫu. Mẫu pháp định: chỉ chọn khổ giấy và tách nhóm cột; nhãn, mã số, thứ tự cột giữ theo mẫu. */
function grid(r: Run, f: LegalForm | null, years: FiscalYear[]): Grid {
  // Bảng trong bản thuyết minh không có cột Mã số, Thuyết minh; mã của phần mềm (V1.1) không in.
  const lead = isNote(r) ? ['Chỉ tiêu'] : ['Chỉ tiêu', 'Mã số', 'Thuyết minh'], texts = f?.trialBalance ? 2 : lead.length
  const heads: LegalHead[] = f ? legalHeads(f, r, years) : [...lead, ...noteHeads(r, years)].map(label => ({ label }))
  const rows = r.lines.map(l => (f ? legalRow(f, r, l) : [...[l.name, lineCode(l), noteRef(l.note)].slice(0, texts), ...cells(r, l).map(v => (v === null ? '' : formatMoney(v)))]))
  return { heads, rows, texts, plan: planTable(heads.map((h, i) => ({ header: h.label, numeric: i >= texts })), rows, STANDARD) }
}

function Head2({ part, heads }: { part: number[]; heads: LegalHead[] }) {
  if (!part.some(i => heads[i].group)) return <tr>{part.map(i => <th key={i}>{heads[i].label}</th>)}</tr>
  const runs: { group?: string; at: number; size: number }[] = []
  for (const i of part) { const last = runs.at(-1), group = heads[i].group; if (group && last?.group === group) last.size++; else runs.push({ group, at: i, size: 1 }) }
  return <><tr>{runs.map(g => (g.group ? <th key={g.at} colSpan={g.size}>{g.group}</th> : <th key={g.at} rowSpan={2}>{heads[g.at].label}</th>))}</tr>
    <tr>{part.filter(i => heads[i].group).map(i => <th key={i}>{heads[i].label}</th>)}</tr></>
}

function Tables({ r, unit, g, legal, head }: { r: Run; unit: string; g: Grid; legal: LegalForm | null; head?: ReactNode }) {
  const p = g.plan, name = legal?.trialBalance ? 1 : 0, failed = r.checks.filter(c => !c.passed || c.comparePassed === false)
  return <>
    <div className="lead">{head}
    {r.lines.some(l => l.error) && <p><b>Còn {r.lines.filter(l => l.error).length} chỉ tiêu chưa lập được, để trống trong bảng.</b></p>}
    {!r.verified && <p><i>Mẫu {r.code} chưa được xác minh.</i></p>}
    {failed.length > 0 && <p><b>{failed.length} kiểm tra số liệu không đạt: {failed.map(c => c.message).join('; ')}.</b></p>}
    <div className="unit">Đơn vị tính: {unit}</div></div>
    {p.parts.map((part, k) => <div key={k}>
      {p.parts.length > 1 && <div><i>{legal?.title ?? r.name}, phần cột {k + 1}/{p.parts.length}</i></div>}
      <table><thead><Head2 part={part} heads={g.heads} />{legal && !legal.trialBalance && <tr>{part.map(i => <th key={i} className="no">{i + 1}</th>)}</tr>}</thead>
        <tbody>{r.lines.map((l, n) => <tr key={l.lineNo} style={{ fontWeight: l.bold ? 600 : undefined }}>{part.map(i => <td key={i} className={i === name ? undefined : i < g.texts ? 'center' : 'num'}
          style={i === name ? { paddingLeft: 6 + 12 * l.indent } : undefined}>{g.rows[n][i]}</td>)}</tr>)}</tbody></table></div>)}
  </>
}

const signersOf = (f: LegalForm | null) => (f?.signers ?? ['Người lập', 'Kế toán trưởng', 'Người đại diện theo pháp luật']).map((title, i) => ({ title: title.toUpperCase(), note: i === 2 ? 'Ký, họ tên, đóng dấu' : 'Ký, họ tên' }))
const Close = ({ foot, form }: { foot: ReactNode; form: LegalForm | null }) => <div className="close"><p style={{ textAlign: 'right' }}><i>{form?.dated ?? 'Lập'}, ngày …… tháng …… năm ………</i></p><Signs signers={signersOf(form)} />{foot}</div>

/** Tên pháp nhân lấy từ bản đã chạy hoặc đã chốt. Địa chỉ, mã số thuế chỉ có trong danh mục hiện nay nên chỉ in khi tên chưa đổi. */
function Head({ d, name, form, legal }: { d: PrintData; name: string; form: string; legal?: string | null }) {
  const now = d.facts.company, same = now.name === name
  return <div className="legal"><div><b>{name}</b>{same && now.address && <div>Địa chỉ: {now.address}</div>}{same && now.taxCode && <div>Mã số thuế: {now.taxCode}</div>}</div>
    <div><b>Mẫu số {form}</b>{legal && <div><i>({legal})</i></div>}</div></div>
}

/** Một bản in cho cả bộ (BC06): báo cáo chính, rồi bản thuyết minh có bảng số liệu và phần lời cùng mục đứng cạnh nhau. */
export function PackagePrint({ data, onDone }: { data: PrintedPackage; onDone: () => void }) {
  const doc = arrangePackage(data.runs, data.narratives)
  const foot = <div className="foot">{data.typeName} · {data.status} · In từ {PRODUCT_NAME} lúc <PrintedAt /></div>
  const company = data.runs[0]?.companyName, noteRun = data.runs.find(r => r.code.startsWith('B09'))
  const regime = doc.statements.map(legalForm).find(f => f) ?? null, noteForm = noteRun?.code.replace(/^(B09)(A?)-(DNN|DN)(KLT)?.*/i, (_, b: string, a: string, k: string, z: string) => `${k === 'DN' ? 'B 09' : b}${a.toLowerCase()} - ${k}${z ?? ''}`) ?? 'B09'
  return <PrintJob onDone={onDone} load={loadSheet} label={`${data.typeName}, kỳ ${formatDate(data.fromDate)} – ${formatDate(data.toDate)}`}>{d => <>
    {doc.statements.map(r => { const f = legalForm(r), g = grid(r, f, d.years), p = g.plan; return <div className="copy" key={r.definitionId} style={sheetStyle(STANDARD, p.orientation, p.fontSize)}>
      <Head d={d} name={r.companyName} form={f?.form ?? r.code} legal={f?.law ?? plainSource(r.legalReference)} /><h1>{(f?.title ?? r.name).toUpperCase()}</h1>
      {f?.subtitles.map(s => <div className="center" key={s}>{s}</div>)}<div className="center">{period(r)}</div>
      <Tables r={r} unit={functionalUnit(d)} g={g} legal={f} />
      {r.lines.some(l => l.name.includes('(*)')) && f && <p><i>{f.at ? 'Chỉ tiêu có dấu (*) ghi số âm trong ngoặc đơn.' : '(*) Chỉ áp dụng tại công ty cổ phần.'}</i></p>}
      <Close foot={foot} form={f} /></div> })}
    {doc.notes.length > 0 && <div className="copy" style={sheetStyle(STANDARD, 'portrait')}>
      <Head d={d} name={company ?? d.facts.company.name} form={noteForm} legal={regime?.law ?? plainSource(noteRun?.legalReference)} />
      <h1>BẢN THUYẾT MINH BÁO CÁO TÀI CHÍNH</h1><div className="center">Từ ngày {formatDate(data.fromDate)} đến ngày {formatDate(data.toDate)}</div>
      {doc.notes.map(part => <section key={part.part}><h3>{part.part ? `Phần ${part.part}` : 'Nội dung khác'}</h3>
        {part.items.map(i => { if (!i.run) return <div key={i.narrative.id}><h4>{i.narrative.section}. {i.narrative.title}{i.narrative.status === 'Approved' ? '' : ' (bản nháp, chưa duyệt)'}</h4><p style={{ whiteSpace: 'pre-wrap' }}>{i.narrative.content || '(chưa có nội dung)'}</p></div>
          return <div key={i.run.definitionId}>{noteViews(i.run).map(({ caption, run }, k) => { const g = grid(run, null, d.years)
            return <div key={run.fromDate} style={sheetStyle(STANDARD, g.plan.orientation, g.plan.fontSize)}><Tables r={run} unit={functionalUnit(d)} g={g} legal={null} head={<>{k === 0 && <h4>{i.run.name}</h4>}<div>{caption && <b>{caption}. </b>}{period(run)}</div></>} /></div> })}</div> })}</section>)}
      <Close foot={foot} form={regime} /></div>}
  </>}</PrintJob>
}
