import { useEffect, useMemo, useState } from 'react'
import { get, post, put } from './api'
import { ErrorBox, PartnerSelect } from './common'
import { enterMoves } from './enternav'
import { releaseKept, isNumber, runForm, totalOf, type FormDefinition, type FormField, type Row } from './formcalc'
import { FormButtons } from './FormPrint'
import { RecordFile } from './RecordFile'
import { choices } from './active'
import { useAction } from './hooks'
import { ItemSelect } from './ItemSelect'
import { formatDate, formatMoney, today } from './money'
import { MoneyInput, PriceInput } from './MoneyInput'
import { hasPermission } from './perms'
import { loadRecord } from './recordload'
import { blankTyped, choicesOf, fromTyped, isBlankLine, isEditable, toTyped, type FormSetup, type Typed } from './recordinput'
import { RECORD_STATUS, type RecordRow, type RecordView } from './recordforms'
import { QtyInput } from './QtyInput'
import { useFormShortcuts } from './shortcuts'
import { useDraftGuard } from './unsaved'

export interface PayPerson { employeeId: string; gross: string }
interface Line { key: number; v: Typed }
interface Meta { date: string; from: string; to: string; department: string; partnerId: string; voucher: string }
interface Source { values: Row; lines: Row[]; note: string }
const PAGE = 100
let lastKey = 0
const line = (v: Typed): Line => ({ key: ++lastKey, v })

/** Kỳ mặc định: tháng, quý đang chạy; bảng theo khoảng ngày thì từ đầu tháng tới hôm nay. */
function defaultPeriod(def: FormDefinition): { from: string; to: string } {
  const day = today(), [y, m] = day.split('-').map(Number), iso = (month: number, d: number) => new Date(Date.UTC(y, month, d)).toISOString().slice(0, 10)
  if (def.period === 'Range') return { from: iso(m - 1, 1), to: day }
  if (def.period !== 'Quarter') return { from: iso(m - 1, 1), to: iso(m, 0) }
  const q = Math.floor((m - 1) / 3) * 3
  return { from: iso(q, 1), to: iso(q + 3, 0) }
}

