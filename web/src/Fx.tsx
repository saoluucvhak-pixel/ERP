import { useCallback, useEffect, useRef, useState } from 'react'
import { useSourceRef } from './opentarget'
import { get, post, type OpenItem } from './api'
import { askText } from './ask'
import { AccountSelect, ErrorBox, PartnerSelect, FlowStrip, DoneMsg } from './common'
import { FxExplainPanel } from './FxExplain'
import { PastVouchers } from './PastVouchers'
import { useAction, useCatalog } from './hooks'
import { type Info, doneOf, voucherLink, type DoneOf } from './done'
import { formatDate, formatMoney, parseMoney, parseRate, today } from './money'
import { useFresh, useResetOnChange } from './fresh'
import { QtyInput } from './QtyInput'
import { MoneyInput } from './MoneyInput'
import { FxQuotesPanel } from './FxQuotes'
import { useDraftGuard } from './unsaved'
import { ALLOCATION_VI, exclusionsOf, type Kept, type KeptIssue, type KeptOption } from './fxkept'

interface BalanceRow {
  accountId: string; accountCode: string; partnerId: string | null; partnerCode: string | null; currency: string
  foreignBalance: string; bookBalance: string; bookRate: string | null; revalued: boolean; note: string | null
}
interface PlanRow {
  journalLineId: string | null; accountId: string; accountCode: string; partnerId: string | null; partnerCode: string | null; voucherNumber: string | null; originVoucherNumber: string | null
  dueDate: string | null; currency: string; side: 'Debit' | 'Credit'; foreignBalance: string; bookBalance: string; bookRate: string | null; rate: string | null; target: string | null
  adjustment: string | null; isAdvance: boolean; excluded: boolean; note: string | null
  excludedForeign: string; ownRateAllowed: boolean; provisionAllowed: boolean; unresolved: boolean
  keptBook: string; keptSince: string | null; keptReason: string | null; keptIssue: KeptIssue; keptOptions: KeptOption[] | null
}
interface Plan { neededRates: string[]; missingRates: string[]; rows: PlanRow[]; gains: string; losses: string; fingerprint: string; revaluationAccount: string | null; direct: boolean; rateConflict: string | null }
interface RateInput { debit: string; credit: string; same: boolean }
interface OwnRate { rate: string; source: string }
const NO_RATE: RateInput = { debit: '', credit: '', same: true }
interface Picked { rate: string; date: string; source: string }
/** Tỷ giá điền sẵn từ bảng tỷ giá (chị duyệt 28/12/2026): số dư Nợ lấy tỷ giá mua, số dư Có lấy tỷ giá bán của ngân hàng mặc định; tiền gửi lấy tỷ giá mua của ngân hàng mở tài khoản. */
interface Suggest { date: string; bank: string | null; rates: { currency: string; debit: Picked | null; credit: Picked | null }[]; ownRates: { accountId: string; currency: string; bankName: string; rate: Picked | null }[]; warnings: string[] }
interface Run { id: string; revaluationDate: string; status: 'Active' | 'Reversed'; voucherId: string | null; rateSource: string; ratesJson: string }

