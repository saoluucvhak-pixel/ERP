import { Suspense, lazy, useCallback, useEffect, useRef, useState } from 'react'
import { get, post, type Period } from './api'
import { askText } from './ask'
import { DepreciationPreviewTable, type DepreciationPreview } from './AssetAllocation'
import { ExpenseAllocationReport } from './AssetExpenseSplit'
import { AssetUsagePanel } from './AssetUsage'
import { DoneMsg, ErrorBox } from './common'
import { type Info, doneOf, voucherLink, type DoneOf } from './done'
import { MonthFormButtons } from './FormPrint'
import { useFresh } from './fresh'
import { useAction, useCatalog } from './hooks'
import { loadPart } from './loadpart'
import { formatDate, formatMoney, formatMonth, today } from './money'
import { navStore } from './nav'
import { loadFormPrint } from './printdata'
import { depreciationForm, type DepreciationPrint } from './voucherform'

const TaxDepreciationPanel = lazy(() => loadPart(import('./TaxDepreciation')).then(m => ({ default: m.TaxDepreciationPanel })))

interface Card { id: string; code: string; name: string; status: string; method?: string; unitName?: string | null; totalUnits?: string | null; scheduleStartDate: string }
interface Run { id: string; periodStart: string; periodEnd: string; status: 'Active' | 'Reversed'; voucherId: string | null }
interface ReconRow { accountId: string; accountCode: string; kind: string; registerBalance: string; ledgerBalance: string; difference: string; parts?: { group: string; registerBalance: string }[] | null }

interface ReconDetail { cards: { assetId: string; code: string; name: string; group: string; registerBalance: string; sourceAmount: string; missingSource: boolean }[]; unlinked: { voucherId: string; voucherNumber: string; postingDate: string; description: string | null; amount: string }[] }
interface Bridge { accountId: string; accountCode: string; group: string; opening: string; increase: string; decrease: string; allocation: string; adjustment: string; closing: string; gap: string }

/** Tách số theo thẻ của từng tài khoản: theo nhóm, từng thẻ, bút toán chưa gắn thẻ, và cầu nối đầu kỳ – cuối kỳ. */
function ReconcileBreakdown({ rows, asOf }: { rows: ReconRow[]; asOf: string }) {
  const { error, run } = useAction()
  const [detail, setDetail] = useState<{ owner: string; code: string; data: ReconDetail } | null>(null)
  const [from, setFrom] = useState(`${asOf.slice(0, 7)}-01`)
  const { value: bridge, load: fetchBridge } = useFresh<Bridge[]>(`${from}|${asOf}`)
  return <>
    <ErrorBox error={error} />
    <div className="toolbar">{rows.map(r => <button key={r.accountId} onClick={() => run(async () => setDetail({ owner: asOf, code: r.accountCode, data: await get<ReconDetail>(`/assets/reconciliation/accounts/${r.accountId}?asOf=${asOf}`) }))}>Từng thẻ TK {r.accountCode}</button>)}</div>
    {rows.some(r => (r.parts?.length ?? 0) > 1) && <p className="muted">{rows.filter(r => (r.parts?.length ?? 0) > 1).map(r => `TK ${r.accountCode} gồm ${r.parts!.map(p => `${p.group} ${formatMoney(p.registerBalance)}`).join(', ')}`).join('; ')}. Tổng của tài khoản chỉ so một lần với sổ cái.</p>}
    {detail?.owner === asOf && <>
      <div className="scroll"><table className="grid" aria-label="Số theo từng thẻ"><thead><tr><th>Mã thẻ</th><th>Tên</th><th>Loại</th><th className="num">Số trên sổ thẻ TK {detail.code}</th><th className="num">Nguồn nguyên giá</th><th>Ghi chú</th></tr></thead>
        <tbody>{detail.data.cards.map(c => <tr key={c.assetId}><td>{c.code}</td><td>{c.name}</td><td>{c.group}</td><td className="num">{formatMoney(c.registerBalance)}</td><td className="num">{formatMoney(c.sourceAmount)}</td><td>{c.missingSource ? 'Không gắn chứng từ nguồn' : ''}</td></tr>)}</tbody></table></div>
      {detail.data.unlinked.length > 0 && <div className="scroll"><table className="grid" aria-label="Bút toán chưa gắn thẻ"><thead><tr><th>Chứng từ chưa gắn thẻ</th><th>Ngày ghi sổ</th><th>Diễn giải</th><th className="num">Số tiền (Nợ dương)</th></tr></thead>
        <tbody>{detail.data.unlinked.map((u, i) => <tr key={i}><td>{u.voucherNumber}</td><td>{formatDate(u.postingDate)}</td><td>{u.description ?? ''}</td><td className="num">{formatMoney(u.amount)}</td></tr>)}</tbody></table></div>}
    </>}
    <div className="toolbar"><label>Cầu nối từ ngày <input type="date" value={from} onChange={e => setFrom(e.target.value)} /></label>
      <button disabled={!from || from > asOf} onClick={() => run(() => fetchBridge(() => get<Bridge[]>(`/assets/roll-forward?from=${from}&to=${asOf}`)))}>Lập cầu nối đầu kỳ – cuối kỳ</button></div>
    {bridge && <div className="scroll"><table className="grid" aria-label="Cầu nối số dư theo thẻ"><thead><tr><th>TK</th><th>Loại</th><th className="num">Đầu kỳ</th><th className="num">Tăng</th><th className="num">Giảm</th><th className="num">Khấu hao, phân bổ</th><th className="num">Điều chỉnh</th><th className="num">Cuối kỳ</th><th className="num">Chưa giải thích</th></tr></thead>
      <tbody>{bridge.map(b => <tr key={`${b.accountId}-${b.group}`} className={b.gap !== '0' ? 'warn' : ''}><td>{b.accountCode}</td><td>{b.group}</td><td className="num">{formatMoney(b.opening)}</td><td className="num">{formatMoney(b.increase)}</td><td className="num">{formatMoney(b.decrease)}</td><td className="num">{formatMoney(b.allocation)}</td><td className="num">{formatMoney(b.adjustment)}</td><td className="num">{formatMoney(b.closing)}</td><td className="num">{formatMoney(b.gap)}</td></tr>)}</tbody></table></div>}
  </>
}

