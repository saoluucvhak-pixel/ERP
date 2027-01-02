import { retriable } from './retry'
import { navStore } from './nav'
import { useAction } from './hooks'
import { choices } from './active'
import { ItemSelect } from './ItemSelect'
import { PRODUCT_NAME } from './brand'
import { confirmDiscard } from './unsaved'
import { Component, createContext, useContext, useEffect, useRef, useState, type ReactNode } from 'react'
import { createPortal } from 'react-dom'
import type { Done, Info } from './done'
import { usePermission } from './perms'
import { setupFix } from './rolehints'
import { ApiError, UncertainError, UNCERTAIN_CODE, post, hasPendingWrite, pendingWrites, pendingReviewNeeded, acknowledgePendingReview, retryPendingWrite, type Account, type Partner } from './api'
import { formatMoney } from './money'
import { PrintJob } from './print'
import { loadTablePrint, sheetStyle } from './printdata'
import { LegalHead, Signs } from './printdoc'
import { PrintedAt } from './printedat'
import { hasLongWord, planTable, type TablePlan } from './printlayout'
import { exportFileName } from './exportfile'
import { dateColumn, exportText, type Cell, type Column, type Section } from './cells'
import { columnLabel, headRows } from './tablehead'
import { BOOK_SIGNERS, formLines, formParts, type Book } from './bookform'
import { loadPart } from './loadpart'

/**
 * Thanh trạng thái của chứng từ (kiểu Odoo): các bước theo thứ tự, bước hiện tại tô đậm, các bước đã qua đánh dấu; trạng thái dừng ngoài luồng
 * (đã đảo, đã hủy) hiện thành một bước đỏ ở cuối. Nút hành động của luồng (gửi duyệt, duyệt, ghi sổ…) đặt ở bên phải qua children.
 */
export function StatusBar({ steps, current, stopped, children }: { steps: { key: string; label: string }[]; current: string; stopped?: Record<string, string>; children?: ReactNode }) {
  const idx = steps.findIndex(s => s.key === current)
  return (
    <div className="statusbar" role="group" aria-label="Trạng thái chứng từ">
      {steps.map((s, i) => <span key={s.key} className={`step${stopped?.[current] ? (i < steps.length ? ' done' : '') : i < idx ? ' done' : i === idx ? ' current' : ''}`} aria-current={i === idx ? 'step' : undefined}>{s.label}</span>)}
      {stopped?.[current] && <span className="step stopped" aria-current="step">{stopped[current]}</span>}
      {children && <span className="actions">{children}</span>}
    </div>
  )
}

export interface FlowStep { label: string; journal: boolean; screen?: string; note?: string; count?: string | null }

/** Dải các khâu của một chu trình (tệp phân tích ERP, mục V): khâu nào ghi Nhật ký, bấm để sang màn hình của khâu, số chứng từ đang chờ ở khâu. */
export function FlowStrip({ steps }: { steps: FlowStep[] }) {
  return (
    <div className="panel" style={{ display: 'flex', gap: 6, flexWrap: 'wrap', alignItems: 'stretch' }}>
      {steps.map((st, i) => (
        <div key={st.label} style={{ flex: '1 1 140px', border: '1px solid var(--line)', borderRadius: 6, padding: '6px 8px', cursor: st.screen ? 'pointer' : undefined }} onClick={() => st.screen && navStore.go?.(st.screen)}>
          <div style={{ fontWeight: 600 }}>{i + 1}. {st.label}</div>
          <div className="muted">{st.note ?? (st.journal ? 'ghi Nhật ký' : 'không ghi Nhật ký')}</div>
          {st.count != null && <div>{st.count}</div>}
        </div>))}
    </div>
  )
}

export interface TableData { rows: Cell[][]; totals?: Cell[][]; /** Bảng phụ tải cùng lúc với bảng chính; không có thì dùng `sections` khai ở nút. */ sections?: Section[]
  /** Cảnh báo biết được lúc tải (ví dụ còn mục thiếu dòng), ghi thêm sau `warnings` của nút. */ warnings?: string[]
  /** Bảng chưa đủ dòng: không in, không ghi chỗ ký xác nhận. */ unsigned?: boolean }

