import { useCallback, useEffect, useState } from 'react'
import { get, type Period } from './api'
import { ErrorBox, ExportButton } from './common'
import { navStore } from './nav'
import { hasPermission } from './perms'
import { useAction, useCatalog } from './hooks'
import { QtyInput } from './QtyInput'
import { OverviewCards } from './Overview'
import type { Basis, OverviewData } from './overviewdata'
import { useFresh, useResetOnChange } from './fresh'
import { useRemembered } from './remember'
import { countStockDocs } from './stockdocs'
import { maxAbs, pct } from './dashboardmath'
import { addMoney, formatDate, formatMoney, parseRate, today } from './money'

interface TbRow { accountId: string; accountCode: string; accountName: string; closingDebit: string; closingCredit: string }
interface Aging { bucketLabels: string[]; rows: { notDue: string; dueToday: string; noDueDate: string; buckets: string[] }[] }
interface PlanBucket { label: string; inflow: string; inflowDocs: number; outflow: string; outflowAccepted: string; outflowDocs: number; net: string; closingCash: string; foreign: { currency: string; inflow: string; outflow: string }[] }
interface PlanRate { currency: string; receivableRate: string; payableRate: string; date: string | null; source: string }
interface Plan { openingCash: string; buckets: PlanBucket[]; totalInflow: string; totalOutflow: string; endingCash: string; notes: string[]; rates: PlanRate[] }
interface Counts { draft: number | null; submitted: number | null; approved: number | null; stockDrafts: number | null }

function Bar({ value, max, tone = 'var(--accent, #2b6cb0)' }: { value: string; max: string; tone?: string }) {
  return <div style={{ background: 'var(--line)', borderRadius: 3, height: 8, minWidth: 80 }}><div style={{ width: `${pct(value, max)}%`, background: tone, height: 8, borderRadius: 3 }} /></div>
}

/** Phần ngoại tệ nằm trong số thu hoặc chi của một khoảng, vd "1.000 USD". */
const foreignPart = (b: PlanBucket, side: 'inflow' | 'outflow') => b.foreign.filter(f => f[side] !== '0').map(f => `${formatMoney(f[side])} ${f.currency}`).join(', ')

