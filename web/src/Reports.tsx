import { PRODUCT_NAME } from './brand'
import { DebtOffset } from './DebtOffset'
import { PastVouchers } from './PastVouchers'
import { useEffect, useRef, useState } from 'react'
import { get, post, type OpenItem, type TrialBalanceRow } from './api'
import { askText } from './ask'
import { AccountSelect, BookExport, BookTable, ErrorBox, ExportButton, PartnerSelect } from './common'
import { foreignBook, foreignForms, formLines, ledgerBook, ledgerForms, partnerBook, periodText, suggestForm, trialBalanceColumns, type BookHead, type ForeignForm, type Ledger, type LedgerForm, type PartnerBalances } from './bookform'
import { PrintedAt } from './printedat'
import { navStore } from './nav'
import { TYPE_VI } from './labels'
import { useAction, useCatalog } from './hooks'
import { PrintCompany, PrintJob } from './print'
import { addMoney, amountInWords, formatDate, formatMoney, parseMoney, today } from './money'
import { MoneyInput } from './MoneyInput'
import { useFresh, useResetOnChange } from './fresh'

const firstOfMonth = () => today().slice(0, 8) + '01'

export function TrialBalanceView() {
  const [from, setFrom] = useState(firstOfMonth())
  const [to, setTo] = useState(today())
  const [rollup, setRollup] = useState(true)
  const { value: data, ready, load: fetchData } = useFresh<{ isBalanced: boolean; rows: TrialBalanceRow[]; groups: TrialBalanceRow[]; totals: Record<string, string>; head: BookHead }>(`${from}|${to}|${rollup}`)
  const { busy, error, run } = useAction()
  const load = () => run(() => fetchData(async () => {
    const [balance, head] = await Promise.all([get<Omit<NonNullable<typeof data>, 'head'>>(`/reports/trial-balance?from=${from}&to=${to}&rollup=${rollup}`), get<BookHead>(`/reports/book-head?asOf=${to}`)])
    return { ...balance, head }
  }))
  const t = data?.totals
  // Parent (summary) accounts interleaved with their children by account code; they never enter the totals.
  const lines = data ? [...data.rows, ...(data.groups ?? [])].sort((a, b) => (a.accountCode < b.accountCode ? -1 : a.accountCode > b.accountCode ? 1 : (b.isGroup ? 1 : 0) - (a.isGroup ? 1 : 0))) : []
  const amounts = (r: TrialBalanceRow) => [r.openingDebit, r.openingCredit, r.periodDebit, r.periodCredit, r.closingDebit, r.closingCredit]
  return (
    <>
      <div className="toolbar">
        <h2>Bảng cân đối số phát sinh</h2>
        <label>Từ ngày<input type="date" value={from} onChange={e => setFrom(e.target.value)} /></label>
        <label>Đến ngày<input type="date" value={to} onChange={e => setTo(e.target.value)} /></label>
        <label><input type="checkbox" checked={rollup} onChange={e => setRollup(e.target.checked)} /> Cộng dồn TK tổng hợp</label>
        <button className="primary" onClick={load} disabled={busy}>Xem</button>
        <ExportButton fileName={`BCDPS_${from}_${to}`} sheet="BCĐPS" title="Bảng cân đối số phát sinh" subtitle={`Từ ngày ${from.split('-').reverse().join('/')} đến ngày ${to.split('-').reverse().join('/')}`} disabled={!ready}
          columns={trialBalanceColumns} form={formLines('S06-DN', data?.head.regime)}
          rows={lines.map(r => [r.accountCode, '  '.repeat(r.level ?? 0) + r.accountName, ...amounts(r)])}
          totals={t ? [['', 'Tổng cộng', t.totalOpeningDebit, t.totalOpeningCredit, t.totalPeriodDebit, t.totalPeriodCredit, t.totalClosingDebit, t.totalClosingCredit]] : undefined}
          warnings={[...(data && !data.isBalanced ? ['Bảng KHÔNG cân đối, cần kiểm tra trước khi dùng.'] : []), ...(rollup ? ['Có dòng tài khoản tổng hợp đã gồm số của tài khoản chi tiết; dòng Cộng không cộng trùng.'] : [])]} />
      </div>
      <ErrorBox error={error} />
      {data && (
        <>
          <div className={`msg ${data.isBalanced ? 'ok' : 'error'}`}>{data.isBalanced ? 'Cân đối: tổng Nợ = tổng Có ở mọi cột.' : 'KHÔNG cân đối — cần kiểm tra ngay.'}</div>
          <div className="scroll">
            <table className="grid">
              <thead><tr><th>TK</th><th>Tên tài khoản</th><th className="num">Dư đầu Nợ</th><th className="num">Dư đầu Có</th><th className="num">PS Nợ</th><th className="num">PS Có</th><th className="num">Dư cuối Nợ</th><th className="num">Dư cuối Có</th></tr></thead>
              <tbody>{lines.map(r => (
                <tr key={r.accountCode + (r.isGroup ? 'g' : '')} style={{ ...(r.isGroup ? { fontWeight: 600 } : {}), cursor: r.accountId && !r.isGroup ? 'pointer' : undefined }}
                  title={r.accountId && !r.isGroup ? 'Bấm để xem sổ chi tiết tài khoản này' : undefined}
                  onClick={() => { if (r.accountId && !r.isGroup) navStore.go?.('ledger', undefined, { ledger: { accountId: r.accountId, from, to } }) }}><td>{r.accountCode}</td>
                  <td style={{ paddingLeft: 8 + 14 * (r.level ?? 0) }}>{r.accountName}</td>
                  {amounts(r).map((v, i) => <td key={i} className="num">{v === '0' ? '' : formatMoney(v)}</td>)}</tr>))}
              </tbody>
              {t && <tfoot><tr><td colSpan={2}>Cộng</td>
                {['totalOpeningDebit', 'totalOpeningCredit', 'totalPeriodDebit', 'totalPeriodCredit', 'totalClosingDebit', 'totalClosingCredit'].map(k => <td key={k} className="num">{formatMoney(t[k])}</td>)}</tr></tfoot>}
            </table>
          </div>
        </>
      )}
    </>
  )
}