/**
 * Nút "Xuất Excel" và "In" của một bảng. Hai nút dùng cùng một tập dòng, tên công ty, kỳ và cảnh báo.
 * `rows` là các dòng đang có trên màn. Danh sách phân trang phải truyền `load` để lấy đủ mọi trang, kèm `count` là số dòng của cả tập (hiện cạnh nút).
 */
export function ExportButton({ fileName, sheet, columns, rows, dataRows, disabled, title, subtitle, fetchRows, load, count, chosen, totals, warnings, status, sensitive, company, sections, after, form, showCurrency }:
  { fileName: string; sheet: string; columns: Column[]; rows: Cell[][]; dataRows?: Cell[][]; showCurrency?: boolean; disabled?: boolean; title?: string; subtitle?: string
    /** Chỉ cho Excel: lấy dòng từ máy chủ ngay lúc xuất (tệp chuyển tiền, dự thảo tờ khai): bị từ chối thì không có tệp. */ fetchRows?: () => Promise<Cell[][]>
    /** Lấy đủ dòng cho cả Excel và In. */ load?: () => Promise<TableData>; count?: number
    /** Bảng gồm các dòng người dùng đã đánh dấu: ghi rõ trên nút để không nhầm với cả danh sách. */ chosen?: boolean
    /** Dòng cộng: in đậm ở bản trình bày, không lẫn vào trang dữ liệu. */ totals?: Cell[][]
    /** Điều người đọc phải biết trước khi dùng số; ghi vào cả tệp lẫn bản in. */ warnings?: string[]
    /** Bảng phụ (loại trừ, làm tròn, đối chiếu…): trang riêng trong Excel, in tiếp sau bảng chính. */ sections?: Section[]
    /** Các dòng chữ ở cuối mẫu, sau bảng và bảng phụ, trước chỗ ký. */ after?: string[]
    /** Trạng thái ghi ở cuối tên tệp (nháp, đã chốt). */ status?: string
    /** Sổ theo mẫu pháp định: ký hiệu mẫu và văn bản ban hành ở góc phải, người ký theo mẫu. */ form?: string[] | null
    /** Bảng có lương, thu nhập từng người. */ sensitive?: boolean
    /** Tên pháp nhân của bản đã chốt; bỏ trống thì lấy tên hiện nay từ máy chủ. */ company?: string }) {
  const [printing, setPrinting] = useState<React.ReactNode>(null)
  const [info, setInfo] = useState('')
  const canExport = usePermission('data.export')   // quyền xuất dữ liệu; In vẫn dùng được (bản in chính thức)
  const { busy, error, run } = useAction()
  const n = count ?? (rows.length || sections?.reduce((sum, s) => sum + s.rows.length, 0) || 0), name = title ?? sheet, period = subtitle ?? fileName.replace(/_/g, ' '), what = chosen ? ` ${n} dòng đã chọn` : ''
  // Tải đủ dòng trước, rồi máy chủ kiểm quyền và ghi nhật ký ngay trước khi tạo tệp; bị từ chối, đổi công ty hoặc mất kết nối thì không có tệp.
  const exportXlsx = () => run(async () => {
    setInfo('')
    const { downloadReport } = await loadPart(import('./xlsx'))   // tải trước khi xin phép, để tải hỏng thì máy chủ không ghi nhật ký một lần xuất không có tệp
    const d = load ? await load() : { rows: fetchRows ? await fetchRows() : rows, totals }
    const head = await post<{ companyCode: string; companyName: string; taxCode: string | null; functionalCurrency: string }>('/exports', { fileName, sheet, rows: d.rows.length + (d.sections ?? sections ?? []).reduce((n, s) => n + s.rows.length, 0), sensitive })
    const file = exportFileName(head.companyCode, fileName, status)
    downloadReport(file, sheet, columns, d.rows, { company: company ?? head.companyName, taxCode: head.taxCode, dataRows, title: name, subtitle: period + (showCurrency || (form && formParts(form).money) ? ` · Đơn vị tính: ${head.functionalCurrency}` : ''), warnings: [...(warnings ?? []), ...(d.warnings ?? [])], totals: d.totals, signers: d.unsigned ? [] : form ? BOOK_SIGNERS.map(s => s.title) : ['Người lập biểu', 'Kế toán trưởng', 'Giám đốc'], form: form ?? undefined, at: new Date().toLocaleString('vi-VN'), sections: d.sections ?? sections, after })
    const extra = (d.sections ?? sections ?? []).reduce((sum, s) => sum + s.rows.length, 0)
    setInfo(`Đã tạo ${file}.xlsx, ${d.rows.length + extra} dòng${extra ? ` (${d.rows.length} chính, ${extra} phụ)` : ''}.`)
  }, { exclusive: true })
  const print = () => run(async () => {
    setInfo('')
    const d = load ? await load() : { rows, totals }
    const printing: TableData = (fetchRows && !load ? { ...d, unsigned: true, warnings: ['Bản xem trước theo dữ liệu trên màn hình. Hãy kiểm tra lại trước khi phát hành.'] } : d)
    setPrinting(<TablePrint showCurrency={showCurrency} form={form} company={company} title={name} subtitle={period} warnings={[...(warnings ?? []), ...(printing.warnings ?? [])]} columns={columns} data={printing} sections={printing.sections ?? sections} after={after} onDone={() => setPrinting(null)} />)
  }, { exclusive: true })
  return <>
    {canExport && <button disabled={disabled || busy || n === 0} onClick={exportXlsx}>Xuất Excel{what}</button>}
    <button disabled={disabled || busy || n === 0} onClick={print} title="In bản có tên công ty, tiêu đề, chỗ ký">In{what}</button>
    {!chosen && count !== undefined && count > 0 && <span className="muted">{count} dòng</span>}
    {printing}
    {info && !error && <span className="muted" role="status">{info}</span>}
    <ErrorBox error={error} />
  </>
}