export function FxView() {
  const [paid, setPaid] = useState(0)   // số chứng từ thu, chi vừa lập: bảng chứng từ cũ tải lại
  const [asOf, setAsOf] = useState(today())
  const { value: balances, ready, load: fetchRows } = useFresh<BalanceRow[]>(asOf)
  const rows = balances ?? []
  const [runs, setRuns] = useState<Run[]>([])
  const [rates, setRates] = useState<Record<string, RateInput>>({})
  const [source, setSource] = useState('')
  const [info, setInfo] = useState<Info>(null)
  const { busy, error, run } = useAction()

  // Loại tiền cần tỷ giá do máy chủ xét theo từng khoản còn mở: hai khoản đối ứng ròng bằng 0 vẫn phải đánh giá, danh sách số dư gộp không cho biết.
  const { value: scope, ready: scopeReady, load: fetchScope } = useFresh<Plan>(asOf)
  const [excluded, setExcluded] = useState<Record<string, Kept>>({})   // theo mã khoản mở
  const [refunds, setRefunds] = useState<Record<string, string>>({})   // khoản ứng trước chắc chắn phải hoàn bằng tiền → căn cứ
  const [ownRates, setOwnRates] = useState<Record<string, OwnRate>>({})   // tài khoản|loại tiền → tỷ giá của ngân hàng mở tài khoản
  // Số gợi ý không nằm trong rates: chỉ ô người dùng đã sửa mới là phần nhập, nên mở màn hình rồi rời đi không bị hỏi lưu.
  const [suggest, setSuggest] = useState<Suggest | null>(null)
  const { value: plan, ready: planReady, load: fetchPlan, clear: clearPlan } = useFresh<Plan>(JSON.stringify([asOf, rates, ownRates, suggest, Object.entries(excluded).map(([id, x]) => [id, x.amount, x.change, x.allocation, x.keptBook]).sort(), Object.keys(refunds).sort()]))
  const [, markRates] = useDraftGuard([rates, ownRates, excluded, refunds, source])
  const load = useCallback(() => run(async () => {
    await fetchRows(() => get<BalanceRow[]>(`/fx/balances?asOf=${asOf}`))
    await fetchScope(() => post<Plan>('/fx/revaluations/preview', { date: asOf, rates: [] }))
    setRuns(await get<Run[]>('/fx/revaluations'))
    setSuggest(await get<Suggest>(`/fx-quotes/revaluation?date=${asOf}`).catch(() => null))
  }), [run, fetchRows, fetchScope, asOf])
  useEffect(() => { load() }, [load])
  useResetOnChange(asOf, () => { setRates({}); setOwnRates({}); setExcluded({}); setRefunds({}); markRates([{}, {}, {}, {}, source]) })   // tỷ giá đã gõ là của ngày cũ

  const banks = (scope?.rows ?? []).filter(r => r.ownRateAllowed && r.foreignBalance !== '0')
  const ownKey = (r: PlanRow) => `${r.accountId}|${r.currency}`
  const sug = suggest?.date === asOf ? suggest : null
  const sugRate = (c: string): RateInput => {
    const x = sug?.rates.find(r => r.currency === c)
    if (!x || (!x.debit && !x.credit)) return NO_RATE
    // Thiếu một loại thì để trống ô đó cho người làm nhập, không lấy loại kia thay.
    return { debit: x.debit?.rate ?? '', credit: x.credit?.rate ?? '', same: !!x.debit && !!x.credit && x.debit.rate === x.credit.rate }
  }
  const rateOf = (c: string) => rates[c] ?? sugRate(c)
  const ownOf = (k: string): OwnRate => {
    if (ownRates[k]) return ownRates[k]
    const x = sug?.ownRates.find(o => `${o.accountId}|${o.currency}` === k)?.rate
    return x ? { rate: x.rate, source: `${x.source}, tỷ giá mua ngày ${formatDate(x.date)}` } : { rate: '', source: '' }
  }
  const hasOwn = (r: PlanRow) => r.ownRateAllowed && !!ownOf(ownKey(r)).rate.trim()
  // Loại tiền mà mọi số dư đều đã có tỷ giá riêng thì không cần tỷ giá chung.
  const currencies = (scope?.neededRates ?? []).filter(c => (scope?.rows ?? []).some(r => r.currency === c && r.foreignBalance !== '0' && !hasOwn(r)))
  const provisions = (scope?.rows ?? []).filter(r => r.provisionAllowed && r.journalLineId && r.foreignBalance !== '0')
  const held = provisions.filter(r => r.excludedForeign !== '0' || r.keptIssue !== 'None' || r.keptOptions)   // phần giữ nguyên từ lần chạy trước, tự mang sang
  const fresh = provisions.filter(r => !held.includes(r))
  const advances = (scope?.rows ?? []).filter(r => r.isAdvance && r.journalLineId)
  const lastActive = runs.find(r => r.status === 'Active')
  const act = (fn: () => Promise<unknown>, msg: DoneOf) => run(async () => { const r = await fn(); setInfo(doneOf(msg, r)); await load() })

  const ownPayload = () => banks.filter(hasOwn).map(r => {
    const x = ownOf(ownKey(r)), rate = parseRate(x.rate)
    if (!rate) throw new Error(`Tỷ giá riêng của tài khoản ${r.accountCode} không hợp lệ (tối đa 6 chữ số thập phân).`)
    return { currency: r.currency, debitBalanceRate: rate, creditBalanceRate: rate, accountId: r.accountId, source: x.source.trim() }
  })
  const ratePayload = () => [...currencies.map(c => {
    const r = rateOf(c)
    const debit = parseRate(r.debit), credit = r.same ? debit : parseRate(r.credit)
    if (!debit) throw new Error(`Nhập tỷ giá ${c} cho số dư Nợ (tối đa 6 chữ số thập phân).`)
    if (!credit) throw new Error(`Nhập tỷ giá ${c} cho số dư Có, hoặc chọn dùng chung một tỷ giá.`)
    return { currency: c, debitBalanceRate: debit, creditBalanceRate: credit }
  }), ...ownPayload()]
  const setRate = (c: string, patch: Partial<RateInput>) => setRates(x => ({ ...x, [c]: { ...(x[c] ?? sugRate(c)), ...patch } }))
  // Nguồn tỷ giá điền sẵn theo các tỷ giá chung đã lấy từ bảng; người làm gõ thì dùng chữ của họ.
  const picked = currencies.flatMap(c => rates[c] ? [] : [sug?.rates.find(r => r.currency === c)?.debit, sug?.rates.find(r => r.currency === c)?.credit]).filter((x): x is Picked => !!x)
  const autoSource = picked.length ? `Bảng tỷ giá: ${[...new Set(picked.map(x => `${x.source} ngày ${formatDate(x.date)}`))].join('; ')} (mua cho số dư Nợ, bán cho số dư Có)` : ''
  const sourceText = source || autoSource
  const setKept = (id: string, patch: Partial<Kept> | null) => setExcluded(x => { const n = { ...x }; if (patch) n[id] = { ...(n[id] ?? { reason: '' }), ...patch }; else delete n[id]; return n })
  const exclusionPayload = () => exclusionsOf(excluded)
  const refundPayload = () => Object.entries(refunds).map(([lineId, reason]) => ({ lineId, reason: reason.trim() }))
  const unexplained = [...Object.values(excluded).map(x => x.reason), ...Object.values(refunds)].some(x => !x.trim()) || banks.some(r => hasOwn(r) && !ownOf(ownKey(r)).source.trim())
  const unresolved = (plan?.rows ?? []).filter(r => r.unresolved && r.journalLineId && r.keptIssue === 'None')
  const undecided = held.filter(r => r.keptIssue !== 'None' && !(r.journalLineId! in excluded))
  const preview = () => run(async () => { const list = ratePayload(); await fetchPlan(() => post<Plan>('/fx/revaluations/preview', { date: asOf, rates: list, exclusions: exclusionPayload(), refundable: refundPayload() })) })
  const revalue = () => act(async () => {
    if (!plan) throw new Error('Xem trước rồi mới ghi sổ.')
    // Máy chủ tính lại và so dấu số liệu: khoản mở hoặc số dư đổi ở máy khác thì từ chối, phải xem trước lại.
    const r = await post<{ voucherId: string | null }>('/fx/revaluations', { date: asOf, rates: ratePayload(), rateSource: sourceText, exclusions: exclusionPayload(), refundable: refundPayload(), fingerprint: plan.fingerprint }).catch(e => { clearPlan(); throw e })
    // Khoản đã đánh giá lại mang mã dòng mới; phần giữ nguyên do máy chủ tự mang sang nên bỏ lựa chọn theo mã cũ.
    clearPlan(); setExcluded({}); setRefunds({}); markRates([rates, ownRates, {}, {}, source])
    return r
  }, (r: { voucherId: string | null }) => ({ text: `Đã đánh giá lại số dư ngoại tệ ngày ${formatDate(asOf)}${r.voucherId ? ' và ghi sổ' : '; không có chênh lệch nên không có bút toán'}.`, links: r.voucherId ? [voucherLink(r.voucherId, 'bút toán đánh giá lại')] : [] }))

  return (
    <>
      <div className="toolbar">
        <h2>Ngoại tệ — số dư và đánh giá lại cuối kỳ</h2>
        <label>Tại ngày <input type="date" value={asOf} onChange={e => setAsOf(e.target.value)} /></label>
        <button onClick={() => load()}>Tải lại</button>
      </div>
      <p className="muted">Số dư theo từng tài khoản – đối tượng – loại tiền. Đánh giá lại áp dụng cho tiền, tiền gửi, vay và từng hóa đơn công nợ còn mở; năm áp dụng TT99 ghi số lãi, lỗ thuần thẳng vào doanh thu hoặc chi phí tài chính (515, 635), năm áp dụng TT133 ghi vào 413 rồi kết chuyển. Khoản ứng trước, khách trả trước không đánh giá lại, trừ khoản chắc chắn phải hoàn bằng tiền.</p>
      <FlowStrip steps={[
        { label: 'Tỷ giá theo ngày (nhập tay, có nguồn)', journal: false, count: 'bảng tỷ giá' },
        { label: 'Thu, chi ngoại tệ theo hóa đơn (tỷ giá bình quân di động)', journal: true, count: 'chênh lệch tỷ giá đã thực hiện' },
        { label: 'Đánh giá lại cuối kỳ (tiền, công nợ, vay)', journal: true, count: `${runs.length} lần đánh giá` },
        { label: 'Chênh lệch tỷ giá chưa thực hiện → kết chuyển', journal: true, screen: 'periods', count: 'khóa kỳ, kết chuyển' },
      ]} />
      <ErrorBox error={error} />
      {!error && <DoneMsg done={info} />}
      <FxQuotesPanel onChange={() => load()} />

      <div className="scroll"><table className="grid">
        <thead><tr><th>TK</th><th>Đối tượng</th><th>Loại tiền</th><th className="num">Số dư nguyên tệ</th><th className="num">Số dư quy đổi</th><th className="num">Tỷ giá ghi sổ</th><th>Đánh giá lại</th></tr></thead>
        <tbody>{rows.map(r => (
          <tr key={`${r.accountId}|${r.partnerId}|${r.currency}`}>
            <td>{r.accountCode}</td><td>{r.partnerCode}</td><td>{r.currency}</td>
            <td className="num">{formatMoney(r.foreignBalance)}</td><td className="num">{formatMoney(r.bookBalance)}</td>
            <td className="num">{r.bookRate == null ? '' : formatMoney(r.bookRate)}</td>
            <td>{r.revalued ? 'Có' : 'Không'}{r.note && <span className="muted"> — {r.note}</span>}</td>
          </tr>))}
        </tbody>
      </table></div>

      <FxPaymentPanel date={asOf} onDone={msg => { setInfo(msg); setPaid(n => n + 1); load() }} />
      <PastVouchers id="fxpay" title="Chứng từ thu, chi ngoại tệ đã lập" madeBy="fxpay" reload={paid} />

      <section className="panel" data-section="revaluation">
        <h3>Đánh giá lại ngày {formatDate(asOf)}</h3>
        {sug && (sug.rates.length > 0 || sug.ownRates.length > 0) && <p className="muted">Tỷ giá điền sẵn từ bảng tỷ giá{sug.bank ? ` của ${sug.bank}` : ''}: số dư Nợ (tiền, phải thu) dùng tỷ giá mua, số dư Có (phải trả) dùng tỷ giá bán. Sửa được trước khi ghi sổ.</p>}
        {sug && sug.warnings.length > 0 && <ul className="muted">{sug.warnings.map(w => <li key={w}>{w}</li>)}</ul>}
        {scopeReady && currencies.length === 0 && <p className="muted">Không còn số dư nguyên tệ cần tỷ giá; chạy đánh giá lại vẫn xử lý phần quy đổi còn sót trên số dư nguyên tệ bằng 0.</p>}
        <div className="form-grid">
          {currencies.map(c => { const r = rateOf(c); return <div key={c}>
            <label>{c}: tỷ giá cho số dư Nợ (tài sản) <QtyInput inputMode="decimal" value={r.debit} onChange={e => setRate(c, { debit: e.target.value })} /></label>
            <label><input type="checkbox" checked={r.same} onChange={e => setRate(c, { same: e.target.checked })} /> Dùng chung tỷ giá này cho số dư Có (nợ phải trả)</label>
            {!r.same && <label>{c}: tỷ giá cho số dư Có (nợ phải trả) <QtyInput inputMode="decimal" value={r.credit} onChange={e => setRate(c, { credit: e.target.value })} /></label>}
          </div> })}
          <label>Nguồn tỷ giá <input value={sourceText} onChange={e => setSource(e.target.value)} placeholder="Ngân hàng …, ngày giờ niêm yết" /></label>
        </div>
        {banks.length > 0 && <fieldset className="choices">
          <legend>Tỷ giá riêng của từng tài khoản ngân hàng</legend>
          <p className="muted">Thông tư 99 (tài khoản 413, mục 1.5.1): tiền gửi không kỳ hạn đánh giá theo tỷ giá mua bán chuyển khoản trung bình của ngân hàng nơi mở tài khoản. Để trống thì dùng tỷ giá chung ở trên.</p>
          {banks.map(r => { const k = ownKey(r), x = ownOf(k), patch = (p: Partial<OwnRate>) => setOwnRates(o => ({ ...o, [k]: { ...x, ...p } })); return <div key={k}>
            <label>{r.accountCode} · {formatMoney(r.foreignBalance)} {r.currency}: tỷ giá <QtyInput inputMode="decimal" value={x.rate} onChange={e => patch({ rate: e.target.value })} /></label>
            {x.rate.trim() && <label>Nguồn tỷ giá của {r.accountCode} <input maxLength={200} value={x.source} onChange={e => patch({ source: e.target.value })} placeholder="Ngân hàng …, ngày giờ niêm yết" /></label>}</div> })}
        </fieldset>}
        {provisions.length > 0 && <fieldset className="choices">
          <legend>Nợ phải thu đã trích lập dự phòng khó đòi</legend>
          <p className="muted">Thông tư 99 (tài khoản 413, mục 1.5.1): phần nợ phải thu đã trích lập dự phòng thì không đánh giá lại. Chọn khoản nợ, ghi số nguyên tệ của phần đó và căn cứ trích lập. Phần đã chọn giữ đúng giá trị ghi sổ lúc đó ở mọi lần đánh giá sau, đến khi có quyết định đổi.</p>
          {held.map(r => { const id = r.journalLineId!, x = excluded[id], name = r.originVoucherNumber ?? r.voucherNumber; return <div key={id}>
            {r.keptIssue === 'None'
              ? <p>{r.partnerCode} · {name}: đang giữ nguyên {formatMoney(r.excludedForeign)} {r.currency} = {formatMoney(r.keptBook)} từ ngày {formatDate(r.keptSince ?? '')}. Căn cứ: {r.keptReason}. {r.keptOptions && 'Khoản nợ đã thu một phần, mặc định trừ theo tỷ lệ.'} {!x && <button onClick={() => setKept(id, { change: true, amount: '' })}>Đổi phần giữ nguyên</button>}</p>
              : <p className="msg error">{r.partnerCode} · {name}: {r.note}. {r.keptIssue === 'Verify' && !x && <button onClick={() => setKept(id, { change: true, amount: '', keptBook: '' })}>Nhập theo hồ sơ đã xác minh</button>}</p>}
            {r.keptOptions && !x?.change && <label>Tiền đã thu trừ vào {name} <select value={x?.allocation ?? ''} onChange={e => setKept(id, e.target.value ? { allocation: e.target.value as KeptOption['allocation'] } : null)}><option value="">Mặc định: trừ đều theo tỷ lệ</option>
              {r.keptOptions.filter(o => o.allocation !== 'Proportional').map(o => <option key={o.allocation} value={o.allocation}>{ALLOCATION_VI[o.allocation]}: còn giữ {formatMoney(o.foreign)} {r.currency} = {formatMoney(o.book)}</option>)}</select></label>}
            {x?.change && <label>Phần giữ nguyên mới của {name}, còn {formatMoney(r.foreignBalance)} {r.currency} (nhập 0 khi không còn giữ) <QtyInput inputMode="decimal" value={x.amount ?? ''} onChange={e => setKept(id, { amount: e.target.value })} /></label>}
            {x?.keptBook !== undefined && <label>Giá trị ghi sổ gốc của phần đó <MoneyInput value={x.keptBook} onChange={e => setKept(id, { keptBook: e.target.value })} /></label>}
            {x && <label>Quyết định, căn cứ {name} <input maxLength={200} value={x.reason} onChange={e => setKept(id, { reason: e.target.value })} /></label>}
            {x && <button onClick={() => setKept(id, null)}>Bỏ</button>}</div> })}
          {fresh.length > 0 && <label>Thêm khoản <select value="" onChange={e => { if (e.target.value) setKept(e.target.value, { amount: '' }) }}><option value="">Chọn khoản nợ</option>
            {fresh.filter(r => !(r.journalLineId! in excluded)).map(r => <option key={r.journalLineId} value={r.journalLineId!}>{r.accountCode} · {r.partnerCode} · {r.originVoucherNumber ?? r.voucherNumber} · {formatMoney(r.foreignBalance)} {r.currency}</option>)}</select></label>}
          {fresh.filter(r => excluded[r.journalLineId!]?.amount !== undefined).map(r => { const id = r.journalLineId!, x = excluded[id], name = r.originVoucherNumber ?? r.voucherNumber; return <div key={id}>
            <label>{r.partnerCode} · {name}, còn {formatMoney(r.foreignBalance)} {r.currency}: phần đã dự phòng <QtyInput inputMode="decimal" value={x.amount ?? ''} onChange={e => setKept(id, { amount: e.target.value })} /></label>
            <label>Căn cứ trích lập {name} <input maxLength={200} value={x.reason} onChange={e => setKept(id, { reason: e.target.value })} /></label>
            <button onClick={() => setKept(id, null)}>Bỏ</button></div> })}
        </fieldset>}
        {advances.length > 0 && <fieldset className="choices">
          <legend>Khoản ứng trước, khách trả trước bằng ngoại tệ</legend>
          <p className="muted">Khoản sẽ được cấn bằng hàng hóa, dịch vụ không phải khoản mục tiền tệ nên không đánh giá lại (tài khoản 413, mục 1.3). Chỉ chọn khoản có bằng chứng chắc chắn phải thu lại hoặc hoàn lại bằng tiền và ghi căn cứ.</p>
          {advances.map(r => { const id = r.journalLineId!, name = r.originVoucherNumber ?? r.voucherNumber; return <div key={id}><label><input type="checkbox" checked={id in refunds}
            onChange={e => setRefunds(x => { const n = { ...x }; if (e.target.checked) n[id] = ''; else delete n[id]; return n })} /> Phải hoàn bằng tiền: {r.accountCode} · {r.partnerCode} · {name} · {formatMoney(r.foreignBalance)} {r.currency}</label>
            {id in refunds && <label>Căn cứ phải hoàn bằng tiền {name} <input maxLength={200} value={refunds[id]} onChange={e => setRefunds(x => ({ ...x, [id]: e.target.value }))} /></label>}</div> })}
        </fieldset>}
        {plan && <div className="scroll"><table className="grid">
          <caption>Dự kiến đánh giá lại: lãi {formatMoney(plan.gains)}, lỗ {formatMoney(plan.losses)}. {plan.direct ? 'Ghi số thuần vào' : 'Hai số ghi riêng vào'} {plan.revaluationAccount ? `tài khoản ${plan.revaluationAccount}` : plan.direct ? 'doanh thu, chi phí tài chính (chưa ánh xạ vai trò FX_UNREALIZED_GAIN, FX_UNREALIZED_LOSS)' : 'tài khoản chênh lệch đánh giá lại (chưa ánh xạ vai trò FX_REVALUATION)'}.</caption>
          <thead><tr><th>TK</th><th>Đối tượng</th><th>Chứng từ gốc</th><th>Hạn</th><th className="num">Nguyên tệ</th><th className="num">Giá trị ghi sổ</th><th className="num">Tỷ giá ghi sổ</th><th className="num">Tỷ giá đánh giá</th><th className="num">Giá trị mới</th><th className="num">Chênh lệch</th></tr></thead>
          <tbody>{plan.rows.map(r => <tr key={r.journalLineId ?? `${r.accountId}|${r.partnerId}|${r.currency}`}>
            <td>{r.accountCode}</td><td>{r.partnerCode}</td><td>{r.originVoucherNumber ?? r.voucherNumber ?? 'Số dư tài khoản'}{r.note && <span className="muted"> {r.note}</span>}</td><td>{r.dueDate ? formatDate(r.dueDate) : ''}</td>
            <td className="num">{formatMoney(r.foreignBalance)} {r.currency}</td><td className="num">{formatMoney(r.bookBalance)}</td><td className="num">{r.bookRate == null ? '' : formatMoney(r.bookRate)}</td>
            <td className="num">{r.rate == null ? '' : formatMoney(r.rate)}</td><td className="num">{r.target == null ? '' : formatMoney(r.target)}</td>
            <td className="num">{r.adjustment == null ? '' : formatMoney(r.adjustment)}</td></tr>)}</tbody>
        </table></div>}
        {plan?.rateConflict && <div className="msg error" role="alert">{plan.rateConflict}</div>}
        {undecided.length > 0 && <div className="msg error">Còn {undecided.length} khoản nợ đã dự phòng chưa biết phần giữ nguyên; chọn ở mục Nợ phải thu đã trích lập dự phòng rồi xem trước.</div>}
        {unresolved.length > 0 && <div className="msg error"><b>Chưa hoàn tất được: có khoản không ghi được chênh lệch.</b> Ghi lý do để lưu là ngoại lệ rồi xem trước lại, hoặc xử lý bằng chứng từ riêng.
          <ul>{unresolved.map(r => <li key={r.journalLineId}>{r.accountCode} · {r.partnerCode} · {r.originVoucherNumber ?? r.voucherNumber} · {formatMoney(r.foreignBalance)} {r.currency}, đang ghi {formatMoney(r.bookBalance)}, giá trị mới {formatMoney(r.target ?? '0')} <button onClick={async () => { const reason = await askText('Lý do ghi nhận là ngoại lệ:'); if (reason) setKept(r.journalLineId!, { reason }) }}>Ghi lý do</button></li>)}</ul></div>}
        <div style={{ display: 'flex', gap: 8, marginTop: 8 }}>
          <button disabled={busy || !scopeReady} onClick={preview}>Xem trước đánh giá lại</button>
          <button className="primary" disabled={busy || !ready || !planReady || !sourceText.trim() || unexplained || unresolved.length > 0 || undecided.length > 0 || !!plan?.rateConflict} onClick={revalue} title={!planReady ? 'Xem trước rồi mới ghi sổ' : unexplained ? 'Ghi lý do cho từng khoản không đánh giá lại và nguồn của từng tỷ giá riêng' : ''}>Đánh giá lại và ghi sổ</button>
        </div>
      </section>

      <FxExplainPanel />

      <section className="panel">
        <h3>Các lần đánh giá lại</h3>
        <table className="grid"><thead><tr><th>Ngày</th><th>Nguồn tỷ giá</th><th>Trạng thái</th><th>Thao tác</th></tr></thead>
          <tbody>{runs.map(r => <tr key={r.id}><td>{formatDate(r.revaluationDate)}</td><td>{r.rateSource}</td>
            <td>{r.status === 'Active' ? (r.voucherId ? 'Hiệu lực' : 'Hiệu lực (không phát sinh)') : 'Đã hủy'}</td>
            <td>{r.id === lastActive?.id && <button disabled={busy} onClick={async () => {
              const reason = await askText('Lý do hủy lần đánh giá lại:')
              if (reason) act(() => post(`/fx/revaluations/${r.id}/reverse`, { reason }), 'Đã hủy lần đánh giá lại.')
            }}>Hủy</button>}</td></tr>)}</tbody></table>
      </section>
    </>
  )
}