type LedgerView = LedgerForm | ForeignForm | 'partners'
const isForeign = (v: LedgerView): v is ForeignForm => v === 'S32-DN' || v === 'S33-DN'

export function AccountLedgerView() {
  const { accounts, partners } = useCatalog()
  const [jump] = useState(() => navStore.intent?.ledger)
  const [accountId, setAccountId] = useState(jump?.accountId ?? '')
  const [partnerId, setPartnerId] = useState('')
  const [from, setFrom] = useState(jump?.from ?? firstOfMonth())
  const [to, setTo] = useState(jump?.to ?? today())
  const [chosen, setChosen] = useState<LedgerView | ''>('')   // trống: theo loại tài khoản
  const account = accounts.find(a => a.id === accountId), view: LedgerView = chosen || suggestForm(account)
  const foreign = isForeign(view)
  // Các loại ngoại tệ đã ghi trên tài khoản, hỏi máy chủ khi mở sổ bằng ngoại tệ.
  const [known, setKnown] = useState<{ accountId: string; currencies: string[] } | null>(null)
  const [wanted, setWanted] = useState('')
  const currencies = known?.accountId === accountId ? known.currencies : null, currency = !foreign || !currencies ? '' : currencies.includes(wanted) ? wanted : currencies[0] ?? ''
  const key = `${accountId}|${partnerId}|${from}|${to}|${view === 'partners'}|${foreign ? currency : ''}`
  const { value: data, ready, load: fetchData } = useFresh<{ ledger: Ledger | null; balances: PartnerBalances | null; head: BookHead }>(key)
  const { busy, error, run } = useAction()
  useEffect(() => {
    if (!foreign || !accountId) return
    run(async () => { const head = await get<BookHead>(`/reports/book-head?asOf=${to}&accountId=${accountId}`); setKnown({ accountId, currencies: head.currencies }) })
  }, [run, foreign, accountId, to])
  const load = () => run(() => fetchData(async () => {
    const q = new URLSearchParams({ accountId, from, to, ...(foreign ? { currency } : {}) })
    const head = get<BookHead>(`/reports/book-head?asOf=${to}&accountId=${accountId}`)
    if (view === 'partners') return { ledger: null, balances: await get<PartnerBalances>(`/reports/partner-balances?${q}`), head: await head }
    if (partnerId) q.set('partnerId', partnerId)
    return { ledger: await get<Ledger>(`/reports/account-ledger?${q}`), balances: null, head: await head }
  }))
  // Mở từ dòng bảng cân đối, từ chỉ tiêu báo cáo, hoặc từ một đối tượng ở bảng tổng hợp: hiện sổ ngay.
  const [opened, setOpened] = useState(jump ? 1 : 0)
  // oxlint-disable-next-line react-hooks/exhaustive-deps -- chạy một lần cho mỗi lần mở từ dòng khác; load đọc state mới nhất
  useEffect(() => { if (opened) load() }, [opened])
  const partner = partners.find(p => p.id === partnerId), period = periodText(from, to)
  const book = !data ? null : data.balances ? partnerBook(data.balances, period)
    : !data.ledger ? null : isForeign(view) ? foreignBook(view, data.ledger, { partner: partner ? `${partner.code} – ${partner.name}` : '', currency, period })
    : view !== 'partners' ? ledgerBook(view, data.ledger, { partner: partner ? `${partner.code} – ${partner.name}` : '', bankPlace: data.head.bankPlace, bankAccountNo: data.head.bankAccountNo, period }) : null
  const openPartner = (i: number) => { const id = data?.balances?.rows[i].partnerId; if (id) { setPartnerId(id); setChosen(''); setOpened(n => n + 1) } }
  return (
    <>
      <div className="toolbar">
        <h2>Sổ chi tiết tài khoản / Sổ quỹ</h2>
        <label>Tài khoản<AccountSelect accounts={accounts} value={accountId} onChange={id => { setAccountId(id); setChosen('') }} /></label>
        <label>Mẫu sổ<select value={view} onChange={e => setChosen(e.target.value as LedgerView)}>
          {Object.entries({ ...ledgerForms, ...foreignForms }).sort(([a], [b]) => a.localeCompare(b)).map(([k, name]) => <option key={k} value={k}>{k} – {name}</option>)}
          <option value="partners">Tổng hợp theo đối tượng</option></select></label>
        {view !== 'partners' && <label>Đối tượng<PartnerSelect partners={partners} value={partnerId} onChange={setPartnerId} /></label>}
        {foreign && <label>Loại ngoại tệ<select value={currency} onChange={e => setWanted(e.target.value)}>{(currencies ?? []).map(c => <option key={c}>{c}</option>)}</select></label>}
        <label>Từ ngày<input type="date" value={from} onChange={e => setFrom(e.target.value)} /></label>
        <label>Đến ngày<input type="date" value={to} onChange={e => setTo(e.target.value)} /></label>
        <button className="primary" onClick={() => load()} disabled={busy || !accountId || (foreign && !currency)}>Xem</button>
        {book && <BookExport book={book} regime={data?.head.regime} fileName={`${view === 'partners' ? 'Tong_hop_doi_tuong' : view.replace('-DN', '')}_${account?.code ?? ''}_${from}_${to}`} sheet={view === 'partners' ? 'Tổng hợp đối tượng' : view} disabled={!ready} />}
      </div>
      <ErrorBox error={error} />
      {foreign && currencies?.length === 0 && <p className="muted">Đến ngày đã chọn, tài khoản này chưa có dòng nào ghi bằng ngoại tệ.</p>}
      {book && <BookTable book={book} onRow={view === 'partners' ? openPartner : undefined} />}
      {book && view === 'partners' && <p className="muted">Bấm một dòng để mở sổ chi tiết của đối tượng đó.</p>}
    </>
  )
}

