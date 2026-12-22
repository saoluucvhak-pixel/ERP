import { Component, useCallback, useEffect, useRef, useState, type ReactNode } from 'react'
import { createPortal } from 'react-dom'
import type { NavIntent } from './navIntents'
import { hasPermission, usePermission } from './perms'
import { refuseReason, type ActionOptions } from './actions'
import { ApiError, UncertainError, UNCERTAIN_CODE, get, post, isStaleContext, hasPendingWrite, pendingWrites, pendingReviewNeeded, acknowledgePendingReview, retryPendingWrite, session, type Account, type Partner } from './api'
import { formatMoney } from './money'
import { downloadXlsx, type Cell, type Column } from './xlsx'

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

/** "Xuất Excel" for any report table: exact decimal values, typed numeric columns. */
export function ExportButton({ fileName, sheet, columns, rows, disabled, title, subtitle }:
  { fileName: string; sheet: string; columns: Column[]; rows: Cell[][]; disabled?: boolean; title?: string; subtitle?: string }) {
  const [printing, setPrinting] = useState(false)
  const canExport = usePermission('data.export')   // quyền xuất dữ liệu; In vẫn dùng được (bản in chính thức)
  const { busy, error, run } = useAction()
  // Máy chủ kiểm quyền data.export và ghi nhật ký trước; bị từ chối hoặc mất kết nối thì không tạo tệp.
  const exportXlsx = () => run(async () => {
    await post('/exports', { fileName, sheet, rows: rows.length })
    downloadXlsx(fileName, sheet, columns, rows)
  })
  return <>
    {canExport && <button disabled={disabled || busy || rows.length === 0} onClick={exportXlsx}>Xuất Excel</button>}
    <button disabled={disabled || rows.length === 0} onClick={() => setPrinting(true)} title="In bản chính thức: tên công ty, tiêu đề, chữ ký">In</button>
    {printing && <TablePrint title={title ?? sheet} subtitle={subtitle ?? fileName.replace(/_/g, ' ')} columns={columns} rows={rows} onDone={() => setPrinting(false)} />}
    <ErrorBox error={error} />
  </>
}

/** Cross-screen jump (e.g. trial balance row → account ledger): App registers `go`, the target screen consumes `ledger` once on mount. */
/** kind: hướng bán/mua của phân hệ đang mở (Bán hàng → 'Sales', Mua hàng → 'Purchase'); các màn dùng chung (hợp đồng, đơn hàng, hóa đơn, nghiệm thu, chiết khấu) lấy làm giá trị ban đầu. */
/** Điều hướng giữa các màn. Mọi dữ liệu mang theo nằm trong `intent`, chỉ được đặt SAU khi người dùng đồng ý rời màn (App.go); hủy rời màn thì không còn gì sót lại. */
export const navStore: { go?: (screen: string, kind?: 'Sales' | 'Purchase', intent?: NavIntent) => void; intent?: NavIntent; intentDest?: string; kind?: 'Sales' | 'Purchase' } = {}

/** Kết quả một thao tác: nội dung chi tiết (số chứng từ, số tiền) kèm nút mở đúng hồ sơ vừa tạo theo ID máy chủ trả về. */
export interface Done { text: string; links?: { label: string; screen: string; kind?: 'Sales' | 'Purchase'; intent: NavIntent }[] }
export const voucherLink = (id: string, number?: string | null) => ({ label: `Mở ${number ?? 'chứng từ'}`, screen: 'vouchers', intent: { open: { type: 'voucher' as const, id } } })
export function DoneMsg({ done }: { done: Done | null }) {
  if (!done?.text) return null
  return <div className="msg ok" role="status">{done.text}{done.links?.map(l => <button key={l.label} className="link" style={{ marginLeft: 8 }} onClick={() => navStore.go?.(l.screen, l.kind, l.intent)}>{l.label}</button>)}</div>
}

export function useCompanyName() {
  const [name, setName] = useState('')
  useEffect(() => { get<{ id: string; name: string }[]>('/me/companies').then(cs => setName(cs.find(c => c.id === session.companyId)?.name ?? '')).catch(() => undefined) }, [])
  return name
}