/** Tổng quan: số dư tiền, công nợ, tuổi nợ, việc đang chờ, tình trạng kiểm soát. Chỉ đọc; mục nào người dùng không đủ quyền xem thì hiện "—". */
export function DashboardView() {
  const { accounts } = useCatalog()
  const [tb, setTb] = useState<{ isBalanced: boolean; rows: TbRow[] } | null>(null)
  const [aging, setAging] = useState<{ code: string; name: string; nature: string; data: Aging }[]>([])
  const [counts, setCounts] = useState<Counts | null>(null)
  const [loadedPeriods, setPeriods] = useState<Period[] | null>(null)   // null: chưa tải xong
  const periods = loadedPeriods ?? []
  const [recon, setRecon] = useState<boolean | null>(null)
  const [vat, setVat] = useState<string | null>(null)
  const [plan, setPlan] = useState<Plan | null>(null)
  // Tỷ giá người xem thử: chỉ dùng cho bản dự báo đang mở, không lưu.
  const [rates, setRates] = useState<Record<string, string>>({})
  const { busy, error, run } = useAction()
  // Ngày xem và góc nhìn được nhớ: mở B02, sổ, kho rồi quay lại vẫn đúng kỳ đang xem.
  const [view, setView] = useRemembered<{ asOf: string; basis: Basis }>('dashboard', () => ({ asOf: today(), basis: 'Fiscal' }))
  const { asOf, basis } = view
  const { value: overview, load: fetchOverview } = useFresh<OverviewData>(`${asOf}|${basis}`)
  const periodFrom = overview?.from ?? `${asOf.slice(0, 4)}-01-01`
  const month1 = asOf.slice(0, 8) + '01'

  const load = useCallback(() => run(async () => {
    const total = async (path: string) => (await get<{ total: number }>(path)).total
    const [t, r, d, s, a, st, v, pl] = await Promise.allSettled([
      get<{ isBalanced: boolean; rows: TbRow[] }>(`/reports/trial-balance?from=${asOf.slice(0, 4)}-01-01&to=${asOf}&rollup=false`),
      get<{ isReconciled: boolean }>(`/reports/subledger-reconciliation?asOf=${asOf}`),
      total('/vouchers?status=Draft&take=1'), total('/vouchers?status=Submitted&take=1'), total('/vouchers?status=Approved&take=1'),
      countStockDocs({ status: 'Draft' }),
      get<{ netPayable: string | null }>(`/vat/payable-summary?from=${month1}&to=${asOf}`),
      get<Plan>(`/cycles/finance/cash-plan?asOf=${asOf}&weeks=8`),
    ])
    setTb(t.status === 'fulfilled' ? t.value : null)
    setRecon(r.status === 'fulfilled' ? r.value.isReconciled : null)
    setCounts({ draft: d.status === 'fulfilled' ? d.value : null, submitted: s.status === 'fulfilled' ? s.value : null, approved: a.status === 'fulfilled' ? a.value : null,
      stockDrafts: st.status === 'fulfilled' ? st.value : null })
    setVat(v.status === 'fulfilled' ? v.value.netPayable : null)
    setPlan(pl.status === 'fulfilled' ? pl.value : null)
  }), [run, asOf, month1])
  useEffect(() => { load() }, [load])
  // Tải riêng, không chờ các số liệu nặng: nút Đối chiếu dữ liệu cần biết kỳ đang xem để mở đúng kỳ và tự chạy.
  const loadPeriods = useCallback(() => { get<Period[]>('/periods').then(setPeriods, () => setPeriods([])) }, [])
  useEffect(() => { loadPeriods() }, [loadPeriods])
  const badRate = Object.values(rates).some(r => r.trim() !== '' && !(Number(parseRate(r)) > 0))
  const planWith = (typed: Record<string, string>) => run(async () => {
    const q = Object.entries(typed).filter(([, r]) => r.trim() !== '').map(([c, r]) => `${c}:${parseRate(r)}`).join(',')
    setPlan(await get<Plan>(`/cycles/finance/cash-plan?asOf=${asOf}&weeks=8&rates=${encodeURIComponent(q)}`))
  })
  const [overviewError, setOverviewError] = useState<unknown>(null)
  useResetOnChange(`${asOf}|${basis}`, () => setOverviewError(null))
  const loadOverview = useCallback(() => { fetchOverview(() => get<OverviewData>(`/dashboard/overview?asOf=${asOf}&basis=${basis}`)).then(() => setOverviewError(null), setOverviewError) }, [fetchOverview, asOf, basis])
  useEffect(() => { loadOverview() }, [loadOverview])

  // Aging of every receivable / payable account, one request.
  useEffect(() => {
    get<{ code: string; name: string; nature: string; report: Aging }[]>(`/reports/aging-all?asOf=${asOf}`)
      .then(r => setAging(r.map(x => ({ code: x.code, name: x.name, nature: x.nature, data: x.report }))))
      .catch(() => setAging([]))
  }, [asOf])

  const bal = (id: string) => { const r = tb?.rows.find(x => x.accountId === id); return r ? addMoney([r.closingDebit, '-' + r.closingCredit]) : '0' }
  const cash = accounts.filter(a => a.cashKind !== 'None' && a.isPostable).map(a => ({ a, v: bal(a.id) })).filter(x => x.v !== '0' || x.a.isActive)
  const maxCash = maxAbs(cash.map(x => x.v))
  const open = periods.filter(p => p.status === 'Open')
  const current = periods.find(p => p.startDate <= asOf && asOf <= p.endDate)
  const todo = counts && (counts.draft ?? 0) + (counts.submitted ?? 0) + (counts.approved ?? 0) + (counts.stockDrafts ?? 0)

  return (
    <>
      <div className="toolbar"><h2>Tổng quan</h2><label>Đến ngày<input type="date" value={asOf} onChange={e => e.target.value && setView(x => ({ ...x, asOf: e.target.value }))} /></label>
        <label>Tính từ<select value={basis} onChange={e => setView(x => ({ ...x, basis: e.target.value as Basis }))}><option value="Fiscal">Đầu niên độ kế toán</option><option value="Calendar">Đầu năm dương lịch</option></select></label>
        {overview && <span className="muted">{formatDate(overview.from)} – {formatDate(overview.asOf)}{basis === 'Fiscal' && !overview.fiscalStart ? ' (chưa mở niên độ chứa ngày này nên tính từ 01/01)' : ''}</span>}
        <button onClick={() => { load(); loadPeriods(); loadOverview() }} disabled={busy}>Tải lại</button>
        {hasPermission('report.view') && <button disabled={!loadedPeriods} onClick={() => navStore.go?.('reconciliation', undefined, current && { periodId: current.id })}>Đối chiếu dữ liệu</button>}</div>
      <ErrorBox error={error ?? overviewError} />
      <OverviewCards data={overview} aging={aging} vat={vat} />

      <div style={{ display: 'flex', gap: 12, flexWrap: 'wrap', alignItems: 'flex-start' }}>
        <div className="panel" style={{ flex: '1 1 380px' }}>
          <strong>Tiền theo tài khoản</strong>
          <table className="grid"><tbody>{cash.map(x => (
            <tr key={x.a.id} style={{ cursor: 'pointer' }} onClick={() => navStore.go?.('ledger', undefined, { ledger: { accountId: x.a.id, from: periodFrom, to: asOf } })}>
              <td>{x.a.code} – {x.a.name}</td><td style={{ width: 120 }}><Bar value={x.v} max={maxCash} tone={x.v.startsWith('-') ? 'var(--danger)' : undefined} /></td>
              <td className="num" style={{ color: x.v.startsWith('-') ? 'var(--danger)' : undefined }}>{formatMoney(x.v)}</td></tr>))}
            {cash.length === 0 && <tr><td className="muted">Chưa có tài khoản tiền (đánh dấu loại quỹ/ngân hàng ở Danh mục → Hệ thống tài khoản).</td></tr>}</tbody></table>
        </div>

        <div className="panel" style={{ flex: '1 1 380px' }}>
          <strong>Việc đang chờ {todo != null && <span className="badge">{todo}</span>}</strong>
          <table className="grid"><tbody>
            <tr style={{ cursor: 'pointer' }} onClick={() => navStore.go?.('vouchers', undefined, { list: { status: 'Draft' } })}><td>Chứng từ nháp</td><td className="num">{counts?.draft ?? '—'}</td></tr>
            <tr style={{ cursor: 'pointer' }} onClick={() => navStore.go?.('vouchers', undefined, { list: { status: 'Submitted' } })}><td>Chứng từ chờ duyệt</td><td className="num">{counts?.submitted ?? '—'}</td></tr>
            <tr style={{ cursor: 'pointer' }} onClick={() => navStore.go?.('vouchers', undefined, { list: { status: 'Approved' } })}><td>Chứng từ đã duyệt, chờ ghi sổ</td><td className="num">{counts?.approved ?? '—'}</td></tr>
            <tr style={{ cursor: 'pointer' }} onClick={() => navStore.go?.('stock', undefined, { stockTab: 'docs', list: { status: 'Draft' } })}><td>Phiếu kho nháp</td><td className="num">{counts?.stockDrafts ?? '—'}</td></tr>
          </tbody></table>
        </div>
      </div>

      {plan && <div className="panel">
        <div className="toolbar">
          <strong>Kế hoạch tiền theo ngày đáo hạn</strong>
          <span className="muted">dự báo từ hạn thanh toán của hóa đơn bán, mua còn nợ và lịch trả nợ vay; khoản ngoại tệ quy đổi theo tỷ giá hiện hành; số dư đầu = tiền mặt + ngân hàng đã ghi sổ ({formatMoney(plan.openingCash)})</span>
          <ExportButton fileName={`Ke_hoach_tien_${asOf}`} sheet="Kế hoạch tiền" title="Kế hoạch tiền theo ngày đáo hạn" subtitle={`Từ ngày ${asOf.split('-').reverse().join('/')}, số dư tiền đầu kỳ ${formatMoney(plan.openingCash)}`}
            columns={[{ header: 'Khoảng thời gian', width: 30 }, { header: 'Thu dự kiến', numeric: true }, { header: 'Chi dự kiến', numeric: true }, { header: 'Trong đó đã chấp nhận chi', numeric: true }, { header: 'Thu − chi', numeric: true }, { header: 'Số dư tiền cuối khoảng', numeric: true }, { header: 'Trong đó thu ngoại tệ' }, { header: 'Trong đó chi ngoại tệ' }]}
            rows={plan.buckets.map(b => [b.label, b.inflow, b.outflow, b.outflowAccepted, b.net, b.closingCash, foreignPart(b, 'inflow'), foreignPart(b, 'outflow')])} />
        </div>
        {plan.rates.length > 0 && <div className="toolbar" role="group" aria-label="Tỷ giá quy đổi">
          {plan.rates.map(r => <label key={r.currency}>1 {r.currency}: thu {formatMoney(r.receivableRate)}, chi {formatMoney(r.payableRate)} <span className="muted">{r.source}{r.date && `, ${formatDate(r.date)}`}</span>
            <QtyInput inputMode="decimal" className="num" style={{ width: 110 }} placeholder="Tỷ giá thử" aria-label={`Tỷ giá thử ${r.currency}`} value={rates[r.currency] ?? ''} onChange={e => setRates(x => ({ ...x, [r.currency]: e.target.value }))} /></label>)}
          <button disabled={busy || badRate} onClick={() => planWith(rates)}>Tính lại</button>
          {Object.keys(rates).length > 0 && <button disabled={busy} onClick={() => { setRates({}); planWith({}) }}>Dùng tỷ giá trên sổ</button>}
        </div>}
        <table className="grid">
          <thead><tr><th>Khoảng thời gian</th><th className="num">Thu dự kiến</th><th className="num">Chi dự kiến</th><th className="num">Đã chấp nhận chi</th><th className="num">Số dư tiền cuối khoảng</th></tr></thead>
          <tbody>{plan.buckets.map(b => (
            <tr key={b.label} style={{ cursor: b.inflowDocs + b.outflowDocs > 0 ? 'pointer' : undefined }} onClick={() => b.outflowDocs > 0 ? navStore.go?.('procurement', 'Purchase') : b.inflowDocs > 0 ? navStore.go?.('revenue', 'Sales') : undefined}>
              <td>{b.label}</td><td className="num">{b.inflow === '0' ? '' : `${formatMoney(b.inflow)} (${b.inflowDocs})`}{foreignPart(b, 'inflow') && <div className="muted">gồm {foreignPart(b, 'inflow')}</div>}</td><td className="num">{b.outflow === '0' ? '' : `${formatMoney(b.outflow)} (${b.outflowDocs})`}{foreignPart(b, 'outflow') && <div className="muted">gồm {foreignPart(b, 'outflow')}</div>}</td>
              <td className="num">{b.outflowAccepted === '0' ? '' : formatMoney(b.outflowAccepted)}</td>
              <td className="num" style={{ color: b.closingCash.startsWith('-') ? 'var(--danger)' : undefined, fontWeight: 600 }}>{formatMoney(b.closingCash)}</td></tr>))}
          </tbody>
          <tfoot><tr><td>Cộng</td><td className="num">{formatMoney(plan.totalInflow)}</td><td className="num">{formatMoney(plan.totalOutflow)}</td><td /><td className="num">{formatMoney(plan.endingCash)}</td></tr></tfoot>
        </table>
        {plan.notes.map((n, i) => <p key={i} className="muted">{n}</p>)}
        {plan.buckets.some(b => b.closingCash.startsWith('-')) && <p style={{ color: 'var(--danger)' }}>Số dư tiền dự kiến âm ở một khoảng: cần chuẩn bị tiền, vay hoặc đàm phán lại hạn thanh toán.</p>}
      </div>}

      {aging.length > 0 && <details className="panel"><summary><strong>Tuổi nợ chi tiết theo tài khoản</strong></summary>
        {aging.map(x => {
          const cols = [{ label: 'Chưa có hạn', v: addMoney(x.data.rows.map(r => r.noDueDate)) }, { label: 'Chưa đến hạn', v: addMoney(x.data.rows.map(r => r.notDue)) }, { label: 'Đến hạn hôm nay', v: addMoney(x.data.rows.map(r => r.dueToday)) }, ...x.data.bucketLabels.map((l, i) => ({ label: `Quá hạn ${l} ngày`, v: addMoney(x.data.rows.map(r => r.buckets[i])) }))]
          const max = maxAbs(cols.map(c => c.v))
          return <div key={x.code} style={{ marginTop: 8 }}><div className="muted">{x.code} – {x.name} ({x.nature === 'Receivable' ? 'phải thu' : 'phải trả'})</div>
            <table className="grid"><tbody>{cols.map((c, i) => <tr key={i}><td style={{ width: 160 }}>{c.label}</td><td><Bar value={c.v} max={max} tone={i < 3 ? undefined : 'var(--danger)'} /></td><td className="num">{formatMoney(c.v)}</td></tr>)}</tbody></table></div>
        })}
      </details>}

      <div className="panel">
        <strong>Kiểm soát</strong>
        <ul style={{ margin: '6px 0 0', paddingLeft: 18 }}>
          <li style={{ color: tb == null ? undefined : tb.isBalanced ? 'var(--ok)' : 'var(--danger)' }}>{tb == null ? 'Bảng cân đối số phát sinh: không xem được' : tb.isBalanced ? '✓ Bảng cân đối số phát sinh cân (tổng Nợ = tổng Có)' : '✗ Bảng cân đối số phát sinh KHÔNG cân — kiểm tra ngay'}</li>
          <li style={{ color: recon == null ? undefined : recon ? 'var(--ok)' : 'var(--danger)' }}>{recon == null ? 'Đối chiếu công nợ: không xem được' : recon ? '✓ Sổ chi tiết công nợ khớp sổ cái' : '✗ Sổ chi tiết công nợ lệch sổ cái — xem màn Công nợ'}</li>
          <li>{current ? `Kỳ hiện tại: kỳ ${current.periodNo} (${formatDate(current.startDate)} → ${formatDate(current.endDate)}) — ${current.status === 'Open' ? 'đang mở' : 'ĐÃ KHÓA, không ghi sổ được'}` : 'Chưa có kỳ kế toán chứa ngày hôm nay (mở năm tài chính ở Thiết lập)'}</li>
          <li>{open.length} kỳ đang mở / {periods.length} kỳ trong năm tài chính{open.length > 1 ? ` — kỳ mở cũ nhất: ${open[0].periodNo}` : ''}</li>
        </ul>
      </div>
    </>
  )
}