interface AllocationRow { id: string; allocationDate: string; amount: string; origin: string; isActive: boolean; voidReason: string | null; debitVoucherNumber: string; creditVoucherNumber: string; ownedBy: string | null }
const ALLOC_PAGE = 50
interface AutoPlan { pairs: { debitLineId: string; debitVoucherNumber: string; dueDate: string; creditLineId: string; creditVoucherNumber: string; amount: string; debitAfter: string; creditAfter: string }[]
  rest: { journalLineId: string; voucherNumber: string; side: 'Debit' | 'Credit'; open: string; usable: string; after: string }[]; total: string }
const ORIGIN_VI: Record<string, string> = { VOUCHER: 'Theo chứng từ', MANUAL: 'Thủ công', AUTO_FIFO: 'Ghép tự động', REVERSAL: 'Đảo chứng từ', INVOICE_REPLACEMENT: 'Thay thế hóa đơn' }

/** Biên bản đối chiếu công nợ: số dư đầu kỳ, phát sinh, số dư cuối kỳ của một đối tượng, hai bên cùng ký xác nhận. */
function DebtConfirmation({ ledger, partner, from, to, onDone }: { ledger: Ledger; partner: string; from: string; to: string; onDone: () => void }) {
  const d = (s: string) => s.split('-').reverse().join('/')
  const bal = ledger.closingBalance
  const neg = bal.startsWith('-')
  const abs = neg ? bal.slice(1) : bal
  return (
    <PrintJob onDone={onDone}>
      <div><b><PrintCompany /></b></div>
      <h1>BIÊN BẢN ĐỐI CHIẾU CÔNG NỢ</h1>
      <div className="center">Từ ngày {d(from)} đến ngày {d(to)} · Tài khoản {ledger.accountCode} – {ledger.accountName}</div>
      <p>Đối tượng: <b>{partner}</b></p>
      <table>
        <thead><tr><th>Ngày</th><th>Số CT</th><th>Diễn giải</th><th>Phát sinh Nợ</th><th>Phát sinh Có</th><th>Số dư</th></tr></thead>
        <tbody>
          <tr><td colSpan={5}><b>Số dư đầu kỳ</b></td><td className="num">{formatMoney(ledger.openingBalance)}</td></tr>
          {ledger.rows.map((r, i) => <tr key={i}><td>{d(r.postingDate)}</td><td>{r.voucherNumber}</td><td>{r.description}</td>
            <td className="num">{r.debit === '0' ? '' : formatMoney(r.debit)}</td><td className="num">{r.credit === '0' ? '' : formatMoney(r.credit)}</td><td className="num">{formatMoney(r.runningBalance)}</td></tr>)}
        </tbody>
        <tfoot>
          <tr><td colSpan={3}><b>Cộng phát sinh</b></td><td className="num">{formatMoney(ledger.totalDebit)}</td><td className="num">{formatMoney(ledger.totalCredit)}</td><td /></tr>
          <tr><td colSpan={5}><b>Số dư cuối kỳ ({neg ? 'Có' : 'Nợ'})</b></td><td className="num"><b>{formatMoney(abs)}</b></td></tr>
        </tfoot>
      </table>
      <p>Bằng chữ: <i>{amountInWords(abs)}</i></p>
      <p>Hai bên thống nhất số dư công nợ đến ngày {d(to)} như trên. Mọi chênh lệch (nếu có) xin phản hồi: ……………………………………………</p>
      <div className="signs"><div><b>Đại diện <PrintCompany /></b><br /><i>(Ký, họ tên, đóng dấu)</i></div><div><b>Đại diện {partner}</b><br /><i>(Ký, họ tên, đóng dấu)</i></div></div>
      <div className="foot">Mẫu in nội bộ {PRODUCT_NAME}. Số liệu là số đã ghi sổ, in lúc <PrintedAt />.</div>
    </PrintJob>
  )
}