/** Any report table on paper: company, title, period line, table with repeating header, signatures. Numeric columns use Vietnamese grouping from the exact string. */
function TablePrint({ title, subtitle, columns, rows, onDone }: { title: string; subtitle: string; columns: Column[]; rows: Cell[][]; onDone: () => void }) {
  const company = useCompanyName()
  useEffect(() => { const t = setTimeout(() => { printSheet(); onDone() }, 150); return () => clearTimeout(t) }, [onDone])
  return (
    <PrintSheet>
      <div><b>{company}</b></div>
      <h1>{title.toUpperCase()}</h1>
      <div className="center">{subtitle}</div>
      <table>
        <thead><tr>{columns.map((c, i) => <th key={i}>{c.header}</th>)}</tr></thead>
        <tbody>{rows.map((r, i) => <tr key={i}>{columns.map((c, j) => {
          const v = r[j]
          return <td key={j} className={c.numeric ? 'num' : undefined} style={{ whiteSpace: 'pre-wrap' }}>{v == null ? '' : c.numeric ? formatMoney(v) : v}</td>
        })}</tr>)}</tbody>
      </table>
      <div className="signs"><div><b>Người lập biểu</b><br /><i>(Ký, họ tên)</i></div><div><b>Kế toán trưởng</b><br /><i>(Ký, họ tên)</i></div><div><b>Giám đốc</b><br /><i>(Ký, họ tên, đóng dấu)</i></div></div>
      <div className="foot">HAK Accounting · in lúc <PrintedAt />. Mẫu in nội bộ, chưa đối chiếu mẫu sổ/báo cáo theo chế độ kế toán [CẦN XÁC MINH].</div>
    </PrintSheet>
  )
}

/** Print timestamp: refreshed right before the browser prints, so the footer shows when it was printed, not when the sheet was mounted. */
export function PrintedAt() {
  const [at, setAt] = useState(() => new Date().toLocaleString('vi-VN'))
  useEffect(() => {
    const refresh = () => setAt(new Date().toLocaleString('vi-VN'))
    window.addEventListener('beforeprint', refresh)
    return () => window.removeEventListener('beforeprint', refresh)
  }, [])
  return <>{at}</>
}

/** A document laid out for paper, outside the app shell; shown only while printSheet() prints it. */
export function PrintSheet({ children }: { children: ReactNode }) {
  return createPortal(<div className="print-sheet">{children}</div>, document.body)
}

/** Prints only the PrintSheet content (window.print blocks until the print dialog closes). */
export function printSheet() {
  document.body.classList.add('print-sheet-mode')
  try { window.print() } finally { document.body.classList.remove('print-sheet-mode') }
}

/** Modal dialog: Esc or the backdrop closes it (unless busy); focus moves into it and Tab stays inside it; Enter in a field runs onSubmit (pass it only when the form is valid). */
export function Modal({ title, onClose, children, footer, busy, onSubmit }: { title: string; onClose: () => void; children: ReactNode; footer?: ReactNode; busy?: boolean; onSubmit?: () => void }) {
  const [box, setBox] = useState<HTMLDivElement | null>(null)
  const latest = useRef({ onClose, busy, onSubmit })
  useEffect(() => { latest.current = { onClose, busy, onSubmit } })
  useEffect(() => {
    if (!box) return
    const focusable = () => [...box.querySelectorAll<HTMLElement>('input, select, textarea, button')].filter(el => !(el as HTMLButtonElement).disabled)
    const back = document.activeElement as HTMLElement | null
    focusable().find(el => el.tagName !== 'BUTTON')?.focus()
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && !latest.current.busy) latest.current.onClose()
      const t = e.target as HTMLInputElement
      if (e.key === 'Enter' && t.tagName === 'INPUT' && t.type !== 'checkbox' && box.contains(t) && !latest.current.busy && latest.current.onSubmit) {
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
    <div className="modal-backdrop" onMouseDown={e => { if (e.target === e.currentTarget && !busy) onClose() }}>
      <div className="modal" role="dialog" aria-modal="true" aria-label={title} ref={setBox}>
        <header><h3>{title}</h3><button className="tree-toggle" aria-label="Đóng" disabled={busy} onClick={onClose}>✕</button></header>
        <div className="modal-body">{children}</div>
        {footer && <footer>{footer}</footer>}
      </div>
    </div>, document.body)
}

export function ErrorBox({ error }: { error: unknown }) {
  if (!error) return null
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
        <strong>{error.code}</strong>: {error.message}
        {error.errors.length > 1 && (
          <ul>{error.errors.map((e, i) => <li key={i}>{e.lineNo ? `Dòng ${e.lineNo}: ` : ''}{e.message}</li>)}</ul>
        )}
      </div>
    )
  return <div className="msg error" role="alert">{String(error)}</div>
}

