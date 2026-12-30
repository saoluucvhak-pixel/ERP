import { useCallback, useEffect, useState } from 'react'
import { get, post, put, type Period } from './api'
import { askText, askConfirm } from './ask'
import { loanBook, periodText, type BookHead, type LoanBook } from './bookform'
import { AccountSelect, BookExport, BookTable, ErrorBox, ExportButton, PartnerSelect, FlowStrip, DoneMsg } from './common'
import { useAction, useCatalog } from './hooks'
import { navStore } from './nav'
import { type Info, doneOf, voucherLink, type DoneOf } from './done'
import { addMoney, formatDate, formatMoney, formatMonth, parseMoney, parseRate, today, optionalDays } from './money'
import { MoneyInput } from './MoneyInput'
import { useFresh } from './fresh'
import { useUnsavedGuard } from './unsaved'
import { Who, who } from './approval'
import { QtyInput } from './QtyInput'
import { SmartFilter } from './SmartFilter'
import { useListFilter } from './serverlist'
import { wantsNew } from './opentarget'

interface LoanRow {
  id: string; code: string; description: string; lenderCode: string; accountCode: string; currency: string | null
  status: 'Draft' | 'Active' | 'Closed' | 'Cancelled'; contractAmount: string; drawn: string; repaid: string; outstanding: string
  outstandingForeign: string | null; currentRatePercent: string | null; maturityDate: string; dueWithin12Months: boolean; interestAccrued: string
}
interface Candidate { journalLineId: string; voucherNumber: string; postingDate: string; side: string; amount: string; foreignAmount: string | null; description: string | null }
interface Run { id: string; periodStart: string; periodEnd: string; status: 'Active' | 'Reversed'; voucherId: string | null }
interface ReconRow { accountId: string; accountCode: string; lenderId: string; lenderCode: string; ledgerBalance: string; registerBalance: string; revaluationAdjustments: string; difference: string }

const STATUS_VI = { Draft: 'Nháp', Active: 'Hiệu lực', Closed: 'Đã tất toán', Cancelled: 'Đã hủy' } as const