/** Khấu hao TSCĐ và phân bổ công cụ dụng cụ, chi phí trả trước: một lần chạy cho cả kỳ nên nằm ở một tab chung, không lặp ở từng danh mục thẻ. */
export function DepreciationView() {
  const { accounts } = useCatalog()
  const [intent] = useState(() => navStore.intent)   // từ bảng kiểm đóng kỳ: đúng kỳ, đúng ngày đối chiếu
  const [asOf, setAsOf] = useState(intent?.list?.to ?? today())
  const [rows, setRows] = useState<Card[]>([])
  const [runs, setRuns] = useState<Run[]>([])
  const [periods, setPeriods] = useState<Period[]>([])
  const { value: recon, load: fetchRecon } = useFresh<ReconRow[]>(asOf)
  const [info, setInfo] = useState<Info>(null)
  const { busy, error, run } = useAction()
  // Kết quả hiện ở đầu màn; nút bấm có thể ở xa bên dưới nên đưa thông báo vào tầm nhìn.
  const notice = useRef<HTMLDivElement>(null)
  useEffect(() => { if (error || info) notice.current?.scrollIntoView({ block: 'nearest' }) }, [error, info])
  const load = useCallback(() => run(async () => {
    setRows(await get<Card[]>(`/assets?asOf=${today()}`))
    setRuns(await get<Run[]>('/assets/depreciation-runs'))
    setPeriods(await get<Period[]>('/periods'))
  }), [run])
  useEffect(() => { load() }, [load])
  const act = (fn: () => Promise<unknown>, msg: DoneOf) => run(async () => { const r = await fn(); setInfo(doneOf(msg, r)); clearPreview(); await load() })
  const lastActive = runs.find(r => r.status === 'Active')
  // Next period after the last run; before the first run, the period of the earliest depreciation start (runs go in period order from there).
  const earliest = rows.filter(r => r.status === 'Active').map(r => r.scheduleStartDate).sort()[0]
  const nextPeriod = lastActive
    ? periods.find(p => p.status === 'Open' && p.startDate > lastActive.periodEnd)
    : periods.find(p => p.status === 'Open' && earliest !== undefined && p.startDate <= earliest && p.endDate >= earliest)
  const [periodId, setPeriodId] = useState(intent?.periodId ?? '')
  const runPeriod = periodId || nextPeriod?.id || ''
  const { value: preview, load: fetchPreview, clear: clearPreview } = useFresh<DepreciationPreview>(runPeriod)

  return (
    <>
      <div className="toolbar"><h2>Khấu hao, phân bổ</h2><button onClick={() => load()}>Tải lại</button></div>
      <div ref={notice}><ErrorBox error={error} />{!error && <DoneMsg done={info} />}</div>

      <AssetUsagePanel assets={rows.filter(r => r.method === 'UnitsOfProduction' && r.status === 'Active').map(r => ({ id: r.id, code: r.code, name: r.name, unitName: r.unitName ?? null, totalUnits: r.totalUnits ?? null }))} periods={periods} />

      <section className="panel" data-section="depreciation">
        <h3>Chạy theo kỳ</h3>
        <p className="muted">Một lần chạy tính cho cả tài sản cố định, công cụ dụng cụ và chi phí trả trước đang dùng, ghi chung một bút toán. Chạy lần lượt từng kỳ; hủy từ kỳ gần nhất trở về trước. Thẻ ghi theo quý / năm chỉ phát sinh bút toán ở kỳ cuối quý / cuối năm tài chính (hoặc khi hết thời gian phân bổ). Bút toán sinh ra chỉ đảo được bằng chức năng hủy ở đây.</p>
        <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
          <select value={periodId || nextPeriod?.id || ''} onChange={e => setPeriodId(e.target.value)} aria-label="Kỳ khấu hao">
            <option value="">— chọn kỳ —</option>
            {periods.filter(p => p.status === 'Open').map(p => <option key={p.id} value={p.id}>{formatMonth(p.startDate)}</option>)}
          </select>
          <button className={preview ? '' : 'primary'} disabled={busy || !runPeriod} onClick={() => run(() => fetchPreview(() => get<DepreciationPreview>(`/assets/depreciation-preview?periodId=${runPeriod}`)))}>Xem trước</button>
          {preview && <button className="primary" disabled={busy || preview.blocking.length > 0} onClick={() => act(async () => {
            const r = await post<{ voucherId: string | null }>(`/assets/depreciation-runs?periodId=${runPeriod}&fingerprint=${preview.fingerprint}`)
            setPeriodId(''); clearPreview()
            return r
          }, (r: { voucherId: string | null }) => r.voucherId ? { text: 'Đã chạy khấu hao và ghi sổ bút toán.', links: [voucherLink(r.voucherId, 'bút toán khấu hao')] } : 'Đã chạy khấu hao: kỳ này không phát sinh nên không có bút toán.')}>Ghi sổ khấu hao</button>}
        </div>
        {preview && <DepreciationPreviewTable preview={preview} accounts={accounts} />}
        <table className="grid"><thead><tr><th>Kỳ</th><th>Trạng thái</th><th>Thao tác</th></tr></thead>
          <tbody>{runs.map(r => <tr key={r.id}><td>{formatMonth(r.periodStart)}</td><td>{r.status === 'Active' ? 'Hiệu lực' : 'Đã hủy'}{r.status === 'Active' && !r.voucherId ? ' (không phát sinh)' : ''}</td>
            <td>{r.id === lastActive?.id && <button disabled={busy} onClick={async () => {
              const reason = await askText('Lý do hủy lần chạy khấu hao:')
              if (reason) act(() => post(`/assets/depreciation-runs/${r.id}/reverse`, { reason }), 'Đã hủy lần chạy khấu hao.')
            }}>Hủy</button>}</td></tr>)}</tbody></table>
      </section>

      <section className="panel" data-section="dep-form">
        <h3>Bảng tính và phân bổ khấu hao <span className="muted">số khấu hao tháng trước, tăng, giảm và tháng này theo nơi chịu chi phí</span></h3>
        <div className="toolbar"><MonthFormButtons name="Phan_bo_khau_hao" label="Bảng tính và phân bổ khấu hao" printLabel="In bảng phân bổ khấu hao" excelLabel="Excel bảng phân bổ khấu hao" load={async m => { const [t, data] = await Promise.all([get<DepreciationPrint>(`/voucher-forms/depreciation?month=${m}`), loadFormPrint('06-TSCĐ', m)]); return { data, form: depreciationForm(t, data) } }} /></div>
      </section>

      <ExpenseAllocationReport />

      {periods.length > 0 && <Suspense fallback={null}><TaxDepreciationPanel periods={periods} /></Suspense>}

      <section className="panel" data-section="recon">
        <div className="toolbar"><h3>Đối chiếu thẻ ↔ sổ cái</h3>
          <label>Tại ngày <input type="date" value={asOf} onChange={e => setAsOf(e.target.value)} /></label>
          <button onClick={() => run(() => fetchRecon(() => get<ReconRow[]>(`/assets/reconciliation?asOf=${asOf}`)))}>Đối chiếu</button></div>
        {recon && <table className="grid"><thead><tr><th>TK</th><th>Nội dung</th><th className="num">Theo thẻ</th><th className="num">Sổ cái</th><th className="num">Chênh lệch</th></tr></thead>
          <tbody>{recon.map(r => <tr key={r.accountId} className={r.difference !== '0' ? 'warn' : ''}><td>{r.accountCode}</td><td>{r.kind}</td>
            <td className="num">{formatMoney(r.registerBalance)}</td><td className="num">{formatMoney(r.ledgerBalance)}</td><td className="num">{formatMoney(r.difference)}</td></tr>)}</tbody></table>}
        {recon && <ReconcileBreakdown rows={recon} asOf={asOf} />}
        {recon && <p className="muted">Số dương = dư Nợ, số âm = dư Có. Chênh lệch là bút toán trên TK tài sản/hao mòn chưa gắn với thẻ nào.</p>}
      </section>
    </>
  )
}