/** Biểu mẫu nhập của một chứng từ ghi nhận số liệu, dựng theo khai báo của mẫu. `copy`: lấy nội dung của bản đang mở làm bản mới. */
export function RecordEditor({ def, setup, record, copy, sheet, onChanged, onClose }: { def: FormDefinition; setup: FormSetup; record?: RecordView; copy?: boolean
  /** Bảng lương mà phần chi tiết này thuộc về. */ sheet?: { id: string; people: PayPerson[]; date: string }; onChanged: (message: string, row: RecordRow, close: boolean) => void; onClose: () => void }) {
  const [saved, setSaved] = useState<RecordRow | null>(() => (record && !copy ? record.row : null))
  const [meta, setMeta] = useState<Meta>(() => {
    const p = defaultPeriod(def), r = record?.row
    return { date: r && !copy ? r.recordDate : sheet?.date ?? today(), from: (!copy && r?.periodFrom) || p.from, to: (!copy && r?.periodTo) || p.to, department: r?.department ?? '', partnerId: record?.partnerId ?? '', voucher: (!copy && record?.voucher?.number) || '' }
  })
  const [head, setHead] = useState<Typed>(() => (record ? toTyped(def.header, record.values) : blankTyped(def.header)))
  const [lines, setLines] = useState<Line[]>(() => {
    if (!def.lines.length) return []
    const from = record ? releaseKept(def, record.values, record.lines, setup.decimals).map(l => line(toTyped(def.lines, l))) : []
    const have = new Set(from.map(l => l.v.employee))
    if (sheet) from.push(...sheet.people.filter(p => !have.has(p.employeeId)).map(p => line({ ...blankTyped(def.lines), employee: p.employeeId })))
    return from.length ? from : [line(blankTyped(def.lines))]
  })
  const [server, setServer] = useState<{ values: Row; assets: Record<string, Row> }>(() => record && !copy
    ? { values: Object.fromEntries(def.header.filter(f => f.server).map(f => [f.key, record.values[f.key]])), assets: Object.fromEntries(record.lines.filter(l => l.asset).map(l => [l.asset, { bookCost: l.bookCost, bookWear: l.bookWear }])) } : { values: {}, assets: {} })
  const [page, setPage] = useState(0), [note, setNote] = useState(''), [undo, setUndo] = useState<Line[] | null>(null)
  const { busy, error, run, setError } = useAction()
  const locked = !!saved && saved.status !== 'Draft', readOnly = locked || !hasPermission(def.write)
  const content = (m: Meta, h: Typed, ls: Line[]) => [m, h, ls.map(l => l.v)]
  const [dirty, mark] = useDraftGuard(content(meta, head, lines))

  // Tính thử ngay trên màn; máy chủ tính lại bằng cùng công thức khi lưu.
  const bodyHead = useMemo(() => fromTyped(def.header, head), [def, head]), bodyLines = useMemo(() => lines.map(l => fromTyped(def.lines, l.v)), [def, lines])
  const calc = useMemo(() => {
    const auto = new Set<string>()
    return { ...runForm(def, { ...server.values, ...bodyHead.row }, bodyLines.map(l => ({ ...(l.row.asset ? server.assets[l.row.asset] : {}), ...l.row })), setup.decimals, (set, i) => auto.add(`${i}|${set}`)), auto }
  }, [def, server, bodyHead, bodyLines, setup.decimals])

  // Số lấy từ sổ (số dư quỹ, giá trị tài sản) tải lại khi đổi ngày, tài khoản, loại tiền hoặc tài sản.
  const live = !readOnly && !!def.source && [...def.header, ...def.lines].some(f => f.server)
  const asked = live ? JSON.stringify([meta.date, head.account ?? '', head.currency ?? '', [...new Set(lines.map(l => l.v.asset).filter(Boolean))]]) : ''
  useEffect(() => {
    if (!asked) return
    const [recordDate, account, currency, assets] = JSON.parse(asked) as [string, string, string, string[]]
    if (!recordDate || (!account && !assets.length)) return
    let on = true
    const wait = setTimeout(() => void run(async () => {
      const r = await post<Source>('/form-records/source', { form: def.no, recordDate, values: account ? { account, currency: currency || null } : {}, lines: assets.map(asset => ({ asset })) })
      if (on) { setServer({ values: r.values, assets: Object.fromEntries(r.lines.map(l => [l.asset!, { bookCost: l.bookCost, bookWear: l.bookWear }])) }); setNote(r.note) }
    }), 250)
    return () => { on = false; clearTimeout(wait) }
  }, [asked, def.no, run])

  const changeLine = (key: number, patch: Typed) => setLines(ls => ls.map(l => (l.key === key ? { ...l, v: { ...l.v, ...patch } } : l)))
  const addLine = () => { setLines(ls => [...ls, line(blankTyped(def.lines))]); setPage(Math.floor(lines.length / PAGE)) }
  /** Chọn vật tư thì điền tên, đơn vị tính; tên người dùng đã tự sửa khác danh mục thì giữ. */
  const pickItem = (row: Typed, id: string): Typed => {
    const next = setup.items.find(i => i.id === id), old = setup.items.find(i => i.id === row.item), keep = (key: string, before?: string | null) => !(key in row) || (!!row[key] && row[key] !== (before ?? ''))
    return { ...row, item: id, ...(next && !keep('name', old?.name) ? { name: next.name } : {}), ...(next && !keep('unit', old?.unit) ? { unit: next.unit ?? '' } : {}) }
  }

  const save = (confirm: boolean) => run(async () => {
    const kept = lines.filter(l => !isBlankLine(def.lines, l.v)), bad = [...bodyHead.bad, ...bodyLines.flatMap((l, i) => l.bad.map(b => `${b} (dòng ${i + 1})`))]
    if (bad.length) { setError(new Error(`Số chưa đọc được ở ô: ${bad.slice(0, 5).join(', ')}${bad.length > 5 ? ` và ${bad.length - 5} ô khác` : ''}.`)); return }
    const body = { form: def.no, recordDate: meta.date, periodFrom: def.period ? meta.from : null, periodTo: def.period ? meta.to : null, department: meta.department || null, partnerId: meta.partnerId || null, payrollSheetId: sheet?.id ?? null, voucherNumber: meta.voucher || null,
      values: bodyHead.row, lines: kept.map(l => fromTyped(def.lines, l.v).row), rowVersion: saved?.rowVersion }
    let row = saved ? await put<RecordRow>(`/form-records/${saved.id}`, body) : await post<RecordRow>('/form-records', body)
    // Lưu nháp xong thì đánh dấu ngay: chốt không được vì còn thiếu ô thì bản nháp vẫn còn, sửa rồi chốt lại.
    setSaved(row); mark(content(meta, head, lines)); onChanged(`Đã lưu nháp ${row.number}.`, row, false)
    if (!confirm) return
    row = await post<RecordRow>(`/form-records/${row.id}/confirm`, { rowVersion: row.rowVersion })
    onChanged(`Đã chốt ${row.number}.${['04-TSCĐ', '01-BH'].includes(row.form) ? '' : ' Chứng từ chỉ ghi nhận số liệu, không lập bút toán.'}`, row, true)
  }, { exclusive: true })
  useFormShortcuts({ save: () => save(false), addLine: def.lines.length ? addLine : undefined, busy, off: readOnly })

  const previous = () => run(async () => {
    const r = await post<Source>('/form-records/source', { form: def.no, recordDate: meta.date, periodFrom: meta.from, periodTo: meta.to, partnerId: meta.partnerId || null, values: Object.fromEntries(def.header.filter(f => f.source && bodyHead.row[f.key]).map(f => [f.key, bodyHead.row[f.key]])), lines: [] })
    setNote(r.note)
    if (r.values.prior) setHead(h => ({ ...h, prior: formatMoney(r.values.prior) }))
    if (!r.lines.length) return
    setLines(ls => {
      const next = ls.filter(l => !isBlankLine(def.lines, l.v))
      if (def.no === '02-BH') return next.length ? next.map((l, i) => (i ? l : { ...l, v: { ...l.v, opening: formatMoney(r.lines[0].opening) } })) : [line({ ...blankTyped(def.lines), ...toTyped(def.lines, r.lines[0]) })]
      for (const s of r.lines) {
        const at = next.findIndex(l => (s.item ? l.v.item === s.item : !l.v.item && l.v.name === s.name && l.v.price === formatMoney(s.price)))
        if (at >= 0) next[at] = { ...next[at], v: { ...next[at].v, opening: formatMoney(s.opening) } }; else next.push(line({ ...blankTyped(def.lines), ...toTyped(def.lines, s) }))
      }
      return next
    })
  })
  const fromContract = async (id: string) => run(async () => {
    const c = await get<RecordView>(`/form-records/${id}`), take = ['giverName', 'giverTitle', 'giverOf', 'takerName', 'takerTitle', 'takerOf']
    setHead(h => ({ ...h, ...Object.fromEntries(take.map(k => [k, c.values[k] ?? ''])), contractNo: c.row.number, contractDate: c.row.recordDate, done: c.values.work ?? '', value: formatMoney(c.values.value) }))
    setMeta(m => ({ ...m, department: c.row.department ?? '', partnerId: c.partnerId ?? '' }))
  })

  const foreign = head.currency || null
  const shownNumber = (v: string | null | undefined) => (v ? formatMoney(v) : '')
  /** Một ô: tính được thì hiện số tính, còn lại là ô nhập đúng kiểu. */
  const cell = (f: FormField, typed: Typed, result: Row, auto: boolean, change: (patch: Typed) => void, name: string) => {
    if (!isEditable(f) || (auto && !def.formulas.some(x => x.keep && x.set === f.key))) return <output className={isNumber(f) ? 'num' : undefined} aria-label={name}>{isNumber(f) ? shownNumber(result[f.key]) : result[f.key]}</output>
    const value = typed[f.key] ?? '', set = (e: { target: { value: string } }) => change({ [f.key]: e.target.value }), list = choicesOf(setup, f), hint = auto ? shownNumber(result[f.key]) : undefined
    if (list) return <ItemSelect items={choices(list, value).map(c => ({ ...c, unit: c.unit ?? undefined }))} value={value} ariaLabel={name} disabled={readOnly || (!!sheet && f.key === 'employee')} onChange={id => change(f.type === 'item' ? pickItem(typed, id) : { [f.key]: id })} />
    if (f.type === 'choice') return <select aria-label={name} value={value} onChange={set}>{Object.entries(f.options ?? {}).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select>
    if (f.type === 'currency') return <select aria-label={name} value={value} onChange={set}><option value="">Không (vàng tiền tệ)</option>{setup.currencies.map(c => <option key={c}>{c}</option>)}</select>
    if (f.type === 'date') return <input type="date" aria-label={name} value={value} onChange={set} />
    if (f.type === 'note') return <textarea rows={2} aria-label={name} value={value} onChange={set} style={{ width: '100%' }} />
    if (f.type === 'money') return <MoneyInput aria-label={name} size={13} placeholder={hint} value={value} onChange={set} />
    if (f.type === 'price') return <PriceInput currency={foreign} aria-label={name} size={12} value={value} onChange={set} />
    if (isNumber(f)) return <QtyInput className="num" aria-label={name} size={9} value={value} onChange={set} />
    return <input aria-label={name} size={f.key === 'unit' ? 8 : undefined} value={value} onChange={set} />
  }

  const pages = Math.ceil(lines.length / PAGE), at = Math.min(page, Math.max(0, pages - 1)), gross = new Map(sheet?.people.map(p => [p.employeeId, p.gross]))
  const totals = def.lines.map(f => ((f.type === 'money' && !f.key.endsWith('Wage')) || f.key.endsWith('Hours') ? totalOf(calc.lines, f.key) : null))
  const short = def.header.filter(f => f.type !== 'note'), long = def.header.filter(f => f.type === 'note')
  const people = def.lines.some(f => f.type === 'employee') && !sheet, missing = people ? setup.employees.filter(e => e.isActive !== false && !lines.some(l => l.v.employee === e.id)) : []
  return <section className="panel" data-section="record-editor">
    <div className="toolbar"><h3>{def.name} (mẫu {def.no}){saved ? `: ${saved.number}, ${RECORD_STATUS[saved.status].toLowerCase()}` : copy ? ': bản mới chép từ bản cũ' : ': lập mới'}</h3></div>
    {def.note && <p className="muted">{def.note}</p>}
    {saved?.voidReason && <p>Lý do hủy: {saved.voidReason}</p>}
    <fieldset disabled={readOnly} style={{ border: 0, padding: 0, margin: 0, minWidth: 0 }} onKeyDown={enterMoves}>
      <div className="form-row">
        <label>Ngày lập<input type="date" value={meta.date} onChange={e => setMeta({ ...meta, date: e.target.value })} /></label>
        {def.period && <><label>Kỳ từ ngày<input type="date" value={meta.from} onChange={e => setMeta({ ...meta, from: e.target.value })} /></label><label>Kỳ đến ngày<input type="date" value={meta.to} onChange={e => setMeta({ ...meta, to: e.target.value })} /></label></>}
        {def.department && <label>{def.departmentLabel ?? 'Bộ phận'}{def.departmentRequired && ' *'}<input value={meta.department} onChange={e => setMeta({ ...meta, department: e.target.value })} /></label>}
        {def.partner && <label>{def.partner}{def.partnerRequired && ' *'}<PartnerSelect partners={setup.partners.map(p => ({ ...p, isActive: p.isActive !== false }))} value={meta.partnerId} disabled={readOnly} ariaLabel={def.partner} onChange={partnerId => setMeta(m => ({ ...m, partnerId }))} /></label>}
        {def.voucher && <label>{def.voucherLabel ?? 'Số chứng từ kế toán liên quan'}<input value={meta.voucher} placeholder="Có thể trống" onChange={e => setMeta({ ...meta, voucher: e.target.value })} /></label>}
        {def.from && !readOnly && <ContractPick form={def.from} onPick={fromContract} />}
      </div>
      {short.length > 0 && <div className="form-row">{short.map(f => <label key={f.key} title={f.hint}>{f.label}{f.required && isEditable(f) && ' *'}{cell(f, head, calc.header, calc.auto.has(`-1|@${f.key}`), patch => setHead(h => ({ ...h, ...patch })), f.label)}</label>)}</div>}
      {long.map(f => <label key={f.key} style={{ display: 'block', marginBottom: 8 }}>{f.label}{f.required && ' *'}{cell(f, head, calc.header, false, patch => setHead(h => ({ ...h, ...patch })), f.label)}</label>)}
      {def.lines.length > 0 && <>
        <div className="scroll"><table className="grid keep-first"><thead><tr><th>#</th>{def.lines.map(f => <th key={f.key} className={isNumber(f) ? 'num' : undefined}>{f.label}{f.required && isEditable(f) && ' *'}</th>)}{sheet && <th className="num">Lương gộp của bảng lương</th>}<th /></tr></thead>
          <tbody>{lines.slice(at * PAGE, (at + 1) * PAGE).map((l, k) => { const i = at * PAGE + k; return <tr key={l.key}><td>{i + 1}</td>
            {def.lines.map(f => <td key={f.key} className={isNumber(f) ? 'num' : undefined}>{cell(f, l.v, calc.lines[i], calc.auto.has(`${i}|${f.key}`), patch => changeLine(l.key, patch), `${f.label} dòng ${i + 1}`)}</td>)}
            {sheet && <td className="num">{shownNumber(gross.get(l.v.employee))}</td>}
            <td>{!readOnly && <button aria-label={`Bỏ dòng ${i + 1}`} title="Bỏ dòng" onClick={() => setLines(ls => ls.filter(x => x.key !== l.key))}>✕</button>}</td></tr> })}
            {lines.length === 0 && <tr><td colSpan={def.lines.length + (sheet ? 3 : 2)} className="muted">Chưa có dòng nào.</td></tr>}</tbody>
          {totals.some(Boolean) && <tfoot><tr><td /><td><b>Cộng</b></td>{def.lines.slice(1).map((f, i) => <td key={f.key} className="num"><b>{shownNumber(totals[i + 1])}</b></td>)}{sheet && <td className="num"><b>{shownNumber(totalOf(sheet.people.map(p => ({ gross: p.gross })), 'gross'))}</b></td>}<td /></tr></tfoot>}
        </table></div>
        {pages > 1 && <div className="toolbar"><button disabled={at === 0} onClick={() => setPage(at - 1)}>Trang trước</button><span>Dòng {at * PAGE + 1} đến {Math.min(lines.length, (at + 1) * PAGE)} trong {lines.length}</span><button disabled={at >= pages - 1} onClick={() => setPage(at + 1)}>Trang sau</button></div>}
        {!readOnly && <div className="toolbar"><button onClick={addLine}>Thêm dòng</button>
          {people && missing.length > 0 && <button onClick={() => setLines(ls => [...ls.filter(l => !isBlankLine(def.lines, l.v)), ...missing.map(e => line({ ...blankTyped(def.lines), employee: e.id }))])}>Thêm mọi nhân viên ({missing.length})</button>}
          {def.source && !live && <button disabled={busy} onClick={previous}>Lấy số kỳ trước</button>}
          <RecordFile def={def} setup={setup} header={bodyHead.row} foreign={!!foreign} known={sheet && new Set(sheet.people.map(p => p.employeeId))} onRows={(rows, replace) => {
            setUndo(lines); setPage(0)
            setLines(ls => {
              if (replace) return rows.map(line)
              // Phần chi tiết bảng lương mỗi người một dòng: dòng của tệp ghi vào đúng người đã có trên bảng.
              const kept = ls.filter(l => !isBlankLine(def.lines, l.v)), unique = def.lines.find(f => f.unique)?.key, own = new Set(kept.map(l => (unique ? l.v[unique] : '')))
              return unique ? [...kept.map(l => { const r = rows.find(x => x[unique] === l.v[unique]); return r ? { ...l, v: r } : l }), ...rows.filter(r => !own.has(r[unique])).map(line)] : [...kept, ...rows.map(line)]
            })
          }} />
          {undo && <button onClick={() => { setLines(undo); setUndo(null) }}>Hoàn tác nhập tệp</button>}</div>}
      </>}
    </fieldset>
    {note && <p className="muted" role="status">{note}</p>}
    <ErrorBox error={error} />
    <div className="toolbar">
      {!readOnly && <><button className="primary" disabled={busy} onClick={() => save(false)}>Lưu nháp</button><button disabled={busy} onClick={() => save(true)}>Lưu và chốt</button></>}
      {saved && <FormButtons disabled={dirty} sensitive={def.sensitive} label={`${def.name} ${saved.number}`} fileName={saved.number} load={() => loadRecord(saved.id, sheet?.id)} />}
      {saved && dirty && <span className="muted">Lưu trước khi in.</span>}
      <button disabled={busy} onClick={onClose}>Đóng</button></div>
    {saved && !readOnly && <p className="muted">Ngày lập {formatDate(meta.date)}. Chốt rồi thì không sửa được; ghi sai thì hủy và lập bản mới.</p>}
  </section>
}

/** Chọn hợp đồng giao khoán đã chốt để điền biên bản thanh lý. */
function ContractPick({ form, onPick }: { form: string; onPick: (id: string) => void }) {
  const [rows, setRows] = useState<RecordRow[]>([]), [id, setId] = useState('')
  useEffect(() => { let on = true; get<RecordRow[]>('/form-records?area=payroll&from=1900-01-01&to=2200-12-31').then(r => { if (on) setRows(r.filter(x => x.form === form && x.status === 'Confirmed')) }).catch(() => undefined); return () => { on = false } }, [form])
  return <label>Lấy từ hợp đồng giao khoán đã chốt<ItemSelect ariaLabel="Hợp đồng giao khoán" items={rows.map(r => ({ id: r.id, code: r.number, name: [formatDate(r.recordDate), r.partnerName ?? r.department].filter(Boolean).join(', ') }))} value={id} onChange={v => { setId(v); if (v) onPick(v) }} /></label>
}