export function LoansView() {
  const { accounts, partners } = useCatalog()
  const [intent] = useState(() => navStore.intent)   // từ bảng kiểm đóng kỳ: đúng kỳ, đúng ngày đối chiếu
  const [asOf, setAsOf] = useState(intent?.list?.to ?? today())
  const { value: loanRows, ready, load: fetchRows } = useFresh<LoanRow[]>(asOf)
  const rows = loanRows ?? []
  const lf = useListFilter('loans', rows, {
    text: r => `${r.code} ${r.description} ${r.lenderCode} ${partners.find(p => p.code === r.lenderCode)?.name ?? ''} ${r.accountCode} ${r.currency ?? 'VND'}`,
    amount: r => r.outstanding, date: r => r.maturityDate,
    selects: { status: (r, v) => r.status === v, currency: (r, v) => (r.currency ?? 'VND') === v }, chips: { near: r => r.status === 'Active' && r.dueWithin12Months },
  })
  const [runs, setRuns] = useState<Run[]>([])
  const [periods, setPeriods] = useState<Period[]>([])
  const { value: recon, load: fetchRecon } = useFresh<ReconRow[]>(asOf)
  const [creating, setCreating] = useState(wantsNew)
  const [linking, setLinking] = useState<{ loan: LoanRow; items: Candidate[]; picked: string[] } | null>(null)
  const [rateFor, setRateFor] = useState<LoanRow | null>(null)
  const [bookFor, setBookFor] = useState<LoanRow | null>(null)
  const [scheduleFor, setScheduleFor] = useState<LoanRow | null>(null)
  const [termsFor, setTermsFor] = useState<LoanRow | null>(null)
  const [periodId, setPeriodId] = useState(intent?.periodId ?? '')
  const [fxRates, setFxRates] = useState<Record<string, string>>({})
  const [info, setInfo] = useState<Info>(null)
  const { busy, error, run } = useAction()

  const load = useCallback(() => run(async () => {
    await fetchRows(() => get<LoanRow[]>(`/loans?asOf=${asOf}`))
    setRuns(await get<Run[]>('/loans/interest-runs'))
    setPeriods(await get<Period[]>('/periods'))
  }), [run, fetchRows, asOf])
  useEffect(() => { load() }, [load])

  const act = (fn: () => Promise<unknown>, msg: DoneOf) => run(async () => { const r = await fn(); setInfo(doneOf(msg, r)); await load() })
  const lastActive = runs.find(r => r.status === 'Active')
  const nextPeriod = periods.find(p => p.status === 'Open' && (!lastActive || p.startDate > lastActive.periodEnd))
  const foreignCurrencies = [...new Set(rows.filter(r => r.status === 'Active' && r.currency).map(r => r.currency!))].sort()

  const accrue = () => act(async () => {
    const id = periodId || nextPeriod?.id
    if (!id) throw new Error('Chọn kỳ trích lãi.')
    const rates = foreignCurrencies.map(c => {
      const r = parseRate(fxRates[c] ?? '')
      if (!r) throw new Error(`Nhập tỷ giá ${c} để quy đổi lãi vay ngoại tệ.`)
      return { currency: c, debitBalanceRate: r, creditBalanceRate: r }
    })
    const r = await post<{ voucherId: string | null }>('/loans/interest-runs', { periodId: id, rates })
    setPeriodId(''); return r
  }, (r: { voucherId: string | null }) => r.voucherId ? { text: 'Đã trích lãi vay và ghi sổ.', links: [voucherLink(r.voucherId, 'bút toán lãi vay')] } : 'Đã trích lãi vay: kỳ này không phát sinh lãi nên không có bút toán.')

  return (
    <>
      <div className="toolbar">
        <h2>Vay — khế ước, giải ngân, trả nợ, lãi vay</h2>
        <label>Tại ngày <input type="date" value={asOf} onChange={e => setAsOf(e.target.value)} /></label>
        <button onClick={() => load()}>Tải lại</button>
        <button className="primary" onClick={() => setCreating(true)}>Thêm khế ước</button>
        <ExportButton disabled={!ready} fileName={'So_vay_' + asOf} sheet="Sổ theo dõi vay" title="Sổ theo dõi khế ước vay" subtitle={`Tính đến ngày ${formatDate(asOf)}`} columns={[{ header: 'Khế ước' }, { header: 'Nội dung', width: 30 }, { header: 'Bên cho vay' }, { header: 'TK' }, { header: 'Tiền' }, { header: 'Trạng thái' },
          ...['Hạn mức', 'Đã giải ngân', 'Đã trả', 'Dư nợ', 'Dư nợ nguyên tệ', 'Lãi suất %'].map(h => ({ header: h, numeric: true })), { header: 'Đáo hạn' }, { header: 'Đến hạn ≤ 12 tháng' }, { header: 'Lãi đã trích', numeric: true }]}
          rows={rows.map(r => [r.code, r.description, r.lenderCode, r.accountCode, r.currency ?? 'VND', STATUS_VI[r.status], r.contractAmount, r.drawn, r.repaid, r.outstanding, r.outstandingForeign, r.currentRatePercent, r.maturityDate, r.dueWithin12Months ? 'Có' : '', r.interestAccrued])} />
      </div>
      <p className="muted">Giải ngân / trả nợ hạch toán bằng chứng từ thông thường (Nợ tiền / Có TK vay chi tiết bên cho vay) rồi gắn vào khế ước. Lãi tính theo dư nợ từng ngày × lãi suất từng ngày ÷ số ngày cơ sở; ngày giải ngân tính lãi, ngày trả nợ không tính. Hãy so với điều khoản tính lãi của hợp đồng vay.</p>
      <FlowStrip steps={[
        { label: `Khế ước (nháp → hiệu lực, ${who()} duyệt)`, journal: false, count: `${rows.filter(r => r.status === 'Draft').length} nháp · ${rows.filter(r => r.status === 'Active').length} hiệu lực` },
        { label: 'Giải ngân, trả nợ gốc (liên kết chứng từ)', journal: true, screen: 'cash', count: 'chứng từ thu / chi gắn khế ước' },
        { label: 'Trích lãi hằng kỳ', journal: true, count: `${runs.filter(r => r.status === 'Active').length} kỳ đã trích` },
        { label: 'Đáo hạn trong 12 tháng', journal: false, count: `${rows.filter(r => r.dueWithin12Months).length} khế ước` },
        { label: 'Lịch trả nợ vào kế hoạch tiền', journal: false, screen: 'procurement', count: 'Dự báo dòng tiền ở Tổng quan' },
      ]} />
      <ErrorBox error={error} />
      {!error && <DoneMsg done={info} />}

      {creating && <NewLoan accounts={accounts} partners={partners} onDone={msg => { setCreating(false); if (msg) { setInfo(msg); load() } }} />}

      <SmartFilter label="Khế ước vay" dateLabel="ngày đáo hạn" allDates {...lf.bar} placeholder="Tìm số khế ước, bên cho vay, diễn giải; ví dụ >2ty"
        selects={[{ key: 'status', label: 'Trạng thái', options: Object.entries(STATUS_VI).map(([value, label]) => ({ value, label })) }, ...(new Set(rows.map(r => r.currency ?? 'VND')).size > 1 ? [{ key: 'currency', label: 'Loại tiền', options: [...new Set(rows.map(r => r.currency ?? 'VND'))].sort().map(c => ({ value: c, label: c })) }] : [])]}
        chips={[{ key: 'near', label: 'Đến hạn trong 12 tháng', count: rows.filter(r => r.status === 'Active' && r.dueWithin12Months).length }]} />
      <div className="scroll"><table className="grid">
        <thead><tr><th>Khế ước</th><th>Bên cho vay</th><th>TK</th><th>Tiền</th><th>Trạng thái</th><th className="num">Hạn mức</th><th className="num">Đã giải ngân</th>
          <th className="num">Đã trả</th><th className="num">Dư nợ</th><th className="num">Lãi suất %</th><th>Đáo hạn</th><th className="num">Lãi đã trích</th><th>Thao tác</th></tr></thead>
        <tbody>{lf.shown.map(r => (
          <tr key={r.id}>
            <td title={r.description}>{r.code}</td><td>{r.lenderCode}</td><td>{r.accountCode}</td><td>{r.currency ?? 'VND'}</td>
            <td><span className={`badge ${r.status}`}>{STATUS_VI[r.status]}</span>{r.dueWithin12Months && <span className="muted"> · đến hạn ≤ 12 tháng</span>}</td>
            <td className="num">{formatMoney(r.contractAmount)}</td><td className="num">{formatMoney(r.drawn)}</td><td className="num">{formatMoney(r.repaid)}</td>
            <td className="num">{formatMoney(r.outstanding)}{r.outstandingForeign != null && <div className="muted">{formatMoney(r.outstandingForeign)} {r.currency}</div>}</td>
            <td className="num">{formatMoney(r.currentRatePercent)}</td><td>{formatDate(r.maturityDate)}</td><td className="num">{formatMoney(r.interestAccrued)}</td>
            <td style={{ display: 'flex', gap: 6 }}>
              {r.status !== 'Draft' && <button onClick={() => setBookFor(r)}>Sổ S34</button>}
              {r.status === 'Draft' && <>
                <button disabled={busy} onClick={() => act(() => post(`/loans/${r.id}/activate`), `Đã duyệt khế ước ${r.code}.`)}>Duyệt</button>
                <button disabled={busy} onClick={async () => { const reason = await askText('Lý do hủy khế ước:'); if (reason) act(() => post(`/loans/${r.id}/cancel`, { reason }), `Đã hủy ${r.code}.`) }}>Hủy</button>
              </>}
              {r.status === 'Active' && <>
                <button disabled={busy} onClick={() => run(async () => setLinking({ loan: r, items: await get<Candidate[]>(`/loans/${r.id}/candidates`), picked: [] }))}>Gắn giải ngân / trả nợ</button>
                <button disabled={busy} onClick={() => setRateFor(r)}>Đổi lãi suất</button>
                <button disabled={busy} onClick={() => setScheduleFor(r)}>Lịch trả nợ</button>
                <button disabled={busy} onClick={() => setTermsFor(r)}>Vay liên kết, vốn hóa</button>
                <button disabled={busy} onClick={async () => { if (await askConfirm(`Tất toán khế ước ${r.code}?`, 'Chỉ tất toán được khi khế ước hết dư nợ gốc và đã trích lãi đến kỳ trả gốc cuối.', 'Tất toán')) act(() => post(`/loans/${r.id}/close`), `Đã tất toán ${r.code}.`) }}>Tất toán</button>
              </>}
            </td>
          </tr>))}
          {lf.shown.length === 0 && ready && <tr><td colSpan={13} className="muted">{lf.empty ?? 'Chưa có khế ước vay.'}</td></tr>}
        </tbody>
      </table></div>

      {linking && (
        <section className="panel">
          <div className="toolbar"><h3>Gắn bút toán vào khế ước {linking.loan.code}</h3><button onClick={() => setLinking(null)}>Đóng</button></div>
          {linking.items.length === 0 && <p className="muted">Không có bút toán chưa gắn trên TK {linking.loan.accountCode} của {linking.loan.lenderCode}.</p>}
          {linking.items.length > 0 && <div className="scroll"><table className="grid"><thead><tr><th></th><th>Chứng từ</th><th>Ngày</th><th>Loại</th><th className="num">Số tiền</th><th className="num">Nguyên tệ</th><th>Diễn giải</th></tr></thead>
            <tbody>{linking.items.map(c => <tr key={c.journalLineId}>
              <td><input type="checkbox" aria-label={`Chọn ${c.voucherNumber}`} checked={linking.picked.includes(c.journalLineId)}
                onChange={e => setLinking(l => l && ({ ...l, picked: e.target.checked ? [...l.picked, c.journalLineId] : l.picked.filter(x => x !== c.journalLineId) }))} /></td>
              <td>{c.voucherNumber}</td><td>{formatDate(c.postingDate)}</td><td>{c.side}</td><td className="num">{formatMoney(c.amount)}</td><td className="num">{formatMoney(c.foreignAmount)}</td><td>{c.description}</td>
            </tr>)}</tbody></table></div>}
          <button className="primary" disabled={busy || linking.picked.length === 0} onClick={() => act(async () => {
            await post(`/loans/${linking.loan.id}/links`, { journalLineIds: linking.picked }); setLinking(null)
          }, 'Đã gắn bút toán vào khế ước.')}>Gắn</button>
        </section>
      )}

      {bookFor && <LoanBookPanel key={bookFor.id} loan={bookFor} onClose={() => setBookFor(null)} />}
      {scheduleFor && <SchedulePanel loan={scheduleFor} onClose={() => setScheduleFor(null)} />}
      {termsFor && <TermsPanel key={termsFor.id} loan={termsFor} accounts={accounts} onClose={msg => { setTermsFor(null); if (msg) { setInfo(msg); load() } }} />}

      {rateFor && <RateForm loan={rateFor} busy={busy} onCancel={() => setRateFor(null)}
        onSubmit={(effectiveFrom, rate, note) => act(async () => { await post(`/loans/${rateFor.id}/rates`, { effectiveFrom, annualRatePercent: rate, note }); setRateFor(null) },
          `Đã thêm lãi suất mới cho ${rateFor.code}.`)} />}

      <section className="panel" data-section="interest">
        <h3>Trích lãi vay theo kỳ</h3>
        <p className="muted">Trích lần lượt từng kỳ; hủy từ kỳ gần nhất trở về trước. Lãi vay ngoại tệ quy đổi theo tỷ giá nhập dưới đây.</p>
        <div className="form-row">
          <select value={periodId || nextPeriod?.id || ''} onChange={e => setPeriodId(e.target.value)} aria-label="Kỳ trích lãi">
            <option value="">— chọn kỳ —</option>
            {periods.filter(p => p.status === 'Open').map(p => <option key={p.id} value={p.id}>{formatMonth(p.startDate)}</option>)}
          </select>
          {foreignCurrencies.map(c => <label key={c}>Tỷ giá {c} <QtyInput inputMode="decimal" value={fxRates[c] ?? ''} onChange={e => setFxRates(x => ({ ...x, [c]: e.target.value }))} /></label>)}
          <button className="primary" disabled={busy} onClick={accrue}>Trích lãi</button>
        </div>
        <table className="grid"><thead><tr><th>Kỳ</th><th>Trạng thái</th><th>Thao tác</th></tr></thead>
          <tbody>{runs.map(r => <tr key={r.id}><td>{formatMonth(r.periodStart)}</td>
            <td>{r.status === 'Active' ? (r.voucherId ? 'Hiệu lực' : 'Hiệu lực (không phát sinh)') : 'Đã hủy'}</td>
            <td>{r.id === lastActive?.id && <button disabled={busy} onClick={async () => {
              const reason = await askText('Lý do hủy lần trích lãi:')
              if (reason) act(() => post(`/loans/interest-runs/${r.id}/reverse`, { reason }), 'Đã hủy lần trích lãi.')
            }}>Hủy</button>}</td></tr>)}</tbody></table>
      </section>

      <section className="panel" data-section="recon">
        <div className="toolbar"><h3>Đối chiếu sổ vay ↔ sổ cái tại {formatDate(asOf)}</h3>
          <button onClick={() => run(() => fetchRecon(() => get<ReconRow[]>(`/loans/reconciliation?asOf=${asOf}`)))}>Đối chiếu</button></div>
        {recon && <div className="scroll"><table className="grid"><thead><tr><th>TK</th><th>Bên cho vay</th><th className="num">Sổ cái (dư Có)</th><th className="num">Theo khế ước</th><th className="num">Đánh giá lại tỷ giá</th><th className="num">Chênh lệch</th></tr></thead>
          <tbody>{recon.map(r => <tr key={`${r.accountId}|${r.lenderId}`} className={r.difference !== '0' ? 'warn' : ''}><td>{r.accountCode}</td><td>{r.lenderCode}</td>
            <td className="num">{formatMoney(r.ledgerBalance)}</td><td className="num">{formatMoney(r.registerBalance)}</td>
            <td className="num">{formatMoney(r.revaluationAdjustments)}</td><td className="num">{formatMoney(r.difference)}</td></tr>)}</tbody></table></div>}
        {recon && <p className="muted">Chênh lệch là bút toán trên TK vay của bên cho vay chưa gắn vào khế ước nào.</p>}
      </section>
    </>
  )
}