export function DoneMsg({ done: info }: { done: Info }) {
  const done = typeof info === 'string' ? { text: info } as Done : info
  if (!done?.text) return null
  return <div className="msg ok" role="status">{done.text}{done.links?.map(l => <button key={l.label} className="link" style={{ marginLeft: 8 }} onClick={() => navStore.go?.(l.screen, l.kind, l.intent)}>{l.label}</button>)}</div>
}

/** Mẫu sổ đánh dấu x ở ô không ghi số. */
const printText = (v: Cell, c: Column) => (v == null ? '' : c.numeric && v !== 'x' ? formatMoney(v) : dateColumn(c) ? exportText(v) : v)
/** Bảng số liệu trên giấy: khổ và cỡ chữ theo bề rộng bảng, quá rộng thì tách nhóm cột và lặp cột khóa. Dòng cộng chỉ in ở cuối; bảng phụ in sau bảng chính; ô ký ở cuối cùng. */
function TablePrint({ showCurrency, form, company, title, subtitle, warnings, columns, data, sections = [], after = [], onDone }: { showCurrency?: boolean; form?: string[] | null; company?: string; title: string; subtitle: string; warnings?: string[]; columns: Column[]; data: TableData; sections?: Section[]; after?: string[]; onDone: () => void }) {
  return <PrintJob onDone={onDone} load={loadTablePrint} label={title}>{d => {
    const head = company ? { name: company, taxCode: null, address: null } : d.facts.company
    let main: TablePlan['orientation'] | undefined   // bảng phụ theo khổ của bảng chính để in nối tiếp, không bỏ trống nửa trang
    const sheets = [{ name: '', columns, ...data }, ...sections].flatMap(t => {
      const all = [...t.rows, ...(t.totals ?? [])].map(r => t.columns.map((c, i) => printText(r[i], c))), plan = planTable(t.columns.map(c => ({ header: columnLabel(c), numeric: c.numeric })), all, main ? { ...d.layout, orientation: main } : d.layout)
      main ??= plan.orientation
      return plan.parts.map((part, k) => ({ t, all, plan, part, k }))
    })
    return sheets.map(({ t, all, plan, part, k }, at) => <div key={at} className={`${t.name && k === 0 ? 'part' : 'copy'} ${d.layout.color}`} style={sheetStyle(d.layout, plan.orientation, plan.fontSize)}>
      {!t.name && (form ? <div className="legal"><LegalHead company={head} layout={d.layout} logo={d.logo} /><div><b>{form[0]}</b>{form.slice(1).map(x => <div key={x}><i>{x}</i></div>)}</div></div> : <LegalHead company={head} layout={d.layout} logo={d.logo} />)}
      {t.name ? <h2>{t.name}</h2> : <><h1>{title.toUpperCase()}</h1>{subtitle.split('\n').map(x => <div key={x} className="center">{x}</div>)}</>}
      {at === 0 && warnings?.map(w => <div key={w} className="center"><b>Lưu ý: {w}</b></div>)}
      {plan.parts.length > 1 && <div className="center"><i>Phần cột {k + 1}/{plan.parts.length}. Bảng rộng nên tách cột, ghép các phần theo {part.filter(i => plan.parts.every(p => p.includes(i))).map(i => `"${t.columns[i].header}"`).join(' và ')}.</i></div>}
      {(showCurrency || (form && formParts(form).money)) && <div className="unit">Đơn vị tính: {d.functionalCurrency}</div>}
      <table>
        <HeadRows columns={t.columns} part={part} />
        <tbody>{all.map((r, j) => <tr key={j} className={j >= t.rows.length ? 'total' : undefined}>{part.map(i => <td key={i} className={r[i] === 'x' ? 'center' : t.columns[i].numeric ? 'num' : hasLongWord(r[i]) ? 'text' : undefined} style={{ whiteSpace: t.columns[i].numeric ? undefined : 'pre-wrap' }}>{r[i]}</td>)}</tr>)}
          {all.length === 0 && <tr><td colSpan={part.length} className="center">Không có dòng nào.</td></tr>}</tbody>
      </table>
      {at === sheets.length - 1 && after.map(x => <div key={x}>{x}</div>)}
      <div className="close">{at === sheets.length - 1 && form && <>{formParts(form).pages && <><div>- Sổ này có …… trang, đánh số từ trang 01 đến trang ……</div><div>- Ngày mở sổ: ………………</div></>}<div style={{ textAlign: 'right' }}><i>Ngày …… tháng …… năm …………</i></div></>}
      {at === sheets.length - 1 && !data.unsigned && <Signs signers={form ? BOOK_SIGNERS : d.layout.signers ?? TABLE_SIGNERS} />}
      {(at === sheets.length - 1 || (!t.name && !form)) && <div className="foot">{d.layout.footer && <div>{d.layout.footer}</div>}{PRODUCT_NAME} · {data.rows.length} dòng · in lúc <PrintedAt />.{!form && ' Mẫu in nội bộ, không phải mẫu sổ hay báo cáo pháp định.'}</div>}</div>
    </div>)
  }}</PrintJob>
}
export function HeadRows({ columns, part }: { columns: Column[]; part?: number[] }) {
  const h = headRows(columns, part)
  return <thead>
    {h.rows.map((row, k) => <tr key={k}>{row.map(c => <th key={c.at} colSpan={c.span} rowSpan={c.down} className={k + c.down < h.rows.length ? 'group' : undefined}>{c.text}</th>)}</tr>)}
    {h.letters.length > 0 && <tr>{h.letters.map((s, i) => <th key={i} className="no">{s}</th>)}</tr>}
  </thead>
}

