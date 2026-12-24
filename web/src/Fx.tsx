import { useCallback, useEffect, useRef, useState } from 'react'
import { useSourceRef } from './opentarget'
import { get, post, type OpenItem } from './api'
import { askText } from './ask'
import { AccountSelect, ErrorBox, PartnerSelect, FlowStrip, DoneMsg } from './common'
import { FxExplainPanel } from './FxExplain'
import { useAction, useCatalog } from './hooks'
import { type Info, doneOf, voucherLink, type DoneOf } from './done'
import { formatDate, formatMoney, parseMoney, parseRate, today } from './money'
import { useFresh, useResetOnChange } from './fresh'
import { QtyInput } from './QtyInput'

interface BalanceRow {
  accountId: string; accountCode: string; partnerId: string | null; partnerCode: string | null; currency: string
  foreignBalance: string; bookBalance: string; bookRate: string | null; revalued: boolean; note: string | null
}
interface PlanRow {
  journalLineId: string | null; accountId: string; accountCode: string; partnerId: string | null; partnerCode: string | null; voucherNumber: string | null; originVoucherNumber: string | null
  dueDate: string | null; currency: string; side: 'Debit' | 'Credit'; foreignBalance: string; bookBalance: string; bookRate: string | null; rate: string | null; target: string | null
  adjustment: string | null; isAdvance: boolean; excluded: boolean; note: string | null
}
interface Plan { neededRates: string[]; missingRates: string[]; rows: PlanRow[]; gains: string; losses: string; fingerprint: string }
interface RateInput { debit: string; credit: string; same: boolean }
const NO_RATE: RateInput = { debit: '', credit: '', same: true }
interface Run { id: string; revaluationDate: string; status: 'Active' | 'Reversed'; voucherId: string | null; rateSource: string; ratesJson: string }