function RateForm({ loan, busy, onSubmit, onCancel }: { loan: LoanRow; busy: boolean; onSubmit: (d: string, rate: string, note: string) => void; onCancel: () => void }) {
  const [date, setDate] = useState(today())
  const [rate, setRate] = useState('')
  const [note, setNote] = useState('')
  const parsed = parseMoney(rate)
  return (
    <section className="panel">
      <h3>Lãi suất mới cho {loan.code}</h3>
      <div className="form-row">
        <label>Hiệu lực từ <input type="date" value={date} onChange={e => setDate(e.target.value)} /></label>
        <label>Lãi suất %/năm <QtyInput inputMode="decimal" value={rate} onChange={e => setRate(e.target.value)} /></label>
        <label>Căn cứ <input value={note} onChange={e => setNote(e.target.value)} placeholder="Phụ lục / thông báo lãi suất số…" /></label>
      </div>
      <div style={{ display: 'flex', gap: 8 }}>
        <button className="primary" disabled={busy || !parsed || !note.trim()} onClick={() => onSubmit(date, parsed!, note)}>Lưu</button>
        <button onClick={onCancel}>Hủy</button>
      </div>
    </section>
  )
}

function NewLoan({ accounts, partners, onDone }: { accounts: ReturnType<typeof useCatalog>['accounts']; partners: ReturnType<typeof useCatalog>['partners']; onDone: (msg?: string) => void }) {
  const [f, setF] = useState({
    code: '', description: '', lenderId: '', principalAccountId: '', interestExpenseAccountId: '', accruedInterestAccountId: '',
    currency: '', contractAmount: '', startDate: today(), maturityDate: '', annualRatePercent: '', dayCount: 'Actual365', interestFrom: '',
  })
  const [related, setRelated] = useState(false)
  const { busy, error, run } = useAction()
  const set = (k: keyof typeof f, v: string) => setF(x => ({ ...x, [k]: v }))
  const submit = () => run(async () => {
    const amount = parseMoney(f.contractAmount), rate = parseMoney(f.annualRatePercent)
    if (!amount || rate == null) throw new Error('Hạn mức và lãi suất phải là số hợp lệ.')
    const l = await post<{ code: string }>('/loans', { ...f, contractAmount: amount, annualRatePercent: rate, currency: f.currency || null, interestFrom: f.interestFrom || null, isRelatedParty: related })
    onDone(`Đã lập khế ước ${l.code} (Nháp). ${Who()} bấm "Duyệt" để khế ước có hiệu lực.`)
  })
  return (
    <section className="panel">
      <h3>Khế ước vay mới</h3>
      <ErrorBox error={error} />
      <div className="form-grid">
        <label>Số khế ước <input value={f.code} onChange={e => set('code', e.target.value)} /></label>
        <label>Nội dung <input value={f.description} onChange={e => set('description', e.target.value)} /></label>
        <label>Bên cho vay <PartnerSelect partners={partners} value={f.lenderId} onChange={v => set('lenderId', v)} /></label>
        <label>TK gốc vay <AccountSelect accounts={accounts} value={f.principalAccountId} onChange={v => set('principalAccountId', v)} filter={a => a.cashKind === 'None' && a.openItemNature === 'None'} ariaLabel="TK gốc vay" /></label>
        <label>TK chi phí lãi <AccountSelect accounts={accounts} value={f.interestExpenseAccountId} onChange={v => set('interestExpenseAccountId', v)} ariaLabel="TK chi phí lãi" /></label>
        <label>TK lãi phải trả <AccountSelect accounts={accounts} value={f.accruedInterestAccountId} onChange={v => set('accruedInterestAccountId', v)} ariaLabel="TK lãi phải trả" /></label>
        <label>Loại tiền (để trống = VND) <input value={f.currency} onChange={e => set('currency', e.target.value.toUpperCase())} maxLength={3} /></label>
        <label>Hạn mức / số tiền vay <MoneyInput value={f.contractAmount} onChange={e => set('contractAmount', e.target.value)} /></label>
        <label>Ngày bắt đầu <input type="date" value={f.startDate} onChange={e => set('startDate', e.target.value)} /></label>
        <label>Ngày đáo hạn <input type="date" value={f.maturityDate} onChange={e => set('maturityDate', e.target.value)} /></label>
        <label>Lãi suất %/năm <QtyInput inputMode="decimal" value={f.annualRatePercent} onChange={e => set('annualRatePercent', e.target.value)} /></label>
        <label>Cơ sở tính ngày <select value={f.dayCount} onChange={e => set('dayCount', e.target.value)}><option value="Actual365">Thực tế / 365</option><option value="Actual360">Thực tế / 360</option></select></label>
        <label>Tính lãi từ ngày (khế ước chuyển từ hệ thống cũ) <input type="date" value={f.interestFrom} onChange={e => set('interestFrom', e.target.value)} /></label>
        <label><input type="checkbox" checked={related} onChange={e => setRelated(e.target.checked)} /> Vay bên có quan hệ liên kết (để tham khảo; trần lãi vay áp theo lời khai năm có giao dịch liên kết ở Thuế TNDN)</label>
      </div>
      <div style={{ display: 'flex', gap: 8 }}>
        <button className="primary" disabled={busy || !f.code || !f.lenderId || !f.principalAccountId || !f.maturityDate} onClick={submit}>Lưu nháp</button>
        <button onClick={() => onDone()}>Hủy</button>
      </div>
    </section>
  )
}