interface FxPreview { paying: boolean; cashRate: string; cashForeignBefore: string | null; cashBookBefore: string | null; currency: string; foreignTotal: string; cashAmount: string; bookAmount: string; difference: string; discountForeign?: string; discountBook?: string }

/** Thu/chi ngoại tệ theo hóa đơn: cash at the payment rate, invoices at their book rate, the gap as realised FX gain/loss. */
function FxPaymentPanel({ date, onDone }: { date: string; onDone: (msg: string) => void }) {
  const { accounts, partners } = useCatalog()
  const source = useSourceRef('fxItems')   // từ báo cáo công nợ: chọn sẵn đúng khoản, số còn lại tải lại từ máy chủ
  const [accountId, setAccountId] = useState(source?.accountId ?? '')
  const [partnerId, setPartnerId] = useState(source?.partnerId ?? '')
  const [cashAccountId, setCashAccountId] = useState('')
  const [rate, setRate] = useState('')
  const [description, setDescription] = useState('')
  const [applyDiscount, setApplyDiscount] = useState(false)      // hưởng/cấp chiết khấu thanh toán theo điều khoản hóa đơn (tính theo nguyên tệ)
  const [picked, setPicked] = useState<Record<string, string>>({})
  const { busy, error, run } = useAction()
  const itemsKey = `${accountId}|${partnerId}|${date}`
  const { value: openItems, ready: itemsReady, load: fetchItems } = useFresh<OpenItem[]>(itemsKey)
  const items = openItems ?? []
  useResetOnChange(itemsKey, () => setPicked({}))
  // Bản xem trước chỉ đúng với toàn bộ dữ liệu ảnh hưởng tới tính toán và định khoản: đổi tỷ giá, TK tiền, số tiền, chiết khấu, diễn giải… đều phải xem lại.
  const { value: preview, ready: previewReady, load: fetchPreview, clear: clearPreview } = useFresh<FxPreview>(JSON.stringify([itemsKey, cashAccountId, rate, description, applyDiscount, picked]))
  const [missing, setMissing] = useState(0)
  const [, markPayment] = useDraftGuard([cashAccountId, rate, description, picked])
  const preselect = useRef(source?.lineIds)
  const loadItems = useCallback(() => run(async () => {
    if (!accountId || !partnerId) return
    await fetchItems(async () => {
      const list = (await get<OpenItem[]>(`/settlement/open-items?accountId=${accountId}&partnerId=${partnerId}&asOf=${date}`)).filter(i => i.foreignCurrency && i.openForeign && i.openForeign !== '0')
      const want = preselect.current; preselect.current = undefined
      if (want) {
        const found = list.filter(i => want.includes(i.journalLineId))
        const given = Object.fromEntries(found.map(i => [i.journalLineId, formatMoney(i.openForeign)]))
        setPicked(given); markPayment(['', '', '', given]); setMissing(want.length - found.length)
      }
      return list
    })
  }), [run, fetchItems, markPayment, accountId, partnerId, date])
  useEffect(() => { loadItems() }, [loadItems])

  // Chiều theo khoản đã chọn (dòng gốc), không theo tên tài khoản: khoản phải trả thì chi, tiền ra theo giá bình quân nên không hỏi tỷ giá.
  const chosen = items.filter(i => i.journalLineId in picked)
  const paying = chosen.length > 0 && chosen.every(i => i.side === 'Credit')
  const payload = () => {
    const r = paying ? null : parseRate(rate)
    if (!paying && !r) throw new Error('Tỷ giá thanh toán không hợp lệ (tối đa 6 chữ số thập phân).')
    const list = Object.entries(picked).map(([journalLineId, v]) => {
      const amount = parseMoney(v)
      if (!amount) throw new Error('Số nguyên tệ thanh toán không hợp lệ.')
      return { journalLineId, foreignAmount: amount, applyDiscount }
    })
    if (list.length === 0) throw new Error('Chọn ít nhất một hóa đơn.')
    return { date, cashAccountId, paymentRate: r, description, items: list }
  }

  return (
    <section className="panel" data-section="payment">
      <h3>Thu / chi ngoại tệ theo hóa đơn</h3>
      <p className="muted">Công nợ được ghi giảm theo tỷ giá ghi sổ của từng hóa đơn; tiền theo tỷ giá thanh toán; chênh lệch ghi vào TK vai trò FX_REALIZED_GAIN / FX_REALIZED_LOSS. Chứng từ được lập ở trạng thái Nháp để gửi duyệt.</p>
      <ErrorBox error={error} />
      <div className="form-grid">
        <label>TK công nợ <AccountSelect accounts={accounts} value={accountId} onChange={setAccountId} filter={a => a.openItemNature !== 'None'} ariaLabel="TK công nợ" /></label>
        <label>Đối tượng <PartnerSelect partners={partners} value={partnerId} onChange={setPartnerId} /></label>
        <label>TK tiền <AccountSelect accounts={accounts} value={cashAccountId} onChange={setCashAccountId} filter={a => a.cashKind !== 'None'} ariaLabel="TK tiền" /></label>
        {paying
          ? <div className="muted">Chi tiền: máy chủ tự tính tỷ giá xuất theo bình quân của tài khoản tiền tại ngày chi, không cần nhập.</div>
          : <label>Tỷ giá thu tiền <QtyInput inputMode="decimal" value={rate} onChange={e => setRate(e.target.value)} /></label>}
        <label>Diễn giải <input value={description} onChange={e => setDescription(e.target.value)} /></label>
      </div>
      {missing > 0 && <p className="msg error">{missing} khoản đã chọn không còn mở, chọn lại.</p>}
      {accountId && partnerId && itemsReady && items.length === 0 && <p className="muted">Đối tượng không có hóa đơn ngoại tệ còn mở.</p>}
      {items.length > 0 && <div className="scroll"><table className="grid"><thead><tr><th></th><th>Chứng từ</th><th>Hạn</th><th>Loại tiền</th><th className="num">Nguyên tệ còn lại</th><th className="num">Giá trị ghi sổ còn lại</th><th className="num">Thanh toán (nguyên tệ)</th></tr></thead>
        <tbody>{items.map(i => <tr key={i.journalLineId}>
          <td><input type="checkbox" aria-label={`Chọn ${i.voucherNumber}`} checked={i.journalLineId in picked} onChange={e => setPicked(p => {
            const n = { ...p }; if (e.target.checked) n[i.journalLineId] = formatMoney(i.openForeign); else delete n[i.journalLineId]; return n })} /></td>
          <td>{i.voucherNumber}</td><td>{formatDate(i.dueDate)}</td><td>{i.foreignCurrency}</td>
          <td className="num">{formatMoney(i.openForeign)}</td><td className="num">{formatMoney(i.open)}</td>
          <td className="num">{i.journalLineId in picked && <QtyInput inputMode="decimal" aria-label="Nguyên tệ thanh toán" value={picked[i.journalLineId]}
            onChange={e => setPicked(p => ({ ...p, [i.journalLineId]: e.target.value }))} />}</td>
        </tr>)}</tbody></table></div>}
      <label style={{ display: 'block', marginTop: 8 }}><input type="checkbox" checked={applyDiscount} onChange={e => setApplyDiscount(e.target.checked)} /> Áp chiết khấu thanh toán theo điều khoản của hóa đơn (nguyên tệ, theo bậc và hạn tính từ ngày tiền về; áp cho mọi hóa đơn đã chọn)</label>
      {preview && <div className="msg ok">{formatMoney(preview.foreignTotal)} {preview.currency}: tiền {formatMoney(preview.cashAmount)} (tỷ giá {formatMoney(preview.cashRate)}{preview.paying && preview.cashForeignBefore ? `, bình quân của số dư ${formatMoney(preview.cashForeignBefore)} ${preview.currency} = ${formatMoney(preview.cashBookBefore ?? '0')} ngày ${formatDate(date)}` : ''}), giá trị ghi sổ {formatMoney(preview.bookAmount)} →
        {preview.difference.startsWith('-') ? ' lỗ ' : ' lãi '}tỷ giá đã thực hiện {formatMoney(preview.difference.replace('-', ''))}{preview.discountForeign && preview.discountForeign !== '0' ? ` · chiết khấu thanh toán ${formatMoney(preview.discountForeign)} ${preview.currency} (ghi ${formatMoney(preview.discountBook ?? '0')})` : ''}</div>}
      <div style={{ display: 'flex', gap: 8, marginTop: 8 }}>
        <button disabled={busy || !cashAccountId || !description.trim()} onClick={() => run(() => fetchPreview(() => post<FxPreview>('/fx/payments/preview', payload())))}>Xem trước</button>
        <button className="primary" disabled={busy || !previewReady} onClick={() => run(async () => {
          if (!preview) return
          // Máy chủ tính lại và so với số vừa xem: tỷ giá bình quân, số dư hoặc khoản mở đổi ở máy khác thì từ chối, phải xem trước lại.
          const v = await post<{ number: string }>('/fx/payments', { ...payload(), expected: { currency: preview.currency, foreignTotal: preview.foreignTotal, cashAmount: preview.cashAmount,
            bookAmount: preview.bookAmount, difference: preview.difference, discountForeign: preview.discountForeign ?? '0', discountBook: preview.discountBook ?? '0' } })
            .catch(e => { clearPreview(); throw e })
          setPicked({}); markPayment([cashAccountId, rate, description, {}]); clearPreview(); await loadItems()
          onDone(`Đã lập chứng từ ${v.number} (Nháp) — gửi duyệt và ghi sổ ở màn hình Chứng từ.`)
        })}>Lập chứng từ nháp</button>
      </div>
    </section>
  )
}