/** Mọi phần của màn Công nợ lấy cùng một lần tải và cùng một bộ điều kiện; thiếu một phần thì không hiện phần nào. */
interface DebtView { aging: { bucketLabels: string[]; rows: AgingRow[] }; recon: { isReconciled: boolean; rows: unknown[] }; items: OpenItem[]; allocs: { rows: AllocationRow[]; total: number } }
interface AgingRow { partnerId: string; partnerCode: string; partnerName: string; notDue: string; buckets: string[]; openObligations: string; unappliedCredits: string; net: string; dueToday: string; noDueDate: string }

export function ReceivablesView() {
  const { accounts, partners } = useCatalog()
  // Chiều do phân hệ đang mở quyết định: Bán hàng → công nợ phải thu, Mua hàng → công nợ phải trả (hai chu trình không lẫn trong một danh sách tài khoản).
  const [side] = useState(() => navStore.kind)
  const openAccounts = accounts.filter(a => side === 'Sales' ? a.openItemNature === 'Receivable' : side === 'Purchase' ? a.openItemNature === 'Payable' : a.openItemNature !== 'None')
  const [accountId, setAccountId] = useState('')
  const [asOf, setAsOf] = useState(() => navStore.intent?.list?.to ?? today())
  const [partnerId, setPartnerId] = useState('')
  const [sel, setSel] = useState<string[]>([])
  const [anchor, setAnchor] = useState('')   // khoản gốc để chia cho nhiều chứng từ
  const [allocAmount, setAllocAmount] = useState('')
  const [confirm, setConfirm] = useState<Ledger | null>(null)
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()

  const key = `${accountId}|${partnerId}|${asOf}`
  const { value: view, ready, load: fetchView } = useFresh<DebtView>(key)
  // Đổi tài khoản, đối tượng hoặc ngày: bỏ ngay lựa chọn, khoản gốc, số tiền và biên bản của điều kiện cũ.
  useResetOnChange(key, () => { setSel([]); setAnchor(''); setAllocAmount(''); setConfirm(null); setInfo('') })
  const keyNow = useRef(key)
  useEffect(() => { keyNow.current = key }, [key])
  const aging = view?.aging ?? null, recon = view?.recon ?? null, items = view?.items ?? [], allocs = view?.allocs.rows ?? [], allocTotal = view?.allocs.total ?? 0
  const [allocSkip, setAllocSkip] = useState(0)
  const load = (skip = 0) => run(async () => {
    await fetchView(async () => {
      const [aging, recon, items, allocs] = await Promise.all([
        get<DebtView['aging']>(`/reports/aging?accountId=${accountId}&asOf=${asOf}`),
        get<DebtView['recon']>(`/reports/subledger-reconciliation?asOf=${asOf}`),
        partnerId ? get<OpenItem[]>(`/settlement/open-items?accountId=${accountId}&partnerId=${partnerId}&asOf=${asOf}`) : [],
        partnerId ? get<DebtView['allocs']>(`/settlement/allocation-page?accountId=${accountId}&partnerId=${partnerId}&skip=${skip}&take=${ALLOC_PAGE}`) : { rows: [], total: 0 },
      ])
      return { aging, recon, items, allocs }
    })
    setSel([]); setAnchor(''); setAllocAmount(''); setAllocSkip(skip)
  })
  const picked = items.filter(i => sel.includes(i.journalLineId))
  const anchorItem = items.find(i => i.journalLineId === anchor)
  const splitTargets = anchorItem ? picked.filter(i => i.side !== anchorItem.side && !i.foreignCurrency) : []
  const splitNeed = addMoney(splitTargets.map(t => t.open))
  const pd = picked.find(i => i.side === 'Debit'), pc = picked.find(i => i.side === 'Credit')
  const canMatch = picked.length === 2 && !!pd && !!pc && !pd.foreignCurrency && !pc.foreignCurrency
  // Largest amount both items can still take (decimal strings; never floats).
  const maxMatch = canMatch ? (addMoney([pd.open, '-' + pc.open]).startsWith('-') ? pd.open : pc.open) : '0'
  // Lập phiếu thu / chi cho đúng các khoản đã chọn: màn Thu/Chi tự tải lại số còn nợ, không mang số tiền từ đây.
  const nature = accounts.find(a => a.id === accountId)?.openItemNature
  const payable = picked.length > 0 && !!partnerId && picked.every(i => !i.foreignCurrency && i.side === (nature === 'Receivable' ? 'Debit' : 'Credit'))
  const settleNow = () => navStore.go?.('cash', undefined, { voucherType: nature === 'Receivable' ? 'CR' : 'CP', businessEvent: nature === 'Receivable' ? 'CUSTOMER_RECEIPT' : 'SUPPLIER_PAYMENT', from: { type: 'openItems', partnerId, lineIds: picked.map(i => i.journalLineId) } })
  // Khoản nguyên tệ: màn Ngoại tệ, một lần thanh toán chỉ một loại tiền.
  const fxPayable = picked.length > 0 && !!partnerId && picked.every(i => i.foreignCurrency && i.foreignCurrency === picked[0].foreignCurrency && i.side === (nature === 'Receivable' ? 'Debit' : 'Credit'))
  const settleFx = () => navStore.go?.('fx', undefined, { from: { type: 'fxItems', accountId, partnerId, lineIds: picked.map(i => i.journalLineId) } })
  // Khoản phải thu quá hạn khó đòi: mở phiếu đề nghị xóa nợ với đúng khách và đúng khoản; số còn nợ do màn đó tải lại.
  const canWriteOff = nature === 'Receivable' && payable
  const writeOff = () => navStore.go?.('salesapproval', undefined, { from: { type: 'receivable', partnerId, lineIds: picked.map(i => i.journalLineId) } })
  const match = () => run(async () => {
    const amount = allocAmount.trim() ? parseMoney(allocAmount) : maxMatch
    if (!amount) throw new Error('Số tiền phân bổ không hợp lệ.')
    await post('/settlement/allocate', { lineA: pd!.journalLineId, lineB: pc!.journalLineId, amount, date: asOf })
    setInfo('Đã phân bổ.'); await load()
  })
  // Chia một khoản (phiếu thu / khoản có chưa phân bổ) cho nhiều chứng từ trong một giao dịch: lấp theo hạn cũ nhất trước đến hết số còn của khoản gốc.
  const split = () => run(async () => {
    const targets = [...splitTargets].sort((a, b) => a.dueDate.localeCompare(b.dueDate) || a.postingDate.localeCompare(b.postingDate)).map(t => ({ lineId: t.journalLineId }))
    const res = await post<{ amount: string }[]>('/settlement/allocate-many', { anchorLineId: anchor, targets, date: asOf })
    setInfo(`Đã phân bổ ${res.length} chứng từ, tổng ${formatMoney(addMoney(res.map(r => r.amount)))}.`); await load()
  })
  const voidAlloc = async (a: AllocationRow) => {
    const reason = await askText(`Lý do hủy phân bổ ${a.debitVoucherNumber} ↔ ${a.creditVoucherNumber} (${formatMoney(a.amount)}):`)
    if (reason) run(async () => { await post(`/settlement/${a.id}/void`, { reason }); setInfo('Đã hủy phân bổ.'); await load() })
  }
  const printConfirmation = () => run(async () => {
    const q = new URLSearchParams({ accountId, partnerId, from: `${asOf.slice(0, 4)}-01-01`, to: asOf })
    const asked = key
    const ledger = await get<Ledger>(`/reports/account-ledger?${q}`)
    if (asked === keyNow.current) setConfirm(ledger)   // đã đổi đối tượng / tài khoản / ngày trong lúc tải: không in biên bản của người khác
  })
  // Ghép tự động: xem danh sách cặp trước, xác nhận mới ghi; máy chủ từ chối khi công nợ đã đổi so với danh sách đã xem.
  const { value: autoPlan, load: fetchAuto, clear: clearAuto } = useFresh<AutoPlan>(key)
  const auto = () => run(() => fetchAuto(() => get<AutoPlan>(`/settlement/auto-preview?accountId=${accountId}&partnerId=${partnerId}&date=${asOf}`)))
  const confirmAuto = () => run(async () => {
    if (!autoPlan) return
    const made = await post<unknown[]>('/settlement/auto', { accountId, partnerId, date: asOf, expected: autoPlan.pairs.map(p => ({ debitLineId: p.debitLineId, creditLineId: p.creditLineId, amount: p.amount })) }).catch(e => { clearAuto(); throw e })
    clearAuto(); setInfo(`Đã ghép ${made.length} cặp, tổng ${formatMoney(autoPlan.total)}.`); await load()
  })
  const [offsetting, setOffsetting] = useState(false)
  const [pastOffsets, setPastOffsets] = useState(false)

  return (
    <>
      <div className="toolbar">
        <h2>Công nợ</h2>
        <label>Tài khoản công nợ<AccountSelect accounts={openAccounts} value={accountId} onChange={setAccountId} /></label>
        <label>Đối tượng (chi tiết)<PartnerSelect partners={partners} value={partnerId} onChange={setPartnerId} /></label>
        <label>Đến ngày<input type="date" value={asOf} onChange={e => setAsOf(e.target.value)} /></label>
        <button className="primary" onClick={() => load()} disabled={busy || !accountId}>Xem</button>
        <button onClick={auto} disabled={busy || !accountId || !partnerId} title="Ghép khoản đến hạn trước với khoản trả trước, có xem trước">Ghép tự động</button>
        <button onClick={() => setOffsetting(true)} disabled={busy || !partnerId} title="Lập chứng từ bù trừ nợ phải thu với nợ phải trả của cùng đối tác">Bù trừ phải thu, phải trả</button>
        <button aria-pressed={pastOffsets} onClick={() => setPastOffsets(x => !x)}>{pastOffsets ? 'Ẩn chứng từ bù trừ' : 'Chứng từ bù trừ đã lập'}</button>
        <button onClick={printConfirmation} disabled={busy || !accountId || !partnerId}>Biên bản đối chiếu</button>
        <ExportButton fileName={`Tuoi_no_${asOf}`} sheet="Tuổi nợ" title="Bảng phân tích tuổi nợ" subtitle={`Tính đến ngày ${formatDate(asOf)}`} disabled={!ready}
          columns={[{ header: 'Mã' }, { header: 'Đối tượng', width: 36 }, { header: 'Chưa có hạn', numeric: true }, { header: 'Chưa đến hạn', numeric: true }, { header: 'Đến hạn đúng ngày xem', numeric: true },
            ...(aging?.bucketLabels ?? []).map(b => ({ header: `Quá hạn ${b} ngày`, numeric: true })),
            { header: 'Tổng còn nợ', numeric: true }, { header: 'Trả trước chưa phân bổ', numeric: true }, { header: 'Thuần', numeric: true }]}
          rows={(aging?.rows ?? []).map(r => [r.partnerCode, r.partnerName, r.noDueDate, r.notDue, r.dueToday, ...r.buckets, r.openObligations, r.unappliedCredits, r.net])} />
      </div>
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok">{info}</div>}
      {confirm && <DebtConfirmation ledger={confirm} partner={(() => { const p = partners.find(x => x.id === partnerId); return p ? `${p.code} – ${p.name}` : '' })()} from={`${asOf.slice(0, 4)}-01-01`} to={asOf} onDone={() => setConfirm(null)} />}
      {offsetting && partnerId && <DebtOffset partnerId={partnerId} date={asOf} onClose={() => setOffsetting(false)} />}
      {pastOffsets && <PastVouchers id="offset" title="Chứng từ bù trừ công nợ đã lập" madeBy="offset" reload={offsetting} />}
      {autoPlan && (
        <div className="panel">
          <strong>Ghép tự động đến {formatDate(asOf)}: {autoPlan.pairs.length} cặp, tổng {formatMoney(autoPlan.total)}</strong>
          <p className="muted">Thứ tự dùng: hạn nợ, ngày ghi sổ, số chứng từ. Chưa ghi gì cho đến khi xác nhận.</p>
          {autoPlan.pairs.length > 0 && <div className="scroll"><table className="grid">
            <thead><tr><th>Khoản bên Nợ</th><th>Hạn</th><th>Khoản bên Có</th><th className="num">Số ghép</th><th className="num">Bên Nợ còn</th><th className="num">Bên Có còn</th></tr></thead>
            <tbody>{autoPlan.pairs.map(p => <tr key={p.debitLineId + p.creditLineId}><td>{p.debitVoucherNumber}</td><td>{formatDate(p.dueDate)}</td><td>{p.creditVoucherNumber}</td>
              <td className="num">{formatMoney(p.amount)}</td><td className="num">{formatMoney(p.debitAfter)}</td><td className="num">{formatMoney(p.creditAfter)}</td></tr>)}</tbody>
          </table></div>}
          {autoPlan.rest.length > 0 && <p className="muted">Chưa dùng hết: {autoPlan.rest.map(r => `${r.voucherNumber} còn ${formatMoney(r.after)}${r.usable === r.open ? '' : ` (chỉ được phân bổ ${formatMoney(r.usable)} vì đã có phân bổ sau ngày này)`}`).join('; ')}</p>}
          <button className="primary" disabled={busy || autoPlan.pairs.length === 0} onClick={confirmAuto}>Ghi {autoPlan.pairs.length} cặp ghép</button> <button onClick={clearAuto}>Bỏ qua</button>
        </div>
      )}
      {recon && <div className={`msg ${recon.isReconciled ? 'ok' : 'error'}`}>{recon.isReconciled ? 'Sổ chi tiết công nợ khớp sổ cái.' : `Sổ chi tiết lệch sổ cái: ${recon.rows.length} dòng cần kiểm tra.`}</div>}
      {aging && (
        <div className="panel">
          <strong>Tuổi nợ đến {formatDate(asOf)}</strong>
          <div className="scroll"><table className="grid">
            <thead><tr><th>Đối tượng</th><th className="num" title="Chứng từ không khai hạn thanh toán: chưa xếp vào quá hạn, cần bổ sung hạn">Chưa có hạn</th><th className="num">Chưa đến hạn</th><th className="num">Đến hạn đúng ngày xem</th>{aging.bucketLabels.map(b => <th key={b} className="num">Quá hạn {b} ngày</th>)}<th className="num">Tổng còn nợ</th><th className="num">Trả trước chưa phân bổ</th><th className="num">Thuần</th></tr></thead>
            <tbody>{aging.rows.map(r => (
              <tr key={r.partnerId} onClick={() => setPartnerId(r.partnerId)} style={{ cursor: 'pointer' }}>
                <td>{r.partnerCode} – {r.partnerName}</td>{[r.noDueDate, r.notDue, r.dueToday].map((v, i) => <td key={i} className="num">{formatMoney(v)}</td>)}
                {r.buckets.map((b, i) => <td key={i} className="num">{formatMoney(b)}</td>)}
                <td className="num">{formatMoney(r.openObligations)}</td><td className="num">{formatMoney(r.unappliedCredits)}</td><td className="num">{formatMoney(r.net)}</td></tr>))}
            </tbody>
          </table></div>
        </div>
      )}
      {items.length > 0 && (
        <div className="panel">
          <div className="toolbar">
            <strong>Chứng từ còn mở</strong>
            <span className="muted">Chọn 1 khoản Nợ và 1 khoản Có để ghép tay</span>
            <label>Số tiền (để trống = tối đa {formatMoney(maxMatch)})<MoneyInput value={allocAmount} onChange={e => setAllocAmount(e.target.value)} disabled={!canMatch} /></label>
            <button className="primary" disabled={busy || !ready || !canMatch} onClick={match}>Ghép</button>
            {canWriteOff && <button disabled={busy || !ready} onClick={writeOff} title="Mở phiếu đề nghị xóa nợ khó đòi với đúng các khoản đã chọn">Đề nghị xóa nợ ({picked.length} khoản)</button>}
            <button disabled={busy || !ready || !payable} onClick={settleNow} title="Chọn các khoản còn nợ rồi lập phiếu; phân bổ đúng các khoản đã chọn">{nature === 'Receivable' ? 'Lập phiếu thu' : 'Lập phiếu chi'} ({picked.length} khoản)</button>
            <span className="muted">| Hoặc chia một khoản cho nhiều chứng từ: chọn "Gốc" ở một dòng rồi tích các dòng đối ứng</span>
            <button disabled={busy || !ready || !anchorItem || anchorItem.foreignCurrency != null || splitTargets.length === 0} onClick={split}
              title={anchorItem ? `Khoản gốc còn ${formatMoney(anchorItem.open)}; các chứng từ chọn cần ${formatMoney(splitNeed)}` : ''}>
              Chia khoản gốc cho {splitTargets.length} chứng từ{anchorItem ? ` (còn ${formatMoney(anchorItem.open)})` : ''}</button>
            {anchor && <button className="link" onClick={() => { setAnchor(''); setSel([]) }}>Bỏ khoản gốc</button>}
            {picked.some(i => i.foreignCurrency) && <button disabled={busy || !ready || !fxPayable} onClick={settleFx} title="Thu / chi bằng nguyên tệ cho đúng các khoản đã chọn (cùng một loại tiền)">Thu / chi ngoại tệ ({picked.length} khoản)</button>}
          </div>
          <div className="scroll"><table className="grid">
            <thead><tr><th /><th>Gốc</th><th>Ngày</th><th>Hạn</th><th>Số CT</th><th>Loại</th><th>Chiều</th><th className="num">Số tiền</th><th className="num">Đã phân bổ</th><th className="num">Còn lại</th></tr></thead>
            <tbody>{items.map(o => (
              <tr key={o.journalLineId}><td><input type="checkbox" aria-label={`Chọn ${o.voucherNumber}`} checked={sel.includes(o.journalLineId)}
                disabled={!!anchorItem && (o.side === anchorItem.side || o.journalLineId === anchor)}
                onChange={e => setSel(s => e.target.checked
                  ? (anchorItem ? [...s, o.journalLineId] : [...s.filter(id => items.find(i => i.journalLineId === id)?.side !== o.side), o.journalLineId])
                  : s.filter(id => id !== o.journalLineId))} /></td>
                <td><input type="radio" name="anchor" aria-label={`Chọn ${o.voucherNumber} làm khoản gốc`} checked={anchor === o.journalLineId} disabled={!!o.foreignCurrency}
                  onChange={() => { setAnchor(o.journalLineId); setSel([]) }} /></td>
                <td>{formatDate(o.postingDate)}</td><td>{formatDate(o.dueDate)}</td><td>{o.voucherNumber}{o.originVoucherNumber && <span className="muted"> (gốc {o.originVoucherNumber})</span>}</td><td>{TYPE_VI[o.voucherType] ?? o.voucherType}</td>
                <td>{o.side === 'Debit' ? 'Nợ' : 'Có'}</td><td className="num">{formatMoney(o.amount)}</td><td className="num">{formatMoney(o.allocated)}</td><td className="num">{formatMoney(o.open)}</td></tr>))}
            </tbody>
          </table></div>
        </div>
      )}
      {allocs.length > 0 && (
        <div className="panel">
          <strong>Lịch sử phân bổ của đối tượng</strong>
          <div className="scroll"><table className="grid">
            <thead><tr><th>Ngày</th><th>CT bên Nợ</th><th>CT bên Có</th><th className="num">Số tiền</th><th>Nguồn</th><th>Trạng thái</th><th /></tr></thead>
            <tbody>{allocs.map(a => (
              <tr key={a.id} style={a.isActive ? undefined : { opacity: 0.55 }}>
                <td>{formatDate(a.allocationDate)}</td><td>{a.debitVoucherNumber}</td><td>{a.creditVoucherNumber}</td><td className="num">{formatMoney(a.amount)}</td>
                <td>{ORIGIN_VI[a.origin] ?? a.origin}</td><td>{a.isActive ? 'Hiệu lực' : `Đã hủy: ${a.voidReason ?? ''}`}</td>
                <td>{a.isActive && (a.ownedBy ? <span className="muted" title="Đảo hoặc hủy ở nghiệp vụ nguồn">Thuộc {a.ownedBy}</span> : <button className="danger" disabled={busy} onClick={() => voidAlloc(a)}>Hủy</button>)}</td></tr>))}
            </tbody>
          </table></div>
          {allocTotal > ALLOC_PAGE && <div className="toolbar"><span>Dòng {allocSkip + 1}–{allocSkip + allocs.length} trong {allocTotal}</span>
            <button disabled={busy || allocSkip === 0} onClick={() => load(Math.max(0, allocSkip - ALLOC_PAGE))}>Trang trước</button>
            <button disabled={busy || allocSkip + allocs.length >= allocTotal} onClick={() => load(allocSkip + ALLOC_PAGE)}>Trang sau</button></div>}
        </div>
      )}
    </>
  )
}