/** Sổ theo mẫu trên màn hình: cùng cột, cùng dòng với bản in và tệp Excel. `extra` là các cột chỉ có trên màn hình (nút, đơn vị quy đổi). */
export function BookTable({ book, extra = [], onRow }: { book: Book; extra?: { header: string; cell: (source: number) => ReactNode }[]; onRow?: (source: number) => void }) {
  const columns = [...book.columns, ...extra.map(e => ({ header: e.header, letter: '' }))]
  const cell = (v: Cell, c: Column, i: number) => <td key={i} className={v === 'x' ? 'center' : c.numeric ? 'num' : undefined}>{printText(v, c)}</td>
  return <>
    {book.warnings.map(w => <div key={w} className="msg">{w}</div>)}
    <div className="scroll"><table className="grid book">
      <HeadRows columns={columns} />
      <tbody>{book.rows.map((r, j) => { const at = book.source[j]
        return <tr key={j} className={onRow && at !== null ? 'clickable' : undefined} onClick={onRow && at !== null ? () => onRow(at) : undefined}>{book.columns.map((c, i) => cell(r[i], c, i))}{extra.map(e => <td key={e.header}>{at !== null && e.cell(at)}</td>)}</tr> })}</tbody>
      <tfoot>{book.totals.map((r, j) => <tr key={j}>{book.columns.map((c, i) => cell(r[i], c, i))}{extra.map(e => <td key={e.header} />)}</tr>)}</tfoot>
    </table></div>
    {book.sections?.map(s => <div key={s.name}><h4>{s.name}</h4><div className="scroll"><table className="grid book"><HeadRows columns={s.columns} />
      <tbody>{s.rows.map((r, j) => <tr key={j}>{s.columns.map((c, i) => cell(r[i], c, i))}</tr>)}</tbody></table></div></div>)}
    {book.after?.map(x => <p key={x}>{x}</p>)}
  </>
}