const METHOD_VI = { EqualPrincipal: 'Gốc đều, lãi theo dư nợ', Annuity: 'Niên kim (gốc + lãi bằng nhau mỗi kỳ)' } as const

interface Terms { id: string; code: string; rowVersion: number; isRelatedParty: boolean; constructionProjectId: string | null; capitalizationAccountId: string | null; capitalizationPercent: string | null; capitalizeFrom: string | null; capitalizeTo: string | null; capitalized: string }
interface Project { id: string; code: string; name: string; completedOn: string | null }

/** Vay bên liên kết (thông tin; trần lãi vay áp theo lời khai năm có giao dịch liên kết) và vốn hóa lãi vay vào công trình xây dựng cơ bản dở dang. Đổi điều khoản chỉ áp dụng cho các lần trích lãi sau. */
function TermsPanel({ loan, accounts, onClose }: { loan: LoanRow; accounts: ReturnType<typeof useCatalog>['accounts']; onClose: (msg?: string) => void }) {
  const [t, setT] = useState<Terms | null>(null)
  const [projects, setProjects] = useState<Project[]>([])
  const [f, setF] = useState({ related: false, capitalize: false, projectId: '', accountId: '', percent: '100', from: '', to: '' })
  const { busy, error, run } = useAction()
  useEffect(() => { void run(async () => {
    const [terms, list] = await Promise.all([get<Terms>(`/loans/${loan.id}/terms`), get<Project[]>('/books/construction/projects')])
    setT(terms); setProjects(list)
    setF({ related: terms.isRelatedParty, capitalize: !!terms.constructionProjectId, projectId: terms.constructionProjectId ?? '', accountId: terms.capitalizationAccountId ?? '',
      percent: terms.capitalizationPercent ? formatMoney(terms.capitalizationPercent) : '100', from: terms.capitalizeFrom ?? '', to: terms.capitalizeTo ?? '' })
  }) }, [run, loan.id])
  const project = projects.find(p => p.id === f.projectId)
  const save = () => run(async () => {
    if (!t) return
    const percent = parseMoney(f.percent)
    if (f.capitalize && (!f.projectId || !f.accountId || percent == null)) throw new Error('Chọn công trình, tài khoản xây dựng cơ bản dở dang và tỷ lệ vốn hóa.')
    await put(`/loans/${loan.id}/terms?rowVersion=${t.rowVersion}`, { isRelatedParty: f.related,
      capitalization: f.capitalize ? { constructionProjectId: f.projectId, accountId: f.accountId, percent, from: f.from || null, to: f.to || null } : null })
    onClose(`Đã lưu điều khoản khế ước ${loan.code}; áp dụng từ lần trích lãi tới.`)
  })
  return (
    <section className="panel" aria-label="Vay liên kết, vốn hóa lãi vay">
      <div className="toolbar"><h3>Vay liên kết, vốn hóa lãi vay: {loan.code}</h3><button onClick={() => onClose()}>Đóng</button></div>
      <ErrorBox error={error} />
      {t && <>
        <label><input type="checkbox" checked={f.related} onChange={e => setF({ ...f, related: e.target.checked })} /> Vay bên có quan hệ liên kết (để tham khảo; trần lãi vay áp cho toàn bộ lãi vay của năm đã khai có giao dịch liên kết)</label>
        <label><input type="checkbox" checked={f.capitalize} onChange={e => setF({ ...f, capitalize: e.target.checked })} /> Vốn hóa lãi vay vào công trình xây dựng cơ bản dở dang</label>
        {f.capitalize && <div className="form-grid">
          <label>Công trình<select value={f.projectId} onChange={e => setF({ ...f, projectId: e.target.value })}><option value="">— chọn công trình —</option>
            {projects.map(p => <option key={p.id} value={p.id}>{p.code} — {p.name}{p.completedOn ? ` (hoàn thành ${formatDate(p.completedOn)})` : ''}</option>)}</select></label>
          <label>TK ghi Nợ phần vốn hóa <AccountSelect accounts={accounts} value={f.accountId} onChange={v => setF({ ...f, accountId: v })} ariaLabel="TK vốn hóa" /></label>
          <label>Tỷ lệ lãi được vốn hóa (%)<QtyInput inputMode="decimal" value={f.percent} onChange={e => setF({ ...f, percent: e.target.value })} /></label>
          <label>Vốn hóa từ ngày (trống = từ đầu)<input type="date" value={f.from} onChange={e => setF({ ...f, from: e.target.value })} /></label>
          <label>Đến ngày (trống = đến khi công trình hoàn thành)<input type="date" value={f.to} onChange={e => setF({ ...f, to: e.target.value })} /></label>
        </div>}
        {f.capitalize && <p className="muted">Mỗi lần trích lãi, phần lãi của những ngày trong khoảng trên{project?.completedOn ? ` và không sau ngày hoàn thành ${formatDate(project.completedOn)}` : ''} nhân tỷ lệ ghi Nợ tài khoản đã chọn và vào sổ chi tiết công trình (nội dung chi khác); phần còn lại ghi chi phí lãi vay. Tài khoản phải thuộc nhóm xây dựng cơ bản dở dang.</p>}
        <p className="muted">Lãi đã vốn hóa của các lần trích còn hiệu lực: {formatMoney(t.capitalized)}.</p>
        <div className="toolbar"><button className="primary" disabled={busy} onClick={save}>Lưu</button></div>
      </>}
    </section>
  )
}

