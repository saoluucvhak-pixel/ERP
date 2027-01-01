import { useCallback, useEffect, useRef, useState } from 'react'
import { get, type Period } from './api'
import { ErrorBox, ExportButton } from './common'
import { navStore } from './nav'
import { hasPermission } from './perms'
import { useCatalog } from './hooks'
import { QtyInput } from './QtyInput'
import { OverviewCards } from './Overview'
import type { Basis, OverviewData } from './overviewdata'
import { useFresh, useResetOnChange } from './fresh'
import { balanceOf, part, partNote, periodSummary, valueOf, type Part } from './dashboardparts'
import { useRemembered } from './remember'
import { countStockDocs } from './stockdocs'
import { maxAbs, pct } from './dashboardmath'
import { addMoney, formatDate, formatMoney, parseRate, today } from './money'

interface TbRow { accountId: string; accountCode: string; accountName: string; closingDebit: string; closingCredit: string }
interface Aging { bucketLabels: string[]; rows: { notDue: string; dueToday: string; noDueDate: string; buckets: string[]; unappliedCredits: string; net: string }[] }
interface PlanBucket { label: string; inflow: string; inflowDocs: number; outflow: string; outflowAccepted: string; outflowDocs: number; net: string; closingCash: string; foreign: { currency: string; inflow: string; outflow: string }[] }
interface PlanRate { currency: string; receivableRate: string; payableRate: string; date: string | null; source: string }
interface Plan { openingCash: string; buckets: PlanBucket[]; totalInflow: string; totalOutflow: string; endingCash: string; notes: string[]; rates: PlanRate[] }
interface AgingAccount { code: string; name: string; nature: string; data: Aging }
/** Nhóm số liệu tải cùng lúc theo ngày đang xem; mỗi khối giữ trạng thái riêng (có số, thiếu quyền, lỗi). */
interface Core { tb: Part<{ isBalanced: boolean; rows: TbRow[] }>; recon: Part<{ isReconciled: boolean }>; draft: Part<number>; submitted: Part<number>; approved: Part<number>; stockDrafts: Part<number>
  vat: Part<{ netPayable: string | null }>; aging: Part<AgingAccount[]> }

function Bar({ value, max, tone = 'var(--accent, #2b6cb0)' }: { value: string; max: string; tone?: string }) {
  return <div style={{ background: 'var(--line)', borderRadius: 3, height: 8, minWidth: 80 }}><div style={{ width: `${pct(value, max)}%`, background: tone, height: 8, borderRadius: 3 }} /></div>
}

/** Phần ngoại tệ nằm trong số thu hoặc chi của một khoảng, vd "1.000 USD". */
const foreignPart = (b: PlanBucket, side: 'inflow' | 'outflow') => b.foreign.filter(f => f[side] !== '0').map(f => `${formatMoney(f[side])} ${f.currency}`).join(', ')