interface JournalRow { postingDate: string; voucherType: string; voucherNumber: string; lineNo: number; accountCode: string; partnerCode: string | null; debit: string; credit: string; description: string | null }

/** Sổ Nhật ký chung: every posted line in date / voucher order. */
export function GeneralJournalView() {
  const [from, setFrom] = useState(firstOfMonth())
  const [to, setTo] = useState(today())
  const { value: rows, ready, load } = useFresh<JournalRow[]>(`${from}|${to}`)
  const { busy, error, run } = useAction()
  return (
    <>
      <div className="toolbar">
        <h2>Sổ Nhật ký chung</h2>
        <label>Từ ngày<input type="date" value={from} onChange={e => setFrom(e.target.value)} /></label>
        <label>Đến ngày<input type="date" value={to} onChange={e => setTo(e.target.value)} /></label>
        <button className="primary" disabled={busy} onClick={() => run(() => load(() => get<JournalRow[]>(`/reports/general-journal?from=${from}&to=${to}`)))}>Xem</button>
        <ExportButton fileName={`So_nhat_ky_chung_${from}_${to}`} sheet="Nhật ký chung" title="Sổ Nhật ký chung" subtitle={`Từ ngày ${from.split('-').reverse().join('/')} đến ngày ${to.split('-').reverse().join('/')}`} disabled={!ready}
          columns={[{ header: 'Ngày' }, { header: 'Số CT' }, { header: 'Loại' }, { header: 'Diễn giải', width: 40 }, { header: 'TK' }, { header: 'Đối tượng' },
            { header: 'Nợ', numeric: true }, { header: 'Có', numeric: true }]}
          rows={(rows ?? []).map(r => [r.postingDate, r.voucherNumber, TYPE_VI[r.voucherType] ?? r.voucherType, r.description, r.accountCode, r.partnerCode, r.debit, r.credit])} />
      </div>
      <ErrorBox error={error} />
      {rows && <div className="scroll"><table className="grid">
        <thead><tr><th>Ngày</th><th>Số CT</th><th>Loại</th><th>Diễn giải</th><th>TK</th><th>Đối tượng</th><th className="num">Nợ</th><th className="num">Có</th></tr></thead>
        <tbody>{rows.map(r => <tr key={`${r.voucherNumber}-${r.lineNo}`}><td>{formatDate(r.postingDate)}</td><td>{r.voucherNumber}</td><td>{TYPE_VI[r.voucherType] ?? r.voucherType}</td>
          <td>{r.description}</td><td>{r.accountCode}</td><td>{r.partnerCode}</td>
          <td className="num">{r.debit === '0' ? '' : formatMoney(r.debit)}</td><td className="num">{r.credit === '0' ? '' : formatMoney(r.credit)}</td></tr>)}
          {rows.length === 0 && <tr><td colSpan={8} className="muted">Không có bút toán trong khoảng ngày.</td></tr>}</tbody>
        <tfoot><tr><td colSpan={6}>Cộng</td><td className="num">{formatMoney(addMoney(rows.map(r => r.debit)))}</td><td className="num">{formatMoney(addMoney(rows.map(r => r.credit)))}</td></tr></tfoot>
      </table></div>}
    </>
  )
}