/** Nút Xuất Excel và In của một sổ theo mẫu. */
export const BookExport = ({ book, fileName, sheet, regime, disabled }: { book: Book; fileName: string; sheet: string; regime: string | null | undefined; disabled?: boolean }) =>
  <ExportButton fileName={fileName} sheet={sheet} title={book.title} subtitle={book.lines.join('\n')} columns={book.columns} rows={book.rows} totals={book.totals} warnings={book.warnings} sections={book.sections} after={book.after} form={formLines(book.no, regime)} disabled={disabled} />

const TABLE_SIGNERS = [{ title: 'Người lập biểu', note: 'Ký, họ tên' }, { title: 'Kế toán trưởng', note: 'Ký, họ tên' }, { title: 'Giám đốc', note: 'Ký, họ tên, đóng dấu' }]

const Dismiss = createContext<{ current: () => void }>({ current: () => {} })
/** Nút Đóng ở chân hộp thoại: hỏi trước khi bỏ nội dung đang nhập, giống Esc và nút ✕. */
export function ModalClose({ disabled }: { disabled?: boolean }) {
  const dismiss = useContext(Dismiss)
  return <button disabled={disabled} onClick={() => dismiss.current()}>Đóng</button>
}

/** Modal dialog: Esc or the backdrop closes it (unless busy); focus moves into it and Tab stays inside it; Enter in a field runs onSubmit (pass it only when the form is valid). */
export function Modal({ title, onClose, children, footer, busy, onSubmit, quick, dirty }: { title: string; onClose: () => void; children: ReactNode; footer?: ReactNode; busy?: boolean; onSubmit?: () => void; quick?: boolean
  /** Màn gọi tự biết hộp đang nhập dở hay không (kể cả ô chọn, dòng thêm bớt); không truyền thì hộp chỉ biết là đã gõ chữ. */ dirty?: boolean }) {
  const [box, setBox] = useState<HTMLDivElement | null>(null)
  const latest = useRef({ onClose, busy, onSubmit })
  useEffect(() => { latest.current = { onClose, busy, onSubmit } })
  const typed = useRef(false)   // đã gõ gì trong hộp: Esc, ✕ hoặc bấm ra ngoài phải hỏi trước khi bỏ
  const dismiss = useRef(() => {})
  useEffect(() => { dismiss.current = async () => { if (!latest.current.busy && await confirmDiscard(!quick && (dirty ?? typed.current))) latest.current.onClose() } })
  useEffect(() => {
    if (!box) return
    const focusable = () => [...box.querySelectorAll<HTMLElement>('input, select, textarea, button')].filter(el => !(el as HTMLButtonElement).disabled)
    const back = document.activeElement as HTMLElement | null
    // Hộp chỉ có câu hỏi: đặt con trỏ vào nút đầu ở chân hộp (nút thôi), để Enter không bấm lại nút nằm phía sau.
    ;(focusable().find(el => el.tagName !== 'BUTTON') ?? box.querySelector<HTMLElement>('footer button:not(:disabled)'))?.focus()
    const onKey = (e: KeyboardEvent) => {
      if ([...document.querySelectorAll('.modal')].at(-1) !== box) return   // hộp khác đang nằm trên: chỉ hộp trên cùng nhận phím
      if (e.key === 'Escape') { e.preventDefault(); dismiss.current(); return }
      const t = e.target as HTMLInputElement
      // Ô chọn có tìm: Enter là nhận dòng đang sáng, không phải lưu hộp.
      if (e.key === 'Enter' && t.tagName === 'INPUT' && t.type !== 'checkbox' && t.getAttribute('role') !== 'combobox' && box.contains(t) && !latest.current.busy && latest.current.onSubmit) {
        e.preventDefault(); latest.current.onSubmit()
      }
      if (e.key !== 'Tab') return
      const els = focusable()
      if (els.length === 0) return
      const i = els.indexOf(document.activeElement as HTMLElement)
      if (e.shiftKey && i <= 0) { e.preventDefault(); els[els.length - 1].focus() }
      else if (!e.shiftKey && (i === -1 || i === els.length - 1)) { e.preventDefault(); els[0].focus() }
    }
    window.addEventListener('keydown', onKey)
    return () => { window.removeEventListener('keydown', onKey); back?.focus?.() }
  }, [box])
  return createPortal(
    <div className="modal-backdrop" onMouseDown={e => { if (e.target === e.currentTarget) dismiss.current() }}>
      <div className="modal" role="dialog" aria-modal="true" aria-label={title} ref={setBox} onInput={e => { const t = e.target as HTMLInputElement; if (t.tagName === 'TEXTAREA' || t.tagName === 'INPUT' && !['checkbox', 'radio', 'search', 'file'].includes(t.type)) typed.current = true }}>
        <header><h3>{title}</h3><button className="tree-toggle" aria-label="Đóng" disabled={busy} onClick={() => dismiss.current()}>✕</button></header>
        <div className="modal-body">{children}</div>
        {footer && <footer><Dismiss value={dismiss}>{footer}</Dismiss></footer>}
      </div>
    </div>, document.body)
}