export function FxView() {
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
  const [excluded, setExcluded] = useState<Record<string, string>>({})   // khoản không đánh giá lại → lý do
  const { value: plan, ready: planReady, load: fetchPlan, clear: clearPlan } = useFresh<Plan>(JSON.stringify([asOf, rates, Object.keys(excluded).sort()]))
  const load = useCallback(() => run(async () => {
    await fetchRows(() => get<BalanceRow[]>(`/fx/balances?asOf=${asOf}`))
    await fetchScope(() => post<Plan>('/fx/revaluations/preview', { date: asOf, rates: [] }))
    setRuns(await get<Run[]>('/fx/revaluations'))
  }), [run, fetchRows, fetchScope, asOf])
  useEffect(() => { load() }, [load])
  useResetOnChange(asOf, () => { setRates({}); setExcluded({}) })   // tỷ giá đã gõ là của ngày cũ

  const currencies = scope?.neededRates ?? []
  const advances = (scope?.rows ?? []).filter(r => r.isAdvance && r.journalLineId)
  const lastActive = runs.find(r => r.status === 'Active')
  const act = (fn: () => Promise<unknown>, msg: DoneOf) => run(async () => { const r = await fn(); setInfo(doneOf(msg, r)); await load() })

  const ratePayload = () => currencies.map(c => {
    const r = rates[c] ?? NO_RATE
    const debit = parseRate(r.debit), credit = r.same ? debit : parseRate(r.credit)
    if (!debit) throw new Error(`Nhập tỷ giá ${c} cho số dư Nợ (tối đa 6 chữ số thập phân).`)
    if (!credit) throw new Error(`Nhập tỷ giá ${c} cho số dư Có, hoặc chọn dùng chung một tỷ giá.`)
    return { currency: c, debitBalanceRate: debit, creditBalanceRate: credit }
  })
  const setRate = (c: string, patch: Partial<RateInput>) => setRates(x => ({ ...x, [c]: { ...(x[c] ?? NO_RATE), ...patch } }))
  const exclusions = Object.entries(excluded).map(([lineId, reason]) => ({ lineId, reason: reason.trim() })), unexplained = exclusions.some(x => !x.reason)
  const preview = () => run(async () => { const list = ratePayload(); await fetchPlan(() => post<Plan>('/fx/revaluations/preview', { date: asOf, rates: list, exclusions })) })
  const revalue = () => act(async () => {
    if (!plan) throw new Error('Xem trước rồi mới ghi sổ.')
    // Máy chủ tính lại và so dấu số liệu: khoản mở hoặc số dư đổi ở máy khác thì từ chối, phải xem trước lại.
    const r = await post<{ voucherId: string | null }>('/fx/revaluations', { date: asOf, rates: ratePayload(), rateSource: source, exclusions, fingerprint: plan.fingerprint }).catch(e => { clearPlan(); throw e })
    clearPlan()
    return r
  }, (r: { voucherId: string | null }) => ({ text: `Đã đánh giá lại số dư ngoại tệ ngày ${formatDate(asOf)}${r.voucherId ? ' và ghi sổ' : '; không có chênh lệch nên không có bút toán'}.`, links: r.voucherId ? [voucherLink(r.voucherId, 'bút toán đánh giá lại')] : [] }))

  return (
    <>
      <div className="toolbar">
        <h2>Ngoại tệ — số dư và đánh giá lại cuối kỳ</h2>
        <label>Tại ngày <input type="date" value={asOf} onChange={e => setAsOf(e.target.value)} /></label>
        <button onClick={() => load()}>Tải lại</button>
      </div>
      <p className="muted">Số dư theo từng tài khoản – đối tượng – loại tiền. Đánh giá lại áp dụng cho tiền, tiền gửi, vay và từng hóa đơn công nợ còn mở; chênh lệch ghi vào TK ánh xạ vai trò FX_REVALUATION. Tỷ giá áp cho số dư Nợ / số dư Có theo chính sách của doanh nghiệp (cần xác minh căn cứ TT99).</p>
      <FlowStrip steps={[
        { label: 'Tỷ giá theo ngày (nhập tay, có nguồn)', journal: false, count: 'bảng tỷ giá' },
        { label: 'Thu, chi ngoại tệ theo hóa đơn (tỷ giá bình quân di động)', journal: true, count: 'chênh lệch tỷ giá đã thực hiện' },
        { label: 'Đánh giá lại cuối kỳ (tiền, công nợ, vay)', journal: true, count: `${runs.length} lần đánh giá` },
        { label: 'Chênh lệch tỷ giá chưa thực hiện → kết chuyển', journal: true, screen: 'periods', count: 'khóa kỳ, kết chuyển' },
      ]} />
      <ErrorBox error={error} />
      {!error && <DoneMsg done={info} />}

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

      <FxPaymentPanel date={asOf} onDone={msg => { setInfo(msg); load() }} />

      <section className="panel">
        <h3>Đánh giá lại ngày {formatDate(asOf)}</h3>
        {scopeReady && currencies.length === 0 && <p className="muted">Không còn số dư nguyên tệ cần tỷ giá; chạy đánh giá lại vẫn xử lý phần quy đổi còn sót trên số dư nguyên tệ bằng 0.</p>}
        <div className="form-grid">
          {currencies.map(c => { const r = rates[c] ?? NO_RATE; return <div key={c}>
            <label>{c}: tỷ giá cho số dư Nợ (tài sản) <QtyInput inputMode="decimal" value={r.debit} onChange={e => setRate(c, { debit: e.target.value })} /></label>
            <label><input type="checkbox" checked={r.same} onChange={e => setRate(c, { same: e.target.checked })} /> Dùng chung tỷ giá này cho số dư Có (nợ phải trả)</label>
            {!r.same && <label>{c}: tỷ giá cho số dư Có (nợ phải trả) <QtyInput inputMode="decimal" value={r.credit} onChange={e => setRate(c, { credit: e.target.value })} /></label>}
          </div> })}
          <label>Nguồn tỷ giá <input value={source} onChange={e => setSource(e.target.value)} placeholder="Ngân hàng …, ngày giờ niêm yết" /></label>
        </div>
        {advances.length > 0 && <fieldset className="choices">
          <legend>Khoản ứng trước, khách trả trước bằng ngoại tệ</legend>
          <p className="muted">Khoản sẽ được cấn bằng hàng hóa, dịch vụ (không hoàn lại bằng tiền) thường không phải khoản mục tiền tệ. Bỏ chọn khoản không đánh giá lại; mặc định đánh giá tất cả như trước.</p>
          {advances.map(r => <div key={r.journalLineId}><label><input type="checkbox" checked={!(r.journalLineId! in excluded)}
            onChange={e => setExcluded(x => ({ ...Object.fromEntries(Object.entries(x).filter(([id]) => id !== r.journalLineId)), ...(e.target.checked ? {} : { [r.journalLineId!]: '' }) }))} /> {r.accountCode} · {r.partnerCode} · {r.originVoucherNumber ?? r.voucherNumber} · {formatMoney(r.foreignBalance)} {r.currency}</label>
            {r.journalLineId! in excluded && <label>Lý do không đánh giá lại {r.originVoucherNumber ?? r.voucherNumber} <input maxLength={200} value={excluded[r.journalLineId!]} onChange={e => setExcluded(x => ({ ...x, [r.journalLineId!]: e.target.value }))} /></label>}</div>)}
        </fieldset>}
        {plan && <div className="scroll"><table className="grid">
          <caption>Dự kiến đánh giá lại: lãi {formatMoney(plan.gains)}, lỗ {formatMoney(plan.losses)}. Hai số ghi riêng vào tài khoản chênh lệch đánh giá lại.</caption>
          <thead><tr><th>TK</th><th>Đối tượng</th><th>Chứng từ gốc</th><th>Hạn</th><th className="num">Nguyên tệ</th><th className="num">Giá trị ghi sổ</th><th className="num">Tỷ giá ghi sổ</th><th className="num">Tỷ giá đánh giá</th><th className="num">Giá trị mới</th><th className="num">Chênh lệch</th></tr></thead>
          <tbody>{plan.rows.map(r => <tr key={r.journalLineId ?? `${r.accountId}|${r.partnerId}|${r.currency}`}>
            <td>{r.accountCode}</td><td>{r.partnerCode}</td><td>{r.originVoucherNumber ?? r.voucherNumber ?? 'Số dư tài khoản'}{r.note && <span className="muted"> {r.note}</span>}</td><td>{r.dueDate ? formatDate(r.dueDate) : ''}</td>
            <td className="num">{formatMoney(r.foreignBalance)} {r.currency}</td><td className="num">{formatMoney(r.bookBalance)}</td><td className="num">{r.bookRate == null ? '' : formatMoney(r.bookRate)}</td>
            <td className="num">{r.rate == null ? '' : formatMoney(r.rate)}</td><td className="num">{r.target == null ? '' : formatMoney(r.target)}</td>
            <td className="num">{r.adjustment == null ? '' : formatMoney(r.adjustment)}</td></tr>)}</tbody>
        </table></div>}
        <div style={{ display: 'flex', gap: 8, marginTop: 8 }}>
          <button disabled={busy || !scopeReady} onClick={preview}>Xem trước đánh giá lại</button>
          <button className="primary" disabled={busy || !ready || !planReady || !source.trim() || unexplained} onClick={revalue} title={!planReady ? 'Xem trước rồi mới ghi sổ' : unexplained ? 'Ghi lý do cho từng khoản không đánh giá lại' : ''}>Đánh giá lại và ghi sổ</button>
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
  const preselect = useRef(source?.lineIds)
  const loadItems = useCallback(() => run(async () => {
    if (!accountId || !partnerId) return
    await fetchItems(async () => {
      const list = (await get<OpenItem[]>(`/settlement/open-items?accountId=${accountId}&partnerId=${partnerId}&asOf=${date}`)).filter(i => i.foreignCurrency && i.openForeign && i.openForeign !== '0')
      const want = preselect.current; preselect.current = undefined
      if (want) {
        const found = list.filter(i => want.includes(i.journalLineId))
        setPicked(Object.fromEntries(found.map(i => [i.journalLineId, i.openForeign ?? '']))); setMissing(want.length - found.length)
      }
      return list
    })
  }), [run, fetchItems, accountId, partnerId, date])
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
    <section className="panel">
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
            const n = { ...p }; if (e.target.checked) n[i.journalLineId] = i.openForeign ?? ''; else delete n[i.journalLineId]; return n })} /></td>
          <td>{i.voucherNumber}</td><td>{formatDate(i.dueDate)}</td><td>{i.foreignCurrency}</td>
          <td className="num">{formatMoney(i.openForeign)}</td><td className="num">{formatMoney(i.open)}</td>
          <td className="num">{i.journalLineId in picked && <input inputMode="decimal" aria-label="Nguyên tệ thanh toán" value={picked[i.journalLineId]}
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
          setPicked({}); clearPreview(); await loadItems()
          onDone(`Đã lập chứng từ ${v.number} (Nháp) — gửi duyệt và ghi sổ ở màn hình Chứng từ.`)
        })}>Lập chứng từ nháp</button>
      </div>
    </section>
  )
}