interface ScheduleRow { id?: string; dueDate: string; principalDue: string; interestDue: string; principalOpen?: string; status?: 'Pending' | 'Paid' | 'Overdue' }
const SCHEDULE_VI = { Pending: 'Chờ trả', Paid: 'Đã trả', Overdue: 'Quá hạn' } as const

/** Lịch trả nợ gốc và lãi của khế ước (tài liệu chu trình tài chính): sinh lịch trả gốc đều, sửa, lưu; trạng thái suy ra từ các lần trả gốc đã ghi sổ và gắn khế ước. */
function SchedulePanel({ loan, onClose }: { loan: LoanRow; onClose: () => void }) {
  const [rows, setRows] = useState<ScheduleRow[]>([])
  const [draft, setDraft] = useState<ScheduleRow[] | null>(null)
  const [basis, setBasis] = useState('')        // thông số đã dùng để sinh bản xem trước
  const [edited, setEdited] = useState(false)   // bản xem trước đã được sửa tay
  const [gen, setGen] = useState({ installments: '12', firstDue: today(), rate: '', method: 'EqualPrincipal', grace: '0', months: '1', interestMonths: '' })
  const [info, setInfo] = useState<Info>(null)
  const { busy, error, run, setError } = useAction()
  const load = useCallback(() => run(async () => setRows(await get<ScheduleRow[]>(`/loans/${loan.id}/schedule?asOf=${today()}`))), [run, loan.id])
  useEffect(() => { load() }, [load])
  const shown = draft ?? rows
  const stale = !!draft && basis !== JSON.stringify(gen)
  useUnsavedGuard(!!draft)
  const change = (i: number, patch: Partial<ScheduleRow>) => { setEdited(true); setDraft(d => d && d.map((x, j) => j === i ? { ...x, ...patch } : x)) }
  const exact = (v: string) => (draft ? parseMoney(v) ?? '0' : v)   // bản xem trước giữ chuỗi người dùng đang gõ; bảng đã lưu là số chuẩn của máy chủ
  const total = (k: 'principalDue' | 'interestDue') => addMoney(shown.map(r => exact(r[k])))
  return (
    <section className="panel">
      <div className="toolbar"><h3>Lịch trả nợ {loan.code}</h3><span className="muted">hạn mức {formatMoney(loan.contractAmount)} · đáo hạn {formatDate(loan.maturityDate)}</span><button onClick={onClose}>Đóng</button></div>
      <ErrorBox error={error} />
      {!error && <DoneMsg done={info} />}
      <div className="form-row">
        <label>Cách trả<select value={gen.method} onChange={e => setGen({ ...gen, method: e.target.value, interestMonths: e.target.value === 'Annuity' ? '' : gen.interestMonths })}>
          {Object.entries(METHOD_VI).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select></label>
        <label>Số kỳ trả gốc<input inputMode="numeric" value={gen.installments} onChange={e => setGen({ ...gen, installments: e.target.value })} /></label>
        <label>Mỗi kỳ (tháng)<input inputMode="numeric" value={gen.months} onChange={e => setGen({ ...gen, months: e.target.value })} /></label>
        <label>Số kỳ ân hạn (chỉ trả lãi)<input inputMode="numeric" value={gen.grace} onChange={e => setGen({ ...gen, grace: e.target.value })} /></label>
        {gen.method === 'EqualPrincipal' && <label>Kỳ trả lãi (tháng, trống = cùng kỳ gốc)<input inputMode="numeric" value={gen.interestMonths} onChange={e => setGen({ ...gen, interestMonths: e.target.value })} /></label>}
        <label>Ngày trả đầu tiên<input type="date" value={gen.firstDue} onChange={e => setGen({ ...gen, firstDue: e.target.value })} /></label>
        <label>Lãi suất %/năm (trống = theo khế ước)<QtyInput inputMode="decimal" value={gen.rate} onChange={e => setGen({ ...gen, rate: e.target.value })} /></label>
        <button disabled={busy} onClick={() => run(async () => {
          if (draft && edited && !await askConfirm('Sinh lại lịch trả nợ?', 'Lịch đang xem đã sửa tay. Sinh lại sẽ bỏ các số đã sửa.', 'Sinh lại', true)) return
          const rate = gen.rate.trim() ? parseRate(gen.rate) : null
          if (gen.rate.trim() && rate == null) throw new Error('Lãi suất không hợp lệ.')
          const items = await post<{ dueDate: string; principalDue: string; interestDue: string }[]>(`/loans/${loan.id}/schedule/preview`, {
            installments: optionalDays(gen.installments, 'Số kỳ') ?? 0, firstDue: gen.firstDue, annualRatePercent: rate, method: gen.method,
            gracePeriods: optionalDays(gen.grace, 'Số kỳ ân hạn') ?? 0, periodMonths: optionalDays(gen.months, 'Số tháng mỗi kỳ') ?? 1, interestMonths: optionalDays(gen.interestMonths, 'Kỳ trả lãi'),
          })
          setDraft(items.map(x => ({ ...x, principalDue: formatMoney(x.principalDue), interestDue: formatMoney(x.interestDue) }))); setBasis(JSON.stringify(gen)); setEdited(false)
        })}>Sinh lịch xem trước</button>
      </div>
      <div className="scroll"><table className="grid"><thead><tr><th>Ngày đến hạn</th><th className="num">Nợ gốc</th><th className="num">Lãi</th><th className="num">Cộng</th><th className="num">Gốc còn phải trả</th><th>Trạng thái</th></tr></thead>
        <tbody>{shown.map((r, i) => <tr key={r.id ?? i}><td>{formatDate(r.dueDate)}</td>
          <td className="num">{draft ? <MoneyInput aria-label={`Gốc kỳ ${i + 1}`} style={{ width: 130, textAlign: 'right' }} value={r.principalDue} onChange={e => change(i, { principalDue: e.target.value })} /> : formatMoney(r.principalDue)}</td>
          <td className="num">{draft ? <MoneyInput aria-label={`Lãi kỳ ${i + 1}`} style={{ width: 130, textAlign: 'right' }} value={r.interestDue} onChange={e => change(i, { interestDue: e.target.value })} /> : formatMoney(r.interestDue)}</td>
          <td className="num">{formatMoney(addMoney([exact(r.principalDue), exact(r.interestDue)]))}</td>
          <td className="num">{r.principalOpen != null ? formatMoney(r.principalOpen) : ''}</td>
          <td style={{ color: r.status === 'Overdue' ? 'var(--danger)' : undefined }}>{draft ? edited ? 'Xem trước, đã sửa tay' : 'Bản xem trước' : r.status ? SCHEDULE_VI[r.status] : ''}</td></tr>)}
          {shown.length === 0 && <tr><td colSpan={6} className="muted">Chưa có lịch trả nợ.</td></tr>}</tbody>
        {shown.length > 0 && <tfoot><tr><td><b>Cộng</b></td><td className="num"><b>{formatMoney(total('principalDue'))}</b></td><td className="num"><b>{formatMoney(total('interestDue'))}</b></td><td className="num"><b>{formatMoney(addMoney([total('principalDue'), total('interestDue')]))}</b></td><td /><td /></tr></tfoot>}
      </table></div>
      {stale && <div className="msg error">Thông số đã đổi sau khi sinh lịch: bảng trên vẫn tính theo thông số cũ. Bấm "Sinh lịch xem trước" để tính lại, hoặc trả thông số về như cũ.</div>}
      {draft && <div className="toolbar">
        <button className="primary" disabled={busy || stale} onClick={() => run(async () => {
          const items = draft.map(r => ({ dueDate: r.dueDate, principalDue: parseMoney(r.principalDue), interestDue: parseMoney(r.interestDue) }))
          if (items.some(i => i.principalDue == null || i.interestDue == null)) { setError(new Error('Có số tiền không hợp lệ.')); return }
          await put(`/loans/${loan.id}/schedule`, items); setDraft(null); setInfo('Đã lưu lịch trả nợ; kế hoạch tiền ở màn Tổng quan sẽ tính các kỳ chưa trả.'); await load()
        })}>Lưu lịch</button>
        <button onClick={() => setDraft(null)}>Bỏ bản xem trước</button></div>}
    </section>
  )
}

/** Sổ chi tiết tiền vay của một khế ước (S34). */
function LoanBookPanel({ loan, onClose }: { loan: LoanRow; onClose: () => void }) {
  const [from, setFrom] = useState(`${today().slice(0, 4)}-01-01`)
  const [to, setTo] = useState(today())
  const { value: data, ready, load } = useFresh<{ book: LoanBook; head: BookHead }>(`${loan.id}|${from}|${to}`)
  const { error, run } = useAction()
  useEffect(() => { run(() => load(async () => { const head = get<BookHead>(`/reports/book-head?asOf=${to}`); return { book: await get<LoanBook>(`/loans/${loan.id}/book?from=${from}&to=${to}`), head: await head } })) }, [run, load, loan.id, from, to])
  const book = data ? loanBook(data.book, periodText(from, to)) : null
  return <section className="panel" aria-label={`Sổ tiền vay ${loan.code}`}>
    <div className="toolbar"><h3>Sổ chi tiết tiền vay {loan.code}</h3><label>Từ ngày<input type="date" value={from} onChange={e => setFrom(e.target.value)} /></label><label>Đến ngày<input type="date" value={to} onChange={e => setTo(e.target.value)} /></label>
      {book && <BookExport book={book} regime={data?.head.regime} fileName={`S34_${loan.code}_${from}_${to}`} sheet="S34-DN" disabled={!ready} />}<button onClick={onClose}>Đóng</button></div>
    <ErrorBox error={error} />
    {book && <BookTable book={book} />}
  </section>
}