/** Lỗi vì công ty chưa khai thiết lập: nút mở đúng chỗ khai, hoặc nói rõ cần nhờ ai. */
function SetupFix({ code }: { code: string }) {
  const tab = setupFix(code), may = usePermission('config.manage')
  if (!tab || !navStore.go) return null
  return <div style={{ marginTop: 6 }}>{may ? <button onClick={() => navStore.go?.('setup', undefined, { setupTab: tab })}>Mở chỗ khai</button> : 'Việc này cần người có quyền Thiết lập hệ thống.'}</div>
}

/** Lời chỉ dẫn ở màn chỉ hiện số liệu sau khi bấm Xem, để màn mới mở hoặc vừa đổi điều kiện không trống trơn. `need`: ô phải chọn trước. */
export function ShowHint({ shown, need }: { shown: unknown; need?: string | false }) {
  return shown ? null : <p className="muted show-hint">{need ? `Chọn ${need}, rồi bấm Xem.` : 'Chọn điều kiện ở trên, rồi bấm Xem.'}</p>
}

/** `retry`: tải lại danh sách hoặc màn khi lỗi đọc (mất mạng, máy chủ bận); chỉ hiện nút với lỗi thử lại có thể hết. Không dùng cho thao tác ghi. */
export function ErrorBox({ error, retry }: { error: unknown; retry?: () => unknown }) {
  if (!error) return null
  const again = retry && retriable(error) ? <div style={{ marginTop: 6 }}><button type="button" onClick={() => retry()}>Thử lại</button></div> : null
  if (error instanceof ApiError && error.code === UNCERTAIN_CODE)
    return (
      <div className="msg error" role="alert">
        <strong>Kết quả chưa xác định</strong>: {error.message}
        {hasPendingWrite() && <div style={{ marginTop: 6 }}><button onClick={async () => {
          try { await retryPendingWrite(error instanceof UncertainError ? error.opId : undefined); alert('Máy chủ đã xác nhận thao tác (không ghi trùng). Trang sẽ tải lại để hiện dữ liệu mới.'); window.location.reload() }
          catch (e) { alert(e instanceof Error ? e.message : String(e)) }
        }}>Thử lại an toàn</button></div>}
      </div>
    )
  if (error instanceof ApiError)
    return (
      <div className="msg error" role="alert">
        {error.message}
        {error.errors.length > 1 && (
          <ul>{error.errors.map((e, i) => <li key={i}>{e.lineNo ? `Dòng ${e.lineNo}: ` : ''}{e.message}</li>)}</ul>
        )}
        <SetupFix code={error.code} />
        {again}
        {error.code && <div className="muted" style={{ marginTop: 4, fontSize: 12 }}>Mã lỗi: {error.code}</div>}
      </div>
    )
  return <div className="msg error" role="alert">{String(error)}{again}</div>
}

