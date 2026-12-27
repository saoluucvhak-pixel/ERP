import { useCallback, useEffect, useState } from 'react'
import { get, post, put } from './api'
import { askText } from './ask'
import { ErrorBox, ExportButton, FlowStrip, Modal, ModalClose, PartnerSelect } from './common'
import { navStore } from './nav'
import { useAction, useCatalog } from './hooks'
import { formatDate, formatMoney, parseMoney, parseRate, subMoney, today } from './money'
import { QtyInput } from './QtyInput'
import { MoneyInput } from './MoneyInput'
import { useOpenGuard } from './unsaved'
import { useFresh } from './fresh'
import { RebateAmendments } from './RebateAmendments'
import { VoidRunDialog } from './VoidRunDialog'
import { SmartFilter } from './SmartFilter'
import { useListFilter } from './serverlist'
import { useGroups } from './groupdata'
import { intentTab } from './opentarget'

const figures = (r: ReportRow) => [r.gross, r.onInvoiceTradeDiscount, r.afterSaleTradeDiscount, r.allowance, r.returns, r.increase, r.net, r.paymentDiscount]
interface Tier { threshold: string; percent: string }
interface Agreement { id: string; kind: string; partnerId: string; partnerCode: string; partnerName: string; code: string; name: string; fromDate: string; toDate: string; isActive: boolean; rowVersion: number
  tiers: Tier[]; runId: string | null; runAmount: string | null; progressive?: boolean }
interface Share { invoiceId: string; number: string; invoiceSeries: string; invoiceNo: string; postingDate: string; sales: string; discount: string }
interface Statement { snapshotAvailable?: boolean; warning?: string | null; agreementCode: string; agreementName: string; partnerCode: string; partnerName: string; fromDate: string; toDate: string; percent: string; totalSales: string; totalDiscount: string; mode: string
  rows: { no: number; originalSeries: string; originalNo: string; originalDate: string; sales: string; discount: string; adjustmentSeries: string | null; adjustmentNo: string | null; adjustmentDate: string | null; adjustmentVat: string }[] }
interface Preview { agreementId: string; eligibleSales: string; percent: string; amount: string; nextThreshold: string | null; nextPercent: string | null; settled: boolean; invoices: Share[]; accrued?: string
  overlaps?: { agreementId: string; code: string; name: string; fromDate: string; toDate: string; settled: boolean; settledAmount: string }[] | null; warning?: string | null }
interface ReportRow { partnerId: string; partnerCode: string; partnerName: string; gross: string; onInvoiceTradeDiscount: string; afterSaleTradeDiscount: string; allowance: string; returns: string; increase: string; net: string; paymentDiscount: string }
interface Report { rows: ReportRow[]; total: ReportRow }

interface Lifecycle { runId: string; byVoucher: boolean; accountingStatus: string; legalInvoiceStatus: string; taxStatus: string; settlementStatus: string; amount: string; postedInvoiceAmount: string; accruedAmount: string; accrualCleared: string; valuationStatus: string; warning: string | null
  invoices: { id: string; number: string; series: string; invoiceNo: string; status: string; amount: string; accruedToClear: string; receivedDate: string | null; hasLegalEvidence: boolean }[]
  candidates: { id: string; number: string; series: string; invoiceNo: string; invoiceDate: string; amount: string; vat: string }[] }
const STATUS_VI: Record<string, string> = { Draft: 'Nháp', Posted: 'Đã ghi sổ', Partial: 'Một phần', Reversed: 'Đã đảo', Cancelled: 'Đã hủy', Complete: 'Đủ hóa đơn', Missing: 'Chưa đủ hóa đơn', ReadyForReview: 'Sẵn sàng kiểm tra kê khai', PendingInvoice: 'Chờ hóa đơn / ghi sổ', PendingReceiptDate: 'Cần ghi ngày nhận hóa đơn NCC', LegacyReview: 'Cần đối chiếu dữ liệu cũ', ReadyForTaxReview: 'Chờ kiểm tra hồ sơ thuế', PartiallyInvoiced: 'Đã nhận/ghi sổ một phần hóa đơn', AccountingOnly: 'Đã hạch toán, còn thiếu hóa đơn', PendingLegalInvoiceAllocation: 'Chờ hóa đơn để phân bổ lại kho/chi phí', AppliedOnInvoicePosting: 'Phân bổ theo hóa đơn khi ghi sổ' }

const yearStart = () => today().slice(0, 4) + '-01-01'
const blankForm = () => ({ id: '', rowVersion: 0, partnerId: '', code: '', name: '', fromDate: yearStart(), toDate: today().slice(0, 4) + '-12-31', tiers: [{ threshold: '', percent: '' }] as Tier[], progressive: false })

/**
 * Chiết khấu thương mại: (1) thỏa thuận theo doanh số có bậc, tính và quyết toán cuối kỳ thành hóa đơn điều chỉnh giảm nháp; (2) báo cáo phân biệt chiết khấu thương mại,
 * giảm giá, hàng trả lại và chiết khấu thanh toán. Chiết khấu ghi ngay trên hóa đơn nhập ở màn Hóa đơn (cột CK %); chiết khấu thanh toán ở màn Chiết khấu thanh toán.
 */