/** Tổng quan: số dư tiền, công nợ, tuổi nợ, việc đang chờ, tình trạng kiểm soát. Chỉ đọc; mục nào người dùng không đủ quyền xem thì hiện "—". */
export function DashboardView() {
  const { accounts } = useCatalog()
  // ERP 22: kỳ kế toán có trạng thái riêng (đang tải, lỗi, thiếu quyền, có số); lỗi /periods không thành danh sách rỗng.
  const [periodsPart, setPeriodsPart] = useState<Part<Period[]> | null>(null)   // null: chưa tải xong
  const loadedPeriods = valueOf(periodsPart)
  // Tỷ giá người xem thử: chỉ dùng cho bản dự báo đang mở, không lưu. `applied` là tỷ giá của số đang hiện; ô nhập giữ nguyên khi tải lại.
  const [rates, setRates] = useState<Record<string, string>>({})
  const [applied, setApplied] = useState<Record<string, string>>({})
  // Ngày xem và góc nhìn được nhớ: mở B02, sổ, kho rồi quay lại vẫn đúng kỳ đang xem.
  const [view, setView] = useRemembered<{ asOf: string; basis: Basis }>('dashboard', () => ({ asOf: today(), basis: 'Fiscal' }))
  const { asOf, basis } = view
  const { value: overview, load: fetchOverview } = useFresh<OverviewData>(`${asOf}|${basis}`)
  const periodFrom = overview?.from ?? `${asOf.slice(0, 4)}-01-01`
  const month1 = asOf.slice(0, 8) + '01'

  // Mỗi nhóm số liệu gắn với ngày đang xem (useFresh): đổi ngày thì số cũ biến mất ngay; phản hồi của ngày cũ hay của lần tải trước về muộn đều bị bỏ.
  // Tuổi nợ tải cùng nhóm với bảng cân đối, nên "Tải lại" cập nhật cả chi tiết tuổi nợ và thẻ công nợ.
  const core = useFresh<Core>(asOf)
  const { load: fetchCore } = core
  const loadCore = useCallback(() => fetchCore(async () => {
    const total = async (path: string) => (await get<{ total: number }>(path)).total
    const [t, r, d, s, a, st, v, ag] = await Promise.allSettled([
      get<{ isBalanced: boolean; rows: TbRow[] }>(`/reports/trial-balance?from=${asOf.slice(0, 4)}-01-01&to=${asOf}&rollup=false`),
      get<{ isReconciled: boolean }>(`/reports/subledger-reconciliation?asOf=${asOf}`),
      total('/vouchers?status=Draft&take=1'), total('/vouchers?status=Submitted&take=1'), total('/vouchers?status=Approved&take=1'),
      countStockDocs({ status: 'Draft' }),
      get<{ netPayable: string | null }>(`/vat/payable-summary?from=${month1}&to=${asOf}`),
      get<{ code: string; name: string; nature: string; report: Aging }[]>(`/reports/aging-all?asOf=${asOf}`),
    ])
    const agingPart = part(ag)
    return { tb: part(t), recon: part(r), draft: part(d), submitted: part(s), approved: part(a), stockDrafts: part(st), vat: part(v),
      aging: agingPart.state === 'ready' ? { state: 'ready' as const, value: agingPart.value.map(x => ({ code: x.code, name: x.name, nature: x.nature, data: x.report })) } : agingPart }
  }).catch(() => undefined), [fetchCore, asOf, month1])
  useEffect(() => { loadCore() }, [loadCore])

  const ratesQuery = Object.entries(applied).filter(([, r]) => r.trim() !== '').map(([c, r]) => `${c}:${parseRate(r)}`).join(',')
  // Khóa chỉ là ngày: đổi tỷ giá thử thì tải lại mà vẫn giữ bảng và ô tỷ giá đang gõ trên màn.
  const plan = useFresh<Part<Plan>>(asOf)
  const { load: fetchPlan } = plan
  const loadPlan = useCallback(() => fetchPlan(async () => part(await Promise.allSettled([get<Plan>(`/cycles/finance/cash-plan?asOf=${asOf}&weeks=8${ratesQuery ? `&rates=${encodeURIComponent(ratesQuery)}` : ''}`)]).then(([x]) => x)))
    .catch(() => undefined), [fetchPlan, asOf, ratesQuery])
  useEffect(() => { loadPlan() }, [loadPlan])

  // Tải riêng, không chờ các số liệu nặng: nút Đối chiếu dữ liệu cần biết kỳ đang xem để mở đúng kỳ và tự chạy.
  const periodsSeq = useRef(0)
  const loadPeriods = useCallback(() => {
    const mine = ++periodsSeq.current
    Promise.allSettled([get<Period[]>('/periods')]).then(([r]) => { if (mine !== periodsSeq.current) return; try { setPeriodsPart(part(r)) } catch { /* ngữ cảnh cũ: bỏ */ } })
  }, [])
  useEffect(() => { loadPeriods() }, [loadPeriods])
  const badRate = Object.values(rates).some(r => r.trim() !== '' && !(Number(parseRate(r)) > 0))
  const [overviewError, setOverviewError] = useState<unknown>(null)
  useResetOnChange(`${asOf}|${basis}`, () => setOverviewError(null))
  const loadOverview = useCallback(() => { fetchOverview(() => get<OverviewData>(`/dashboard/overview?asOf=${asOf}&basis=${basis}`)).then(() => setOverviewError(null), setOverviewError) }, [fetchOverview, asOf, basis])
  useEffect(() => { loadOverview() }, [loadOverview])
  const reload = () => { loadCore(); loadPlan(); loadPeriods(); loadOverview() }

  const c = core.value, tb = c?.tb, agingPart = c?.aging
  const tbData = valueOf(tb), aging = valueOf(agingPart), recon = valueOf(c?.recon), vat = valueOf(c?.vat)
  const planData = valueOf(plan.value)
  const count = (p: Part<number> | undefined) => valueOf(p)
  const counts = c && { draft: count(c.draft), submitted: count(c.submitted), approved: count(c.approved), stockDrafts: count(c.stockDrafts) }
  const cashNote = partNote(tb, 'số dư tiền')
  const cash = accounts.filter(a => a.cashKind !== 'None' && a.isPostable).map(a => ({ a, v: balanceOf(tb, a.id) })).filter(x => x.v == null ? x.a.isActive : x.v !== '0' || x.a.isActive)
  const maxCash = maxAbs(cash.flatMap(x => x.v == null ? [] : [x.v]))
  const periodInfo = periodSummary(periodsPart, asOf)
  const current = periodInfo.ready ? periodInfo.current : undefined
  const todo = counts && Object.values(counts).every(n => n != null) ? (counts.draft ?? 0) + (counts.submitted ?? 0) + (counts.approved ?? 0) + (counts.stockDrafts ?? 0) : null
  const reloading = (core.value != null && !core.ready) || (plan.value != null && !plan.ready)
  const planPending = Object.keys(rates).some(k => (rates[k] ?? '').trim() !== (applied[k] ?? '').trim())

  const scope = (text: string) => <span className="muted" style={{ fontWeight: 400 }}> · {text}</span>
  const countCell = (p: Part<number> | undefined) => p?.state === 'ready' ? p.value : <span className="muted" title={partNote(p, 'số này') ?? undefined}>—</span>
  const agingNote = partNote(agingPart, 'tuổi nợ')

  return (
    <>
      <div className="toolbar"><h2>Tổng quan</h2><label>Đến ngày<input type="date" value={asOf} onChange={e => e.target.value && setView(x => ({ ...x, asOf: e.target.value }))} /></label>
        <label>Tính từ<select value={basis} onChange={e => setView(x => ({ ...x, basis: e.target.value as Basis }))}><option value="Fiscal">Đầu niên độ kế toán</option><option value="Calendar">Đầu năm dương lịch</option></select></label>
        {overview && <span className="muted">{formatDate(overview.from)} – {formatDate(overview.asOf)}{basis === 'Fiscal' && !overview.fiscalStart ? ' (chưa mở niên độ chứa ngày này nên tính từ 01/01)' : ''}</span>}
        <button onClick={reload}>Tải lại</button>
        {reloading && <span className="muted" role="status">Đang tải lại…</span>}
        {hasPermission('report.view') && <button disabled={!loadedPeriods} title={periodInfo.ready ? undefined : periodInfo.note} onClick={() => navStore.go?.('reconciliation', undefined, current && { periodId: current.id })}>Đối chiếu dữ liệu</button>}</div>
      <ErrorBox error={overviewError} />
      <OverviewCards data={overview} aging={aging} agingNote={agingNote} vat={vat?.netPayable ?? null} vatNote={partNote(c?.vat, 'thuế GTGT tháng này')} />

      <div style={{ display: 'flex', gap: 12, flexWrap: 'wrap', alignItems: 'flex-start' }}>
        <div className="panel" style={{ flex: '1 1 380px' }} data-section="cash">
          <strong>Tiền theo tài khoản{scope(`số dư cuối ngày ${formatDate(asOf)}`)}</strong>
          {cashNote && <p className={tb?.state === 'error' ? 'msg error' : 'muted'} role="status">{cashNote}</p>}
          <table className="grid"><tbody>{cash.map(x => (
            <tr key={x.a.id} style={{ cursor: 'pointer' }} onClick={() => navStore.go?.('ledger', undefined, { ledger: { accountId: x.a.id, from: periodFrom, to: asOf } })}>
              <td>{x.a.code} – {x.a.name}</td><td style={{ width: 120 }}>{x.v != null && <Bar value={x.v} max={maxCash} tone={x.v.startsWith('-') ? 'var(--danger)' : undefined} />}</td>
              <td className="num" style={{ color: x.v?.startsWith('-') ? 'var(--danger)' : undefined }}>{x.v == null ? <span className="muted" title={cashNote ?? undefined}>—</span> : formatMoney(x.v)}</td></tr>))}
            {cash.length === 0 && <tr><td className="muted">Chưa có tài khoản tiền (đánh dấu loại quỹ/ngân hàng ở Danh mục → Hệ thống tài khoản).</td></tr>}</tbody></table>
        </div>

        <div className="panel" style={{ flex: '1 1 380px' }} data-section="todo">
          <strong>Việc đang chờ {todo != null && <span className="badge">{todo}</span>}{scope('hiện tại, không theo ngày xem')}</strong>
          <table className="grid"><tbody>
            <tr style={{ cursor: 'pointer' }} onClick={() => navStore.go?.('vouchers', undefined, { list: { status: 'Draft' } })}><td>Chứng từ nháp</td><td className="num">{countCell(c?.draft)}</td></tr>
            <tr style={{ cursor: 'pointer' }} onClick={() => navStore.go?.('vouchers', undefined, { list: { status: 'Submitted' } })}><td>Chứng từ chờ duyệt</td><td className="num">{countCell(c?.submitted)}</td></tr>
            <tr style={{ cursor: 'pointer' }} onClick={() => navStore.go?.('vouchers', undefined, { list: { status: 'Approved' } })}><td>Chứng từ đã duyệt, chờ ghi sổ</td><td className="num">{countCell(c?.approved)}</td></tr>
            <tr style={{ cursor: 'pointer' }} onClick={() => navStore.go?.('stock', undefined, { stockTab: 'docs', list: { status: 'Draft' } })}><td>Phiếu kho nháp</td><td className="num">{countCell(c?.stockDrafts)}</td></tr>
          </tbody></table>
        </div>
      </div>

      {plan.value?.state === 'error' && <p className="msg error" role="status">{partNote(plan.value, 'kế hoạch tiền')}</p>}
      {planData && <div className="panel" data-section="cash-plan">
        <div className="toolbar">
          <strong>Kế hoạch tiền theo ngày đáo hạn{scope(`8 tuần từ ${formatDate(asOf)}`)}</strong>
          <span className="muted">dự báo từ hạn thanh toán của hóa đơn bán, mua còn nợ và lịch trả nợ vay; khoản ngoại tệ quy đổi theo {ratesQuery ? 'tỷ giá thử đã áp dụng' : 'tỷ giá hiện hành'}; số dư đầu = tiền mặt + ngân hàng đã ghi sổ ({formatMoney(planData.openingCash)})</span>
          <ExportButton fileName={`Ke_hoach_tien_${asOf}`} sheet="Kế hoạch tiền" title="Kế hoạch tiền theo ngày đáo hạn" subtitle={`Từ ngày ${asOf.split('-').reverse().join('/')}, số dư tiền đầu kỳ ${formatMoney(planData.openingCash)}`}
            columns={[{ header: 'Khoảng thời gian', width: 30 }, { header: 'Thu dự kiến', numeric: true }, { header: 'Chi dự kiến', numeric: true }, { header: 'Trong đó đã chấp nhận chi', numeric: true }, { header: 'Thu − chi', numeric: true }, { header: 'Số dư tiền cuối khoảng', numeric: true }, { header: 'Trong đó thu ngoại tệ' }, { header: 'Trong đó chi ngoại tệ' }]}
            rows={planData.buckets.map(b => [b.label, b.inflow, b.outflow, b.outflowAccepted, b.net, b.closingCash, foreignPart(b, 'inflow'), foreignPart(b, 'outflow')])} />
        </div>
        {planData.rates.length > 0 && <div className="toolbar" role="group" aria-label="Tỷ giá quy đổi">
          {planData.rates.map(r => <label key={r.currency}>1 {r.currency}: thu {formatMoney(r.receivableRate)}, chi {formatMoney(r.payableRate)} <span className="muted">{r.source}{r.date && `, ${formatDate(r.date)}`}</span>
            <QtyInput inputMode="decimal" className="num" style={{ width: 110 }} placeholder="Tỷ giá thử" aria-label={`Tỷ giá thử ${r.currency}`} value={rates[r.currency] ?? ''} onChange={e => setRates(x => ({ ...x, [r.currency]: e.target.value }))} /></label>)}
          <button disabled={!plan.ready || badRate} onClick={() => setApplied({ ...rates })}>Tính lại</button>
          {Object.keys(rates).length + Object.keys(applied).length > 0 && <button disabled={!plan.ready} onClick={() => { setRates({}); setApplied({}) }}>Dùng tỷ giá trên sổ</button>}
          {planPending && <span className="muted">Tỷ giá thử vừa gõ chưa áp dụng: bấm "Tính lại".</span>}
        </div>}
        <table className="grid">
          <thead><tr><th>Khoảng thời gian</th><th className="num">Thu dự kiến</th><th className="num">Chi dự kiến</th><th className="num">Đã chấp nhận chi</th><th className="num">Số dư tiền cuối khoảng</th></tr></thead>
          <tbody>{planData.buckets.map(b => (
            <tr key={b.label} style={{ cursor: b.inflowDocs + b.outflowDocs > 0 ? 'pointer' : undefined }} onClick={() => b.outflowDocs > 0 ? navStore.go?.('procurement', 'Purchase') : b.inflowDocs > 0 ? navStore.go?.('revenue', 'Sales') : undefined}>
              <td>{b.label}</td><td className="num">{b.inflow === '0' ? '' : `${formatMoney(b.inflow)} (${b.inflowDocs})`}{foreignPart(b, 'inflow') && <div className="muted">gồm {foreignPart(b, 'inflow')}</div>}</td><td className="num">{b.outflow === '0' ? '' : `${formatMoney(b.outflow)} (${b.outflowDocs})`}{foreignPart(b, 'outflow') && <div className="muted">gồm {foreignPart(b, 'outflow')}</div>}</td>
              <td className="num">{b.outflowAccepted === '0' ? '' : formatMoney(b.outflowAccepted)}</td>
              <td className="num" style={{ color: b.closingCash.startsWith('-') ? 'var(--danger)' : undefined, fontWeight: 600 }}>{formatMoney(b.closingCash)}</td></tr>))}
          </tbody>
          <tfoot><tr><td>Cộng</td><td className="num">{formatMoney(planData.totalInflow)}</td><td className="num">{formatMoney(planData.totalOutflow)}</td><td /><td className="num">{formatMoney(planData.endingCash)}</td></tr></tfoot>
        </table>
        {planData.notes.map((n, i) => <p key={i} className="muted">{n}</p>)}
        {planData.buckets.some(b => b.closingCash.startsWith('-')) && <p style={{ color: 'var(--danger)' }}>Số dư tiền dự kiến âm ở một khoảng: cần chuẩn bị tiền, vay hoặc đàm phán lại hạn thanh toán.</p>}
      </div>}

      {agingNote && agingPart && <p className={agingPart.state === 'error' ? 'msg error' : 'muted'} role="status">{agingNote}</p>}
      {aging && aging.length > 0 && <details className="panel" data-section="aging"><summary><strong>Tuổi nợ chi tiết theo tài khoản{scope(`đến ngày ${formatDate(asOf)}`)}</strong></summary>
        {aging.map(x => {
          const cols = [{ label: 'Chưa có hạn', v: addMoney(x.data.rows.map(r => r.noDueDate)) }, { label: 'Chưa đến hạn', v: addMoney(x.data.rows.map(r => r.notDue)) }, { label: 'Đến hạn hôm nay', v: addMoney(x.data.rows.map(r => r.dueToday)) }, ...x.data.bucketLabels.map((l, i) => ({ label: `Quá hạn ${l} ngày`, v: addMoney(x.data.rows.map(r => r.buckets[i])) }))]
          const max = maxAbs(cols.map(c => c.v))
          // Trả trước (ứng trước) chưa đối trừ không nằm trong nhóm hạn nợ nào: tách riêng để "Sau đối trừ" khớp số dư sổ cái của tài khoản cùng ngày.
          const credits = addMoney(x.data.rows.map(r => r.unappliedCredits)), net = addMoney(x.data.rows.map(r => r.net))
          return <div key={x.code} style={{ marginTop: 8 }}><div className="muted">{x.code} – {x.name} ({x.nature === 'Receivable' ? 'phải thu' : 'phải trả'})</div>
            <table className="grid"><tbody>{cols.map((c, i) => <tr key={i}><td style={{ width: 160 }}>{c.label}</td><td><Bar value={c.v} max={max} tone={i < 3 ? undefined : 'var(--danger)'} /></td><td className="num">{formatMoney(c.v)}</td></tr>)}</tbody>
              {credits !== '0' && <tfoot><tr data-kind="credits"><td>{x.nature === 'Receivable' ? 'Khách trả trước, chưa đối trừ' : 'Trả trước người bán, chưa đối trừ'}</td><td /><td className="num">{formatMoney('-' + credits)}</td></tr>
                <tr data-kind="net"><td>Sau đối trừ (khớp sổ cái)</td><td /><td className="num">{formatMoney(net)}</td></tr></tfoot>}</table></div>
        })}
      </details>}

      <div className="panel" data-section="controls">
        <strong>Kiểm soát{scope(`đến ngày ${formatDate(asOf)}`)}</strong>
        <ul style={{ margin: '6px 0 0', paddingLeft: 18 }}>
          <li style={{ color: tbData == null ? undefined : tbData.isBalanced ? 'var(--ok)' : 'var(--danger)' }}>{tbData == null ? `Bảng cân đối số phát sinh: ${partNote(tb, 'bảng cân đối') ?? ''}` : tbData.isBalanced ? '✓ Bảng cân đối số phát sinh cân (tổng Nợ = tổng Có)' : '✗ Bảng cân đối số phát sinh KHÔNG cân — kiểm tra ngay'}</li>
          <li style={{ color: recon == null ? undefined : recon.isReconciled ? 'var(--ok)' : 'var(--danger)' }}>{recon == null ? `Đối chiếu công nợ: ${partNote(c?.recon, 'đối chiếu công nợ') ?? ''}` : recon.isReconciled ? '✓ Sổ chi tiết công nợ khớp sổ cái' : '✗ Sổ chi tiết công nợ lệch sổ cái — xem màn Công nợ'}</li>
          {!periodInfo.ready && <li data-kind="periods" className={periodInfo.retry ? 'msg error' : 'muted'} role="status">{periodInfo.note}{periodInfo.retry && <> <button type="button" onClick={loadPeriods}>Tải lại kỳ</button></>}</li>}
          {periodInfo.ready && <>
            <li>{current ? `Kỳ chứa ngày ${formatDate(asOf)}: kỳ ${current.periodNo} (${formatDate(current.startDate)} → ${formatDate(current.endDate)}) — ${current.status === 'Open' ? 'đang mở' : 'ĐÃ KHÓA, không ghi sổ được'}` : `Chưa có kỳ kế toán chứa ngày ${formatDate(asOf)} (mở năm tài chính ở Thiết lập)`}</li>
            <li>{periodInfo.open.length} kỳ đang mở / {periodInfo.total} kỳ trong năm tài chính{periodInfo.open.length > 1 ? ` — kỳ mở cũ nhất: ${periodInfo.open[0].periodNo}` : ''}</li>
          </>}
        </ul>
      </div>
    </>
  )
}
