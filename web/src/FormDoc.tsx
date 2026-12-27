import { Fragment, type ReactNode } from 'react'
import { PRODUCT_NAME } from './brand'
import { HeadRows } from './headrows'
import { longDate, sheetStyle, type PrintData } from './printdata'
import { Signs } from './printdoc'
import { PrintedAt } from './printedat'
import { hasLongWord, planTable } from './printlayout'
import { columnLabel, printText } from './tablehead'
import { formLine, formNote, formNumber, totalRow, voucherForm, type FormFill, type FormPart, type FormTable, type VoucherForm } from './voucherforms'

const DOTS = '…………………'
const PERIOD = { ngày: 'Ngày ……… tháng ……… năm …………', tháng: 'Tháng ……… năm …………', quý: 'Quý ……… năm …………' }
/** Tên khóa trong `head` của các ô ở góc phải mẫu. */
const META = { 'Quyển số': 'quyen', Số: 'so', Nợ: 'no', Có: 'co', 'Đơn vị tính': 'dvt' } as const

function dateLine(form: VoucherForm, date: string | null | undefined) {
  if (!form.dated) return null
  if (!date) return PERIOD[form.dated]
  const [y, m] = date.split('-')
  return form.dated === 'ngày' ? longDate(date) : form.dated === 'tháng' ? `Tháng ${m} năm ${y}` : `Quý ${Math.ceil(Number(m) / 3)} năm ${y}`
}

function Line({ text, values }: { text: string; values: NonNullable<FormFill['values']> }) {
  const strong = text.startsWith('# '), pieces = formLine(strong ? text.slice(2) : text, values), fill = pieces.at(-1)?.blank === 'dài'
  const body = pieces.map((p, i) => <Fragment key={i}>{p.value !== undefined ? <b className="filled">{p.value}</b> : p.blank === 'ngày' ? '…… tháng …… năm ………' : p.blank === 'ngắn' ? DOTS : p.blank ? <span className="dots" /> : strong ? <b>{p.text}</b> : p.text}</Fragment>)
  return <p className={fill ? 'fill' : undefined}>{fill ? <><span>{body.slice(0, -1)}</span>{body.at(-1)}</> : body}</p>
}

/** Bảng của mẫu. Quá rộng khổ giấy thì tách nhóm cột như mọi bảng khác, không thu chữ dưới 9 pt. */
function Table({ t, fill, parts }: { t: FormTable; fill: NonNullable<FormFill['tables']>[string] | undefined; parts: number[][] }) {
  const columns = fill?.columns ?? t.columns, rows = fill?.rows ?? (Array.isArray(t.blank) ? t.blank : Array.from({ length: t.blank }, () => []))
  const total = fill?.total ?? totalRow(t, columns, fill ? rows : []), empty = !fill && !Array.isArray(t.blank)
  return <>{t.title && <h2 className="center">{t.title}</h2>}{parts.map((part, k) => <Fragment key={k}>
    {parts.length > 1 && <div className="center"><i>Phần cột {k + 1}/{parts.length}</i></div>}
    <table><HeadRows columns={columns} part={part} />
      <tbody>{[...rows, ...(total ? [total] : [])].map((r, j) => <tr key={j} className={total && j === rows.length ? 'total' : empty ? 'empty' : undefined}>
        {part.map(i => { const v = printText(r[i], columns[i]); return <td key={i} className={v === 'x' ? 'center' : columns[i].numeric ? 'num' : hasLongWord(v) ? 'text' : undefined} style={{ whiteSpace: columns[i].numeric ? undefined : 'pre-wrap', minWidth: columns[i].width ? `${columns[i].width! * 1.8}mm` : undefined }}>{v}</td> })}</tr>)}</tbody></table>
  </Fragment>)}</>
}

/**
 * Một chứng từ theo mẫu Phụ lục I. `fill` để trống là in mẫu trống. Ký hiệu mẫu chỉ in khi năm của ngày lập theo Thông tư 99 và công ty giữ ô ký của mẫu.
 * `stamp`: chứng từ chưa ghi sổ, chưa duyệt, đã đảo; `extra`: dòng thông tin thêm của phần mềm, in trước chỗ ký.
 */