export function DiscountsView() {
  const { partners } = useCatalog()
  const [kind] = useState<'Purchase' | 'Sales'>(() => navStore.kind ?? 'Sales')   // chiều do phân hệ đang mở quyết định
  const sales = kind === 'Sales'
  const [statement, setStatement] = useState<Statement | null>(null)
  const [amending, setAmending] = useState<Agreement | null>(null)
  const [lifecycle, setLifecycle] = useState<{ a: Agreement; data: Lifecycle } | null>(null)
  const [linkInvoice, setLinkInvoice] = useState('')
  const [receivedDate, setReceivedDate] = useState(today())
  const [tab, setTab] = useState(() => intentTab(['agreements', 'report'], 'agreements'))
  const [rows, setRows] = useState<Agreement[]>([])
  const partnerGroups = useGroups('Partner')
  const lf = useListFilter(`agreements-${kind}`, rows, {
    text: a => `${a.code} ${a.name} ${a.partnerCode} ${a.partnerName}`, amount: a => a.runAmount == null ? null : Number(a.runAmount),
    selects: { group: (a, v) => partnerGroups.inGroup(a.partnerId, v) },
    chips: { live: a => a.isActive && a.fromDate <= today() && a.toDate >= today(), due: a => a.isActive && !a.runId && a.toDate < today(), settled: a => !!a.runId, off: a => !a.isActive },
  })
  const [form, setForm] = useState<ReturnType<typeof blankForm> | null>(null)
  const [preview, setPreview] = useState<{ a: Agreement; p: Preview } | null>(null)
  const [settle, setSettle] = useState<{ a: Agreement; series: string; no: string; invoiceDate: string; postingDate: string; byVoucher: boolean } | null>(null)
  const [from, setFrom] = useState(yearStart())
  const [to, setTo] = useState(today())
  const { value: report, ready: reportReady, load: fetchReport } = useFresh<Report>(`${kind}|${from}|${to}`)
  const [info, setInfo] = useState('')
  const [voiding, setVoiding] = useState<Agreement | null>(null)
  const [purchasePolicy, setPurchasePolicy] = useState<'RevalueInventory' | 'ReduceCogs'>('RevalueInventory')
  const { busy, error, run } = useAction()
  const formDirty = useOpenGuard(form, form ? form.id || 'new' : null)
  const settleDirty = useOpenGuard(settle && [settle.series, settle.no, settle.invoiceDate, settle.postingDate, settle.byVoucher], settle?.a.id ?? null)
  const load = useCallback(() => run(async () => setRows(await get<Agreement[]>(`/discounts/agreements?kind=${kind}`))), [run, kind])
  // oxlint-disable-next-line react-hooks/exhaustive-deps -- tải danh sách khi mở màn / đổi chiều
  useEffect(() => { load() }, [kind])
  // oxlint-disable-next-line react-hooks/exhaustive-deps -- cách hạch toán chiết khấu chiều mua của công ty
  useEffect(() => { if (!sales) run(async () => setPurchasePolicy((await get<{ policy: 'RevalueInventory' | 'ReduceCogs' }>('/discounts/purchase-policy')).policy)) }, [kind])
  const loadReport = useCallback(() => run(() => fetchReport(() => get<Report>(`/discounts/report?kind=${kind}&from=${from}&to=${to}`))), [run, fetchReport, kind, from, to])
  // oxlint-disable-next-line react-hooks/exhaustive-deps -- tải báo cáo khi mở tab / đổi kỳ
  useEffect(() => { if (tab === 'report') loadReport() }, [tab, from, to, kind])

  const tiersBody = (f: NonNullable<typeof form>) => f.tiers.filter(t => t.threshold.trim() || t.percent.trim()).map((t, i) => {
    const threshold = parseMoney(t.threshold || '0'), percent = parseRate(t.percent)
    if (threshold == null || percent == null) throw new Error(`Bậc ${i + 1}: doanh số hoặc tỷ lệ không hợp lệ.`)
    return { threshold, percent }
  })
  const save = () => run(async () => {
    if (!form) return
    const body = { kind, partnerId: form.partnerId, code: form.code.trim(), name: form.name.trim(), fromDate: form.fromDate, toDate: form.toDate, tiers: tiersBody(form), progressive: form.progressive }
    if (form.id) await put(`/discounts/agreements/${form.id}`, { ...body, rowVersion: form.rowVersion })
    else await post('/discounts/agreements', body)
    setForm(null); setInfo(`Đã lưu thỏa thuận ${body.code}.`); await load()
  })
  const open = (a: Agreement) => run(async () => setPreview({ a, p: await get<Preview>(`/discounts/agreements/${a.id}/preview`) }))
  const doSettle = () => run(async () => {
    if (!settle) return
    const r = await post<{ amount: string; percent: string }>(`/discounts/agreements/${settle.a.id}/settle`, { rowVersion: settle.a.rowVersion, invoiceSeries: settle.series, firstInvoiceNo: settle.no, invoiceDate: settle.invoiceDate, postingDate: settle.postingDate, byVoucher: settle.byVoucher })
    setSettle(null); setPreview(null)
    setInfo(settle.byVoucher ? `Đã quyết toán ${settle.a.code}: chiết khấu ${r.percent}% = ${formatMoney(r.amount)}. Chứng từ điều chỉnh giảm (nháp) ở màn Chứng từ — duyệt và ghi sổ ở đó.`
      : `Đã quyết toán ${settle.a.code}: chiết khấu ${r.percent}% = ${formatMoney(r.amount)}. Các hóa đơn điều chỉnh nháp ở màn Hóa đơn — người có quyền ghi sổ ghi sổ từng hóa đơn.`)
    await load()
  })
  const voidRun = (a: Agreement) => setVoiding(a)
  const toggle = (a: Agreement) => run(async () => { await post(`/discounts/agreements/${a.id}/active`, { rowVersion: a.rowVersion, active: !a.isActive }); await load() })

  const edit = (a: Agreement) => setForm({ id: a.id, rowVersion: a.rowVersion, partnerId: a.partnerId, code: a.code, name: a.name, fromDate: a.fromDate, toDate: a.toDate, tiers: a.tiers.map(t => ({ threshold: formatMoney(t.threshold), percent: formatMoney(t.percent) })), progressive: !!a.progressive })
  const updTier = (i: number, p: Partial<Tier>) => setForm(f => f && ({ ...f, tiers: f.tiers.map((t, j) => (j === i ? { ...t, ...p } : t)) }))

  return (
    <>
      <div className="toolbar"><h2>{sales ? 'Chiết khấu thương mại cho khách' : 'Chiết khấu thương mại được hưởng'}</h2>
        <button className={tab === 'agreements' ? 'primary' : ''} onClick={() => setTab('agreements')}>Thỏa thuận theo doanh số</button>
        <button className={tab === 'report' ? 'primary' : ''} onClick={() => setTab('report')}>Báo cáo chiết khấu</button></div>
      <FlowStrip steps={[
        { label: 'Chiết khấu ghi trên hóa đơn (cột CK % ở màn Hóa đơn)', journal: false, screen: 'trade', note: 'doanh thu / giá nhập đã là số sau chiết khấu' },
        { label: 'Thỏa thuận theo doanh số, quyết toán cuối kỳ', journal: false, count: `${rows.length} thỏa thuận · ${rows.filter(r => r.runId).length} đã quyết toán` },
        { label: sales ? 'Hóa đơn điều chỉnh giảm (Nợ chiết khấu thương mại, giảm thuế đầu ra)' : 'Hóa đơn điều chỉnh giảm (giảm hàng tồn kho / giá vốn, giảm thuế đầu vào)', journal: true, screen: 'trade' },
        { label: 'Chiết khấu thanh toán (trả / thu sớm — chi phí / thu nhập tài chính)', journal: true, screen: 'paydiscount' },
      ]} />
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok">{info}</div>}

      {tab === 'agreements' && <>
        <div className="toolbar"><button className="primary" onClick={() => setForm(blankForm())}>Lập thỏa thuận</button>
          {!sales && <label>Hạch toán chiết khấu được hưởng bằng hóa đơn điều chỉnh<select value={purchasePolicy} disabled={busy} onChange={e => run(async () => {
            const policy = e.target.value as 'RevalueInventory' | 'ReduceCogs'
            await put('/discounts/purchase-policy', { policy }); setPurchasePolicy(policy)
          })}>
            <option value="RevalueInventory">Định giá lại: hàng còn tồn giảm giá trị tồn kho, hàng đã xuất giảm giá vốn</option>
            <option value="ReduceCogs">Ghi giảm giá vốn ngay, không định giá lại tồn kho</option></select></label>}</div>
        <SmartFilter label="Thỏa thuận chiết khấu" {...lf.bar} placeholder={`Tìm mã, tên thỏa thuận, ${sales ? 'khách hàng' : 'nhà cung cấp'}`} selects={partnerGroups.options.length ? [{ key: 'group', label: sales ? 'Nhóm khách hàng' : 'Nhóm nhà cung cấp', options: partnerGroups.options }] : []}
          chips={[{ key: 'live', label: 'Đang áp dụng' }, { key: 'due', label: 'Hết kỳ, chưa quyết toán' }, { key: 'settled', label: 'Đã quyết toán' }, { key: 'off', label: 'Ngừng' }]} />
        <div className="scroll"><table className="grid">
          <thead><tr><th>Mã</th><th>{sales ? 'Khách hàng' : 'Nhà cung cấp'}</th><th>Kỳ áp dụng</th><th>Bậc chiết khấu (doanh số chưa thuế → %)</th><th>Quyết toán</th><th /></tr></thead>
          <tbody>{lf.shown.map(a => <tr key={a.id} style={{ opacity: a.isActive ? undefined : 0.55 }}>
            <td>{a.code}<div className="muted">{a.name}{a.isActive ? '' : ' (ngừng)'}</div></td><td>{a.partnerCode} – {a.partnerName}</td><td>{formatDate(a.fromDate)} – {formatDate(a.toDate)}</td>
            <td>{a.tiers.map(t => `từ ${formatMoney(t.threshold)} → ${formatMoney(t.percent)}%`).join('; ')}{a.progressive ? ' (lũy tiến từng phần)' : ' (hồi tố toàn bộ)'}</td>
            <td>{a.runId ? <>Quyết toán gốc <b>{formatMoney(a.runAmount)}</b><div className="muted">Các lần sau: Bổ sung / Thu hồi</div></> : <span className="muted">chưa</span>}</td>
            <td style={{ display: 'flex', gap: 4, flexWrap: 'wrap' }}>
              <button disabled={busy} onClick={() => open(a)}>Xem tính</button>
              {!a.runId && <button disabled={busy} onClick={() => edit(a)}>Sửa</button>}
              {a.runId && <button disabled={busy} onClick={() => run(async () => { setLifecycle({ a, data: await get<Lifecycle>(`/discounts/agreements/${a.id}/lifecycle`) }); setLinkInvoice(''); setReceivedDate(today()) })}>Tiến độ / Hóa đơn</button>}
              {a.runId && <button disabled={busy} onClick={() => voidRun(a)}>Hủy lần mới nhất</button>}
              {a.runId && <button disabled={busy} onClick={() => setAmending(a)}>Bổ sung / Thu hồi</button>}
              {!a.runId && <button disabled={busy} onClick={() => toggle(a)}>{a.isActive ? 'Ngừng' : 'Áp dụng lại'}</button>}</td></tr>)}
            {rows.length > 0 && lf.shown.length === 0 && <tr><td colSpan={6} className="muted">{lf.empty}</td></tr>}
            {rows.length === 0 && <tr><td colSpan={6} className="muted">Chưa có thỏa thuận. Lập thỏa thuận với bậc doanh số và tỷ lệ; cuối kỳ bấm “Xem tính” rồi “Quyết toán”.</td></tr>}</tbody>
        </table></div>
        <p className="muted">Doanh số = tiền hàng chưa thuế (quy ra tiền hạch toán) của hóa đơn thường đã ghi sổ trong kỳ, kể cả hóa đơn ngoại tệ (chiết khấu tính theo tiền và tỷ giá của hóa đơn), trừ hàng trả lại và giảm giá đã ghi sổ. Bậc đạt được áp cho TOÀN BỘ doanh số. Quyết toán sinh hóa đơn điều chỉnh giảm cho từng hóa đơn gốc để thuế GTGT giảm đúng thuế suất từng dòng; chiết khấu theo thỏa thuận không cần phê duyệt từng dòng (người lập thỏa thuận là người duyệt).</p>
      </>}

      {tab === 'report' && <>
        <div className="toolbar"><label>Từ ngày<input type="date" value={from} onChange={e => setFrom(e.target.value)} /></label><label>Đến ngày<input type="date" value={to} onChange={e => setTo(e.target.value)} /></label>
          <ExportButton fileName={`Bao_cao_chiet_khau_${kind}_${from}_${to}`} sheet="Chiết khấu" title={sales ? 'Báo cáo chiết khấu, giảm giá, hàng bán trả lại' : 'Báo cáo chiết khấu, giảm giá, hàng mua trả lại'} subtitle={`Từ ngày ${formatDate(from)} đến ngày ${formatDate(to)}`} disabled={!reportReady}
            columns={[{ header: 'Đối tượng', width: 32 }, { header: sales ? 'Doanh số gộp' : 'Giá trị mua gộp', numeric: true, width: 16 }, { header: 'CK thương mại trên HĐ', numeric: true, width: 16 }, { header: 'CK thương mại sau bán', numeric: true, width: 16 },
              { header: 'Giảm giá', numeric: true, width: 14 }, { header: 'Trả lại', numeric: true, width: 14 }, { header: 'Điều chỉnh tăng', numeric: true, width: 14 }, { header: sales ? 'Doanh số thuần' : 'Giá trị mua thuần', numeric: true, width: 16 }, { header: 'CK thanh toán', numeric: true, width: 14 }]}
            rows={(report?.rows ?? []).map(r => [`${r.partnerCode} – ${r.partnerName}`, ...figures(r)])} totals={report ? [['Cộng', ...figures(report.total)]] : undefined} /></div>
        <div className="scroll"><table className="grid">
          <thead><tr><th>{sales ? 'Khách hàng' : 'Nhà cung cấp'}</th><th className="num">{sales ? 'Doanh số gộp' : 'Giá trị mua gộp'}</th><th className="num">CK thương mại trên HĐ</th><th className="num">CK thương mại sau bán</th><th className="num">Giảm giá</th><th className="num">Trả lại</th><th className="num">Điều chỉnh tăng</th><th className="num">{sales ? 'Doanh số thuần' : 'Giá trị mua thuần'}</th><th className="num">CK thanh toán {sales ? '(chi phí TC)' : '(thu nhập TC)'}</th></tr></thead>
          <tbody>{(report?.rows ?? []).map(r => <tr key={r.partnerId}><td>{r.partnerCode} – {r.partnerName}</td>
            {[r.gross, r.onInvoiceTradeDiscount, r.afterSaleTradeDiscount, r.allowance, r.returns, r.increase].map((v, i) => <td key={i} className="num">{formatMoney(v)}</td>)}<td className="num"><b>{formatMoney(r.net)}</b></td><td className="num">{formatMoney(r.paymentDiscount)}</td></tr>)}
            {report && <tr><td><b>Cộng</b></td>{[report.total.gross, report.total.onInvoiceTradeDiscount, report.total.afterSaleTradeDiscount, report.total.allowance, report.total.returns, report.total.increase].map((v, i) => <td key={i} className="num"><b>{formatMoney(v)}</b></td>)}<td className="num"><b>{formatMoney(report.total.net)}</b></td><td className="num"><b>{formatMoney(report.total.paymentDiscount)}</b></td></tr>}
            {report && report.rows.length === 0 && <tr><td colSpan={9} className="muted">Không có hóa đơn đã ghi sổ trong kỳ.</td></tr>}</tbody>
        </table></div>
        <p className="muted">Mọi số là tiền hạch toán, chưa thuế, theo ngày hạch toán hóa đơn. Doanh số thuần = gộp − chiết khấu thương mại (trên hóa đơn và sau bán) − giảm giá − trả lại + điều chỉnh tăng. Chiết khấu thanh toán là khoản tài chính, KHÔNG trừ vào doanh số thuần.</p>
      </>}

      {form && <Modal title={form.id ? `Sửa thỏa thuận ${form.code}` : 'Lập thỏa thuận chiết khấu theo doanh số'} onClose={() => setForm(null)} busy={busy} dirty={formDirty}
        footer={<><ModalClose disabled={busy} /><button className="primary" disabled={busy || !form.partnerId || !form.code.trim() || !form.name.trim()} onClick={save}>Lưu</button></>}>
        <div className="form-row">
          <label>{sales ? 'Khách hàng' : 'Nhà cung cấp'}<PartnerSelect partners={partners} value={form.partnerId} onChange={v => setForm({ ...form, partnerId: v })} /></label>
          <label>Mã<input value={form.code} onChange={e => setForm({ ...form, code: e.target.value })} /></label>
          <label style={{ flex: 1, minWidth: 180 }}>Tên<input value={form.name} onChange={e => setForm({ ...form, name: e.target.value })} /></label>
          <label>Từ ngày<input type="date" value={form.fromDate} onChange={e => setForm({ ...form, fromDate: e.target.value })} /></label>
          <label>Đến ngày<input type="date" value={form.toDate} onChange={e => setForm({ ...form, toDate: e.target.value })} /></label>
        </div>
        <table className="grid"><thead><tr><th className="num">Doanh số từ (chưa thuế)</th><th className="num">Chiết khấu %</th><th /></tr></thead>
          <tbody>{form.tiers.map((t, i) => <tr key={i}>
            <td><MoneyInput aria-label="Doanh số từ" value={t.threshold} onChange={e => updTier(i, { threshold: e.target.value })} /></td>
            <td><QtyInput className="num" aria-label="Chiết khấu %" size={6} value={t.percent} onChange={e => updTier(i, { percent: e.target.value })} /></td>
            <td><button aria-label="Xóa bậc" disabled={form.tiers.length === 1} onClick={() => setForm({ ...form, tiers: form.tiers.filter((_, j) => j !== i) })}>✕</button></td></tr>)}</tbody></table>
        <label><input type="checkbox" checked={form.progressive} onChange={e => setForm({ ...form, progressive: e.target.checked })} /> Lũy tiến từng phần (mỗi phần doanh số nhận tỷ lệ của bậc chứa nó); bỏ chọn = hồi tố: bậc đạt áp cho toàn bộ doanh số</label>
        <button onClick={() => setForm({ ...form, tiers: [...form.tiers, { threshold: '', percent: '' }] })}>+ Thêm bậc</button>
        <p className="muted">Bậc cao hơn không được có tỷ lệ thấp hơn bậc dưới. Đạt bậc nào thì tỷ lệ đó áp cho toàn bộ doanh số trong kỳ.</p>
      </Modal>}

      {voiding && <VoidRunDialog agreementId={voiding.id} agreementCode={voiding.code} runId={null} label="lần quyết toán còn hiệu lực mới nhất" amount={voiding.runAmount}
        onClose={() => setVoiding(null)} onConfirm={async reason => { await post(`/discounts/agreements/${voiding.id}/void-run`, { reason }); setInfo(`Đã hủy quyết toán ${voiding.code}.`); await load() }} />}
      {preview && !settle && <Modal title={`Tính chiết khấu — ${preview.a.code}`} onClose={() => setPreview(null)} busy={busy}
        footer={<><button onClick={() => setPreview(null)}>Đóng</button><button disabled={busy} title="Bảng kê các hóa đơn gốc được chiết khấu, đính kèm hóa đơn điều chỉnh / chứng từ (Mẫu 01/BK-ĐCTT)" onClick={() => run(async () => setStatement(await get<Statement>(`/discounts/agreements/${preview.a.id}/statement`)))}>Bảng kê…</button>{!preview.p.settled && <button disabled={busy} title="Ước tính theo doanh số đến ngày chọn; sinh chứng từ nháp Nợ giảm trừ doanh thu / Có phải trả chiết khấu" onClick={() => run(async () => {
            const asOf = await askText('Trích trước đến ngày', today() < preview.a.toDate ? today() : preview.a.toDate, { type: 'date' })
            if (!asOf) return
            const r = await post<{ adjustment: string }>(`/discounts/agreements/${preview.a.id}/accrue`, { rowVersion: preview.a.rowVersion, asOf })
            setInfo(`Đã lập chứng từ trích trước ${formatMoney(r.adjustment)} (nháp) — duyệt và ghi sổ ở màn Chứng từ.`); setPreview(null); await load()
          })}>Trích trước…</button>}{!preview.p.settled && Number(preview.p.amount) > 0 &&
          <button className="primary" disabled={busy} onClick={() => setSettle({ a: preview.a, series: '', no: '', byVoucher: false, invoiceDate: preview.a.toDate > today() ? preview.a.toDate : today(), postingDate: preview.a.toDate > today() ? preview.a.toDate : today() })}>Quyết toán…</button>}</>}>
        <p>Doanh số đủ điều kiện <b>{formatMoney(preview.p.eligibleSales)}</b> → bậc <b>{formatMoney(preview.p.percent)}%</b> → chiết khấu <b>{formatMoney(preview.p.amount)}</b>.
          {preview.p.nextThreshold && <> Còn {formatMoney(subMoney(preview.p.nextThreshold, preview.p.eligibleSales))} nữa để lên bậc {formatMoney(preview.p.nextPercent)}%.</>}
          {Number(preview.p.accrued ?? 0) > 0 && <> Đã trích trước (ghi sổ) <b>{formatMoney(preview.p.accrued!)}</b> — quyết toán sẽ bù trừ, không giảm doanh thu hai lần.</>}
          {preview.p.settled && <> <b>Đã lập quyết toán — xem Tiến độ / Hóa đơn để kiểm tra phần còn thiếu.</b></>}</p>
        {!preview.p.settled && preview.p.warning && <div className="msg" role="alert">{preview.p.warning}</div>}
        {!preview.p.settled && (preview.p.overlaps?.length ?? 0) > 0 && <div className="msg" role="alert">
          <b>Cùng đối tượng còn thỏa thuận khác có kỳ giao nhau — cùng nguồn doanh số có thể được hưởng nhiều chương trình.</b> Hệ thống không tự cấm (có thể được phép cộng dồn); kiểm tra điều khoản trước khi quyết toán:
          <ul>{preview.p.overlaps!.map(o => <li key={o.agreementId}>{o.code} – {o.name} ({formatDate(o.fromDate)} – {formatDate(o.toDate)}) — {o.settled ? <>đã quyết toán <b>{formatMoney(o.settledAmount)}</b></> : 'chưa quyết toán'}</li>)}</ul></div>}
        <table className="grid"><thead><tr><th>Hóa đơn</th><th>Ngày</th><th className="num">Doanh số</th><th className="num">Chiết khấu chia</th></tr></thead>
          <tbody>{preview.p.invoices.map(s => <tr key={s.invoiceId}><td>{s.invoiceSeries}/{s.invoiceNo}<div className="muted">{s.number}</div></td><td>{formatDate(s.postingDate)}</td><td className="num">{formatMoney(s.sales)}</td><td className="num">{formatMoney(s.discount)}</td></tr>)}
            {preview.p.invoices.length === 0 && <tr><td colSpan={4} className="muted">Không có hóa đơn đã ghi sổ của đối tượng này trong kỳ.</td></tr>}</tbody></table>
      </Modal>}

      {amending && <RebateAmendments agreement={amending} onClose={() => setAmending(null)} onChanged={load}
        onProgress={id => run(async () => {
          const a = (await get<Agreement[]>(`/discounts/agreements?kind=${kind}`)).find(a => a.id === amending.id)!
          setLifecycle({ a, data: await get<Lifecycle>(`/discounts/agreements/${a.id}/lifecycle?runId=${id}`) }); setLinkInvoice(''); setAmending(null)
        })}
        onStatement={id => run(async () => { setStatement(await get<Statement>(`/discounts/agreements/${amending.id}/statement?runId=${id}`)); setAmending(null) })} />}
      {lifecycle && <Modal title={`Tiến độ quyết toán — ${lifecycle.a.code}`} onClose={() => setLifecycle(null)} busy={busy} footer={<button disabled={busy} onClick={() => setLifecycle(null)}>Đóng</button>}>
        <ErrorBox error={error} />
        <p>Kế toán: <b>{STATUS_VI[lifecycle.data.accountingStatus] ?? lifecycle.data.accountingStatus}</b>; hóa đơn: <b>{STATUS_VI[lifecycle.data.legalInvoiceStatus]}</b>; thuế: <b>{STATUS_VI[lifecycle.data.taxStatus]}</b>.</p>
        <p>Quyết toán {formatMoney(lifecycle.data.amount)}; đã ghi sổ hóa đơn {formatMoney(lifecycle.data.postedInvoiceAmount)}; trích trước {formatMoney(lifecycle.data.accruedAmount)}, đã bù trừ {formatMoney(lifecycle.data.accrualCleared)}.</p>
        {!sales && <p>{STATUS_VI[lifecycle.data.valuationStatus]}</p>}
        {lifecycle.data.warning && <p className="muted">{lifecycle.data.warning}</p>}
        <div className="scroll"><table className="grid"><thead><tr><th>Hóa đơn</th><th>Ghi sổ</th><th className="num">CKTM</th><th className="num">Trích trước bù trừ</th><th>Ngày nhận</th><th>Chứng cứ HĐĐT</th></tr></thead><tbody>
          {lifecycle.data.invoices.map(i => <tr key={i.id}><td>{i.number} · {i.series}/{i.invoiceNo}</td><td>{STATUS_VI[i.status] ?? i.status}</td><td className="num">{formatMoney(i.amount)}</td><td className="num">{formatMoney(i.accruedToClear)}</td><td>{i.receivedDate ? formatDate(i.receivedDate) : '—'}</td><td>{i.hasLegalEvidence ? 'Đã có' : 'Cần đối chiếu'}</td></tr>)}
          {lifecycle.data.invoices.length === 0 && <tr><td colSpan={6}>Chưa có hóa đơn quyết toán được liên kết.</td></tr>}
        </tbody></table></div>
        {(lifecycle.data.byVoucher || !sales) && <>
          <p>{lifecycle.data.byVoucher ? 'Hóa đơn nhận sau phải là CKTM nháp của đúng hóa đơn nguồn. Liên kết trước khi phát hành/ghi sổ để bù trừ khoản đã hạch toán.' : 'Ghi ngày thực nhận hóa đơn NCC để theo dõi đúng kỳ VAT. Ngày nhận đã lưu là chứng cứ có nhật ký.'} Phần VAT chỉ ghi theo hóa đơn; không tự coi hồ sơ đã kê khai.</p>
          <div className="form-row"><label>{lifecycle.data.byVoucher ? 'Hóa đơn CKTM nháp' : 'Hóa đơn chưa lưu ngày nhận'}<select value={linkInvoice} onChange={e => { setLinkInvoice(e.target.value); const i = lifecycle.data.candidates.find(i => i.id === e.target.value); if (i) setReceivedDate(i.invoiceDate > today() ? i.invoiceDate : today()) }}><option value="">— chọn hóa đơn —</option>{lifecycle.data.candidates.map(i => <option key={i.id} value={i.id}>{i.number} · {i.series}/{i.invoiceNo} · {formatMoney(i.amount)}</option>)}</select></label>
            {!sales && <label>Ngày nhận HĐ NCC<input type="date" value={receivedDate} onChange={e => setReceivedDate(e.target.value)} /></label>}
            <button disabled={busy || !linkInvoice || (lifecycle.data.byVoucher && lifecycle.data.accountingStatus !== 'Posted')} onClick={() => run(async () => {
              await post(`/discounts/agreements/${lifecycle.a.id}/${lifecycle.data.byVoucher ? 'link-invoice' : 'invoice-received'}`, { rowVersion: lifecycle.a.rowVersion, invoiceId: linkInvoice, receivedDate: sales ? null : receivedDate })
              setLifecycle({ a: lifecycle.a, data: await get<Lifecycle>(`/discounts/agreements/${lifecycle.a.id}/lifecycle?runId=${lifecycle.data.runId}`) }); setLinkInvoice(''); setInfo(lifecycle.data.byVoucher ? 'Đã liên kết. Phát hành/ghi sổ hóa đơn tại màn Hóa đơn; hệ thống bù trừ khoản CKTM đã ghi nhận.' : 'Đã lưu ngày nhận hóa đơn NCC và cập nhật kỳ theo dõi VAT.')
            })}>{lifecycle.data.byVoucher ? 'Liên kết hóa đơn' : 'Lưu ngày nhận'}</button></div>
        </>}
      </Modal>}

      {statement && <Modal title={`Bảng kê chiết khấu thương mại — ${statement.agreementCode}`} onClose={() => setStatement(null)} busy={busy} footer={<button onClick={() => setStatement(null)}>Đóng</button>}>
        {statement.warning && <div className="msg error">{statement.warning}</div>}
        <p>{statement.partnerCode} – {statement.partnerName}; kỳ {formatDate(statement.fromDate)} – {formatDate(statement.toDate)}; {statement.mode}; chiết khấu bình quân {formatMoney(statement.percent)}%. Cột theo Mẫu 01/BK-ĐCTT chính thức [CẦN XÁC MINH].</p>
        <div className="toolbar"><ExportButton disabled={statement.snapshotAvailable === false} fileName={`Bang_ke_CKTM_${statement.agreementCode}`} sheet="Bảng kê CKTM" title={`Bảng kê chiết khấu thương mại – ${statement.agreementName}`} subtitle={`${statement.partnerCode} ${statement.partnerName} · ${formatDate(statement.fromDate)} – ${formatDate(statement.toDate)}`}
          columns={[{ header: 'STT', width: 6 }, { header: 'Ký hiệu HĐ gốc', width: 14 }, { header: 'Số HĐ gốc', width: 12 }, { header: 'Ngày HĐ gốc', width: 12 }, { header: 'Doanh số chưa thuế', numeric: true, width: 18 }, { header: 'Chiết khấu', numeric: true, width: 16 }, { header: 'Ký hiệu HĐ điều chỉnh', width: 16 }, { header: 'Số HĐ điều chỉnh', width: 14 }, { header: 'Thuế điều chỉnh', numeric: true, width: 14 }]}
          rows={statement.rows.map(r => [String(r.no), r.originalSeries, r.originalNo, formatDate(r.originalDate), r.sales, r.discount, r.adjustmentSeries ?? '', r.adjustmentNo ?? '', r.adjustmentVat])} /></div>
        <div className="scroll"><table className="grid"><thead><tr><th>STT</th><th>HĐ gốc</th><th>Ngày</th><th className="num">Doanh số</th><th className="num">Chiết khấu</th><th>HĐ điều chỉnh</th><th className="num">Thuế điều chỉnh</th></tr></thead>
          <tbody>{statement.rows.map(r => <tr key={r.no}><td>{r.no}</td><td>{r.originalSeries}/{r.originalNo}</td><td>{formatDate(r.originalDate)}</td><td className="num">{formatMoney(r.sales)}</td><td className="num">{formatMoney(r.discount)}</td><td>{r.adjustmentNo ? `${r.adjustmentSeries}/${r.adjustmentNo}` : '—'}</td><td className="num">{r.adjustmentNo ? formatMoney(r.adjustmentVat) : ''}</td></tr>)}
            <tr><td colSpan={3}><b>Cộng</b></td><td className="num"><b>{formatMoney(statement.totalSales)}</b></td><td className="num"><b>{formatMoney(statement.totalDiscount)}</b></td><td colSpan={2} /></tr></tbody></table></div>
      </Modal>}

      {settle && <Modal title={`Quyết toán ${settle.a.code}`} onClose={() => setSettle(null)} busy={busy} dirty={settleDirty}
        footer={<><ModalClose disabled={busy} /><button className="primary" disabled={busy || (!settle.byVoucher && (!settle.series.trim() || !settle.no.trim()))} onClick={doSettle}>{settle.byVoucher ? 'Lập chứng từ điều chỉnh giảm (nháp)' : 'Sinh hóa đơn điều chỉnh nháp'}</button></>}>
        {<div className="form-row"><label><input type="radio" name="settleMode" checked={!settle.byVoucher} onChange={() => setSettle({ ...settle, byVoucher: false })} /> Hóa đơn điều chỉnh giảm (một hóa đơn cho mỗi hóa đơn gốc)</label>
          <label><input type="radio" name="settleMode" checked={settle.byVoucher} onChange={() => setSettle({ ...settle, byVoucher: true })} /> Hạch toán điều chỉnh giảm (một chứng từ kế toán, không phát hành hóa đơn; thuế GTGT không đổi)</label></div>}
        {settle.byVoucher ? <p>{sales ? 'Lập một chứng từ nháp: Nợ giảm trừ doanh thu (vai trò SALES_TRADE_DISCOUNT, chưa ánh xạ thì SALES_DISCOUNT) / Có phải thu của đối tượng.' : 'Lập một chứng từ nháp: Nợ phải trả nhà cung cấp / Có giảm giá vốn hàng mua (vai trò PURCHASE_TRADE_DISCOUNT) — không định giá lại tồn kho.'} Chỉ dùng cho hóa đơn tiền hạch toán. Chứng từ này chỉ xử lý kế toán, chưa hoàn tất hồ sơ hóa đơn/VAT. Khi nhận hóa đơn phải đối chiếu khoản đã ghi nhận để tránh giảm hai lần.</p> : <p>{sales ? 'Hóa đơn điều chỉnh do công ty phát hành: nhập ký hiệu và số đầu tiên; các hóa đơn sau đánh số liên tiếp.' : 'Hóa đơn điều chỉnh do nhà cung cấp phát hành: nhập ký hiệu và số của chứng từ đầu tiên nhận được; các hóa đơn sau đánh số liên tiếp (sửa lại bằng cách hủy quyết toán nếu số thực tế khác).'}</p>}
        {!settle.byVoucher && <div className="form-row">
          <label>Ký hiệu HĐ<input value={settle.series} onChange={e => setSettle({ ...settle, series: e.target.value })} /></label>
          <label>Số HĐ đầu tiên<input value={settle.no} onChange={e => setSettle({ ...settle, no: e.target.value })} /></label>
          <label>Ngày hóa đơn<input type="date" value={settle.invoiceDate} onChange={e => setSettle({ ...settle, invoiceDate: e.target.value })} /></label>
          <label>Ngày hạch toán<input type="date" value={settle.postingDate} onChange={e => setSettle({ ...settle, postingDate: e.target.value })} /></label>
        </div>}
        {settle.byVoucher && <div className="form-row"><label>Ngày hạch toán<input type="date" value={settle.postingDate} onChange={e => setSettle({ ...settle, postingDate: e.target.value })} /></label></div>}
      </Modal>}
    </>
  )
}