/** Runs an async action, tracking busy state and the last error. */
export function useAction() {
  const [inFlight, setInFlight] = useState(0)
  const [error, setError] = useState<unknown>(null)
  const count = useRef(0)   // số thao tác đang chạy, đọc được ngay trong cùng một lần bấm (state chỉ cập nhật sau render)
  const run = useCallback(async <T,>(fn: () => Promise<T>, opts?: ActionOptions): Promise<T | undefined> => {
    const refused = refuseReason(opts, count.current, hasPermission)
    if (refused) { if (refused.reason === 'permission') setError(refused); return undefined }
    // Đếm số thao tác đang chạy: thao tác thứ nhất xong không được làm "hết bận" khi thao tác thứ hai còn chạy.
    count.current++; setInFlight(n => n + 1); setError(null)
    try { return await fn() } catch (e) { if (!isStaleContext(e)) setError(e); return undefined } finally { count.current--; setInFlight(n => n - 1) }
  }, [])
  return { busy: inFlight > 0, error, setError, run }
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

export function useCatalog() {
  const [accounts, setAccounts] = useState<Account[]>([])
  const [partners, setPartners] = useState<Partner[]>([])
  useEffect(() => {
    get<Account[]>('/accounts').then(setAccounts).catch(e => { if (!isStaleContext(e)) setAccounts([]) })
    get<Partner[]>('/partners').then(setPartners).catch(e => { if (!isStaleContext(e)) setPartners([]) })
  }, [])
  return { accounts, partners, postable: accounts.filter(a => a.isPostable && a.isActive) }
}

export function AccountSelect({ accounts, value, onChange, filter, ariaLabel }:
  { accounts: Account[]; value: string; onChange: (id: string) => void; filter?: (a: Account) => boolean; ariaLabel?: string }) {
  return (
    <select value={value} onChange={e => onChange(e.target.value)} aria-label={ariaLabel}>
      <option value="">— chọn —</option>
      {accounts.filter(a => a.isPostable && a.isActive && (!filter || filter(a))).map(a =>
        <option key={a.id} value={a.id}>{a.code} – {a.name}</option>)}
    </select>
  )
}

export function PartnerSelect({ partners, value, onChange }: { partners: Partner[]; value: string; onChange: (id: string) => void }) {
  return (
    <select value={value} onChange={e => onChange(e.target.value)} aria-label="Đối tượng">
      <option value="">—</option>
      {partners.filter(p => p.isActive).map(p => <option key={p.id} value={p.id}>{p.code} – {p.name}</option>)}
    </select>
  )
}

export const STATUS_VI: Record<string, string> = {
  Draft: 'Nháp', Submitted: 'Chờ duyệt', Approved: 'Đã duyệt', Posted: 'Đã ghi sổ', Reversed: 'Đã đảo', Cancelled: 'Đã hủy',
}

/** Mã số B03-DN (TT 99/2025) for cash lines; empty = derived from the counter-account. */
export const CASHFLOW_VI: Record<string, string> = {
  '01': 'Thu bán hàng, cung cấp DV', '02': 'Chi trả người cung cấp', '03': 'Chi trả người lao động', '04': 'Chi phí đi vay đã trả',
  '05': 'Thuế TNDN đã nộp', '06': 'Thu khác HĐKD', '07': 'Chi khác HĐKD', '21': 'Chi mua sắm, XD TSCĐ, TS dài hạn',
  '22': 'Thu thanh lý TSCĐ, TS dài hạn', '23': 'Chi cho vay, mua công cụ nợ', '24': 'Thu hồi cho vay, bán công cụ nợ',
  '25': 'Chi góp vốn vào đơn vị khác', '26': 'Thu hồi góp vốn', '27': 'Thu lãi, cổ tức, lợi nhuận được chia',
  '31': 'Thu phát hành CP, nhận vốn góp', '32': 'Trả lại vốn góp, mua lại CP', '33': 'Thu từ đi vay', '34': 'Trả nợ gốc vay',
  '35': 'Trả nợ gốc thuê tài chính', '36': 'Cổ tức, lợi nhuận đã trả', '61': 'Ảnh hưởng chênh lệch tỷ giá',
}

export const TYPE_VI: Record<string, string> = {
  GJ: 'Chứng từ khác', CLS: 'Kết chuyển', ALC: 'Phân bổ', ADJ: 'Điều chỉnh', REV: 'Đảo', FXR: 'Đánh giá', OPB: 'Số dư đầu',
  CR: 'Phiếu thu', CP: 'Phiếu chi', BR: 'Báo Có', BP: 'Báo Nợ',
  IR: 'Nhập kho', II: 'Xuất kho', IC: 'Tính giá xuất kho', PI: 'Hóa đơn mua', SI: 'Hóa đơn bán',
  DEP: 'Khấu hao / phân bổ', FAD: 'Ghi giảm tài sản', LIA: 'Trích lãi vay',
}