/**
 * Thao tác ghi mất kết nối chưa biết đã lưu hay chưa (kể cả sau khi tải lại trang): luôn hiện một dòng nhắc kèm nút thử lại an toàn (cùng khóa chống trùng, không ghi trùng),
 * để người dùng không phải nhập lại và vô tình tạo chứng từ thứ hai.
 */
export function PendingBanner() {
  const [n, setN] = useState(() => pendingWrites().length)
  const [review, setReview] = useState(pendingReviewNeeded)
  const [busy, setBusy] = useState(false)
  const [msg, setMsg] = useState('')
  useEffect(() => {
    const h = () => { setN(pendingWrites().length); setReview(pendingReviewNeeded()); setMsg('') }
    window.addEventListener('hak-pending', h)
    return () => window.removeEventListener('hak-pending', h)
  }, [])
  if (n === 0 && !review && !msg) return null
  return (
    <div className={`msg ${n || review ? 'error' : 'ok'}`} role="alert">
      {review && <p>Có thao tác ở phiên trước cần đối chiếu. Đăng nhập đúng tài khoản, mở đúng công ty và kiểm tra danh sách chứng từ trước khi nhập lại. <button onClick={acknowledgePendingReview}>Đã đọc nhắc nhở</button></p>}
      {n > 0 ? <><strong>{n} thao tác chưa xác định</strong> (mất kết nối khi đang ghi, có thể đã được lưu). </> : null}{msg}
      {n > 0 && <button disabled={busy} style={{ marginLeft: 8 }} onClick={async () => {
        setBusy(true)
        try { const confirmed = await retryPendingWrite(); setMsg(confirmed ? 'Máy chủ đã xác nhận thao tác (không ghi trùng). Mở lại danh sách để thấy dữ liệu mới.' : 'Ngữ cảnh đã đổi; chưa gửi lại thao tác.') } catch (e) { setMsg(e instanceof Error ? e.message : String(e)) }
        finally { setN(pendingWrites().length); setReview(pendingReviewNeeded()); setBusy(false) }
      }}>Thử lại an toàn</button>}
    </div>
  )
}

/** Lỗi không bắt được khi dựng giao diện không làm trắng cả màn hình: hiện thông báo và cho tải lại. */
export class ErrorBoundary extends Component<{ children: ReactNode }, { failed: Error | null }> {
  state: { failed: Error | null } = { failed: null }
  static getDerivedStateFromError(failed: Error) { return { failed } }
  render() {
    if (!this.state.failed) return this.props.children
    return (
      <div className="panel" style={{ margin: 24 }}>
        <h2>Màn hình gặp lỗi</h2>
        <p>Dữ liệu đã ghi sổ không bị ảnh hưởng. Chi tiết kỹ thuật: <code>{this.state.failed.message}</code></p>
        <button className="primary" onClick={() => location.reload()}>Tải lại</button>
      </div>
    )
  }
}

/** Chọn tài khoản ghi sổ được: gõ số hiệu hoặc tên để tìm. Tài khoản đang giữ trên chứng từ vẫn hiện dù đã ngừng dùng hoặc không còn hợp điều kiện lọc. */
export function AccountSelect({ accounts, value, onChange, filter, ariaLabel, disabled }:
  { accounts: Account[]; value: string; onChange: (id: string) => void; filter?: (a: Account) => boolean; ariaLabel?: string; disabled?: boolean }) {
  return <ItemSelect items={accounts.filter(a => a.id === value || a.isPostable && a.isActive && (!filter || filter(a)))} value={value} onChange={onChange} ariaLabel={ariaLabel} disabled={disabled} />
}

/** Chọn đối tượng: gõ mã hoặc tên để tìm; đối tượng đang giữ trên chứng từ vẫn hiện dù đã ngừng dùng. */
export function PartnerSelect({ partners, value, onChange, ariaLabel = 'Đối tượng', disabled }:
  { partners: (Pick<Partner, 'id' | 'code' | 'name'> & { isActive?: boolean })[]; value: string; onChange: (id: string) => void; ariaLabel?: string; disabled?: boolean }) {
  return <ItemSelect items={choices(partners, value)} value={value} onChange={onChange} ariaLabel={ariaLabel} disabled={disabled} empty="—" />
}