export function FormDoc({ no, data, fill = {}, stamp, extra }: { no: string; data: PrintData; fill?: FormFill; stamp?: string; extra?: ReactNode }) {
  const form = voucherForm(no), { layout } = data, company = data.facts.company, values = fill.values ?? {}, head = fill.head ?? {}
  const base = layout.orientation === 'auto' && form.wide ? { ...layout, orientation: 'landscape' as const } : layout
  const all = [...form.parts, ...(form.tail?.parts ?? [])], tables = all.filter((p): p is FormTable => typeof p !== 'string')
  const plan = (t: FormTable, orientation = base.orientation) => {
    const f = fill.tables?.[t.key], columns = f?.columns ?? t.columns, rows = f?.rows ?? (Array.isArray(t.blank) ? t.blank : []), total = f?.total ?? totalRow(t, columns, rows)
    return planTable(columns.map(c => ({ header: columnLabel(c), numeric: c.numeric })), [...rows, ...(total ? [total] : [])].map(r => columns.map((c, i) => printText(r[i], c))), { ...base, orientation })
  }
  const wide = tables.some(t => plan(t).orientation === 'landscape'), orientation = wide || base.orientation === 'landscape' ? 'landscape' as const : 'portrait' as const
  const plans = new Map(tables.map(t => [t.key, plan(t, orientation)])), font = Math.min(Number(layout.fontSize), ...[...plans.values()].map(p => p.fontSize))
  const number = formNumber(no, data.regime, !!layout.signers)
  const show = (parts: FormPart[]) => parts.map((p, i) => (typeof p === 'string' ? <Line key={i} text={p} values={values} /> : <Table key={i} t={p} fill={fill.tables?.[p.key]} parts={plans.get(p.key)!.parts} />))
  return <>{Array.from({ length: layout.copies }, (_, i) => <div key={i} className={`copy form ${layout.color}`} style={sheetStyle(layout, orientation, font)}>
    <div className="legal"><div className={data.logo ? 'with-logo' : undefined}>{data.logo && <img src={data.logo} alt="" />}<div><b>Đơn vị: {company.name}</b>
      {(layout.showAddress || form.unit === 'Địa chỉ') && <div>Địa chỉ: {company.address || DOTS}</div>}
      {layout.showTaxCode && company.taxCode && <div>Mã số thuế: {company.taxCode}</div>}
      {form.unit === 'Bộ phận' && <div>Bộ phận: {head.bophan || DOTS}</div>}</div></div>
      <div>{number && <><b>{number[0]}</b><div><i>{number[1]}</i></div></>}</div></div>
    <h1>{form.title.toUpperCase()}</h1>
    {form.note && <div className="center"><i>{form.note}</i></div>}
    <div className="meta"><div /><div className="center">{dateLine(form, fill.date) && <i>{dateLine(form, fill.date)}</i>}{layout.copies > 1 && <div>Liên {i + 1}</div>}</div>
      <div>{form.meta.map(m => <div key={m}>{m}: {head[META[m]] ? <b>{head[META[m]]}</b> : '……………'}</div>)}</div></div>
    {stamp && <div className="center"><span className="stamp">{stamp}</span></div>}
    {show(form.parts)}
    {extra}
    <div className="close">{form.signDate && <div className="unit">Ngày …… tháng …… năm …………</div>}<Signs signers={layout.signers ?? form.signers} />
      {form.tail && <>{show(form.tail.parts)}{form.tail.signers && <><div className="unit">Ngày …… tháng …… năm …………</div><Signs signers={form.tail.signers} /></>}</>}
      <div className="foot">{layout.footer && <div>{layout.footer}</div>}{formNote(no, data.regime, !!layout.signers)}In từ {PRODUCT_NAME} lúc <PrintedAt />.
        {data.legacy && ' Tên đơn vị, đối tượng, tài khoản lấy theo danh mục hiện nay vì chứng từ có trước khi phần mềm lưu thông tin in.'}</div></div>
  </div>)}</>
}
