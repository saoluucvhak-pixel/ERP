import { PRODUCT_NAME } from './brand'
import { useCallback, useEffect, useState } from 'react'
import { get, post, put, session } from './api'
import { readyItems, useOpenItems, type OpenQuery } from './openitems'
import { OpenItemState } from './OpenItemState'
import { askText } from './ask'
import { AccountSelect, ErrorBox, ExportButton, Modal, ModalClose, PartnerSelect, FlowStrip } from './common'
import { PrintedAt } from './printedat'
import { useAction, useCatalog } from './hooks'
import { PrintCompany, PrintJob } from './print'
import { addMoney, formatDate, formatMoney, mulMoney, parseMoney, parseRate, today } from './money'
import { CurrencySelect } from './CurrencySelect'
import type { OpenItem } from './api'
import { QtyInput } from './QtyInput'
import { MoneyInput } from './MoneyInput'
import { confirmLeave, useDraftGuard, useOpenGuard, useUnsavedGuard, useUnsavedWhenChanged } from './unsaved'
import { SmartFilter } from './SmartFilter'
import { useFilterState } from './filterstate'
import { matchesQuery } from './filter'
import { notPreparer } from './approval'
import { intentTab } from './opentarget'
import { useFresh } from './fresh'

interface Holder { id: string; partnerId: string; partnerCode: string; partnerName: string; isIndividual: boolean; isActive: boolean; committedCapital: string; contributed: string; remaining: string; ownershipPercent: string | null; pending?: string }
interface Move { id: string; shareholderId: string; partnerCode: string; partnerName: string; kind: 'Contribution' | 'Withdrawal'; date: string; amount: string; voucherNumber: string | null; voucherPending: boolean; note: string | null; currency: string | null; foreignAmount: string | null; exchangeRate: string | null; counterAccountCode: string | null; evidence: string | null }
interface SourceVoucher { voucherId: string; number: string; postingDate: string; description: string; remaining: string }
type DStatus = 'Draft' | 'Approved' | 'Declared' | 'Cancelled'
interface Div { id: string; number: string; resolutionDate: string; description: string; totalAmount: string; pitRatePercent: string; status: DStatus; declarationVoucherNumber: string | null; declarationPending: boolean; pitTotal: string; netTotal: string }
interface DLine { shareholderId: string; partnerCode: string; partnerName: string; isIndividual: boolean; capitalBasis: string; percent: string | null; gross: string; pitWithheld: string; net: string; paymentVoucherNumber: string | null; paymentPending: boolean; paid: boolean }
interface DView { row: Div; decisionNote: string | null; lines: DLine[] }
const DSTATUS_VI: Record<DStatus, string> = { Draft: 'Dự thảo', Approved: 'Đã duyệt', Declared: 'Đã ghi nhận phải trả', Cancelled: 'Đã hủy/từ chối' }

/** Vốn góp và cổ tức: danh sách chủ sở hữu (cam kết, thực góp, tỷ lệ), góp / rút vốn tạo chứng từ nháp, phương án chia cổ tức → duyệt → ghi nhận phải trả (khấu trừ TNCN) → chi từng người. */
export function EquityView() {
  const [tab, showTab] = useState(() => intentTab(['holders', 'moves', 'dividends'], 'holders'))
  const setTab = async (t: typeof tab) => { if (t !== tab && await confirmLeave()) showTab(t) }
  return (
    <>
      <div className="toolbar"><h2>Vốn góp và cổ tức</h2>
        <button className={tab === 'holders' ? 'primary' : ''} onClick={() => setTab('holders')}>Chủ sở hữu</button>
        <button className={tab === 'moves' ? 'primary' : ''} onClick={() => setTab('moves')}>Góp / rút vốn</button>
        <button className={tab === 'dividends' ? 'primary' : ''} onClick={() => setTab('dividends')}>Chia cổ tức</button></div>
      {tab === 'holders' && <Holders />}
      {tab === 'moves' && <Moves />}
      {tab === 'dividends' && <Dividends />}
    </>
  )
}

function Holders() {
  const { partners } = useCatalog()
  const [asOf, setAsOf] = useState(today())
  // Số liệu, tên tệp, tiêu đề xuất gắn với đúng một lần tải theo ngày: đổi ngày thì bỏ số cũ, phản hồi (kể cả lỗi) của ngày cũ về muộn bị bỏ.
  const { value: seen, ready, load: fetchRows } = useFresh<{ asOf: string; rows: Holder[] }>(asOf)
  const rows = seen?.rows ?? []
  const [f, pf, cf] = useFilterState('equity-holders')
  const [nw, setNw] = useState({ partnerId: '', committed: '', individual: true })
  const [edit, setEdit] = useState<Record<string, { committed: string; individual: boolean; active: boolean }>>({})
  const { busy, error, run, setError } = useAction()
  useUnsavedWhenChanged(nw)
  useUnsavedGuard(Object.keys(edit).length > 0)
  const load = useCallback(() => run(() => fetchRows(async () => ({ asOf, rows: await get<Holder[]>(`/equity/shareholders?asOf=${asOf}`) }))), [run, fetchRows, asOf])
  useEffect(() => { load() }, [load])
  const shown = rows.filter(r => matchesQuery(`${r.partnerCode} ${r.partnerName}`, r.contributed, f.q))
  const val = (r: Holder) => edit[r.id] ?? { committed: formatMoney(r.committedCapital), individual: r.isIndividual, active: r.isActive }
  return (
    <>
      <ErrorBox error={error} />
      <div className="toolbar"><label>Tính đến ngày<input type="date" value={asOf} onChange={e => setAsOf(e.target.value)} /></label>
        <ExportButton fileName={`Chu_so_huu_${seen?.asOf ?? asOf}`} sheet="Chủ sở hữu" title="Danh sách chủ sở hữu và vốn góp" subtitle={`Tính đến ngày ${formatDate(seen?.asOf ?? asOf)}`} disabled={!ready || shown.length === 0}
          columns={[{ header: 'Mã', width: 12 }, { header: 'Tên', width: 30 }, { header: 'Vốn cam kết', numeric: true, width: 18 }, { header: 'Thực góp', numeric: true, width: 18 }, { header: 'Còn phải góp', numeric: true, width: 18 }, { header: 'Tỷ lệ %', numeric: true, width: 10 }]}
          rows={shown.map(r => [r.partnerCode, r.partnerName, r.committedCapital, r.contributed, r.remaining, r.ownershipPercent])} /></div>
      <div className="panel form-row">
        <label>Đối tượng<PartnerSelect partners={partners.filter(p => !rows.some(r => r.partnerId === p.id))} value={nw.partnerId} onChange={id => setNw({ ...nw, partnerId: id })} /></label>
        <label>Vốn cam kết<MoneyInput value={nw.committed} onChange={e => setNw({ ...nw, committed: e.target.value })} /></label>
        <label className="check"><input type="checkbox" checked={nw.individual} onChange={e => setNw({ ...nw, individual: e.target.checked })} /> Cá nhân (khấu trừ TNCN cổ tức)</label>
        <button className="primary" style={{ alignSelf: 'flex-end' }} disabled={busy || !nw.partnerId} onClick={() => run(async () => {
          const c = nw.committed.trim() ? parseMoney(nw.committed) : '0'
          if (!c) { setError(new Error('Vốn cam kết không hợp lệ.')); return }
          await post('/equity/shareholders', { partnerId: nw.partnerId, committedCapital: c, isIndividual: nw.individual }); setNw({ partnerId: '', committed: '', individual: true }); await load()
        })}>Thêm chủ sở hữu</button>
      </div>
      <SmartFilter label="Chủ sở hữu" state={f} patch={pf} clear={cf} shown={shown.length} total={rows.length} placeholder="Tìm mã, tên" />
      <div className="scroll"><table className="grid">
        <thead><tr><th>Mã</th><th>Tên</th><th className="num">Vốn cam kết</th><th className="num">Thực góp</th><th className="num">Còn phải góp</th><th className="num">Tỷ lệ %</th><th>Cá nhân</th><th>Đang theo dõi</th><th /></tr></thead>
        <tbody>{shown.map(r => { const v = val(r); const dirty = !!edit[r.id]; return <tr key={r.id}>
          <td>{r.partnerCode}</td><td>{r.partnerName}</td>
          <td className="num"><MoneyInput size={14} aria-label="Vốn cam kết" value={v.committed} onChange={e => setEdit(s => ({ ...s, [r.id]: { ...v, committed: e.target.value } }))} /></td>
          <td className="num">{formatMoney(r.contributed)}{r.pending && r.pending !== '0' && <div className="muted">chờ ghi sổ {formatMoney(r.pending)}</div>}</td><td className="num">{formatMoney(r.remaining)}</td><td className="num">{r.ownershipPercent == null ? '' : formatMoney(r.ownershipPercent)}</td>
          <td><input type="checkbox" aria-label="Cá nhân" checked={v.individual} onChange={e => setEdit(s => ({ ...s, [r.id]: { ...v, individual: e.target.checked } }))} /></td>
          <td><input type="checkbox" aria-label="Đang theo dõi" checked={v.active} onChange={e => setEdit(s => ({ ...s, [r.id]: { ...v, active: e.target.checked } }))} /></td>
          <td>{dirty && <button className="primary" disabled={busy} onClick={() => run(async () => {
            const c = parseMoney(v.committed); if (!c) { setError(new Error('Vốn cam kết không hợp lệ.')); return }
            await put(`/equity/shareholders/${r.id}`, { committedCapital: c, isIndividual: v.individual, isActive: v.active, note: null }); setEdit(s => { const n = { ...s }; delete n[r.id]; return n }); await load()
          })}>Lưu</button>}</td></tr> })}
          {shown.length === 0 && <tr><td colSpan={9} className="muted">{seen ? 'Chưa có chủ sở hữu.' : busy ? 'Đang tải…' : 'Chưa có số liệu của ngày này.'}</td></tr>}</tbody>
        <tfoot>{shown.length > 0 && <tr><td colSpan={2}><b>Cộng</b></td><td className="num"><b>{formatMoney(addMoney(shown.map(r => r.committedCapital)))}</b></td><td className="num"><b>{formatMoney(addMoney(shown.map(r => r.contributed)))}</b></td><td className="num"><b>{formatMoney(addMoney(shown.map(r => r.remaining)))}</b></td><td colSpan={4} /></tr>}</tfoot>
      </table></div>
    </>
  )
}

type Way = 'cash' | 'account' | 'voucher'
/** Khoản công nợ bằng đồng tiền hạch toán còn mở của chủ sở hữu, đúng chiều theo loại nghiệp vụ (`equity:Credit` góp vốn, `equity:Debit` rút vốn). */
const fetchEquityDebts = async (q: OpenQuery) => {
  const side = q.scope === 'equity:Credit' ? 'Credit' : 'Debit'
  return (await get<OpenItem[]>(`/settlement/open-items?${new URLSearchParams({ accountId: q.accountId, partnerId: q.partnerId, asOf: q.asOf })}`)).filter(d => !d.foreignCurrency && d.side === side && d.open !== '0')
}
const NO_MOVES: Move[] = []

function Moves() {
  const { accounts } = useCatalog()
  const [holders, setHolders] = useState<Holder[]>([])
  const [f, pf, cf] = useFilterState('equity-moves')
  // Danh sách góp, rút theo khoảng ngày của lần tải đang hiện: đổi khoảng ngày thì phản hồi của khoảng cũ về muộn bị bỏ.
  const { value: moved, load: fetchMoves } = useFresh<Move[]>(`${f.from}|${f.to}`)
  const rows = moved ?? NO_MOVES
  const [form, setForm] = useState({ holder: '', kind: 'Contribution', date: today(), way: 'cash' as Way, amount: '', currency: '', rate: '', cash: '', counter: '', settle: '', source: '', evidence: '', note: '' })
  const [sources, setSources] = useState<SourceVoucher[]>([])
  const [info, setInfo] = useState('')
  const { busy, error, run, setError } = useAction()
  const [, markSaved] = useDraftGuard(form)
  const load = useCallback(() => run(async () => {
    setHolders(await get<Holder[]>(`/equity/shareholders?asOf=${today()}`))
    await fetchMoves(() => get<Move[]>(`/equity/movements?from=${f.from}&to=${f.to}`))
  }), [run, fetchMoves, f.from, f.to])
  useEffect(() => { load() }, [load])
  useEffect(() => { if (form.way === 'voucher') void run(async () => setSources(await get<SourceVoucher[]>(`/equity/movements/sources?kind=${form.kind}`))) }, [run, form.way, form.kind, rows])
  // Chuyển nợ thành vốn: tài khoản đối ứng theo dõi công nợ thì chọn đúng khoản đang mở của chủ sở hữu.
  const counter = accounts.find(a => a.id === form.counter), partnerId = holders.find(h => h.id === form.holder)?.partnerId, owes = form.way === 'account' && !!counter?.openItemNature && counter.openItemNature !== 'None' && !!partnerId
  // ERP 25: khoản công nợ tải theo công ty, tài khoản đối ứng, chủ sở hữu, ngày và chiều (góp: khoản phải trả; rút: khoản phải thu). Đổi điều kiện là tải lại;
  // tải lỗi thì báo lỗi kèm Thử lại, không để lại danh sách của ngày trước cho người dùng chọn.
  const debtLoader = useOpenItems<OpenItem>(fetchEquityDebts)
  const debtQuery: OpenQuery | null = owes ? { scope: `equity:${form.kind === 'Contribution' ? 'Credit' : 'Debit'}`, company: session.companyId ?? '', accountId: form.counter, partnerId: partnerId!, asOf: form.date } : null
  const debtsLoad = debtLoader.get(debtQuery), debts = readyItems(debtsLoad)
  const debtKey = JSON.stringify(debtQuery)
  useEffect(() => { const x = JSON.parse(debtKey) as OpenQuery | null; if (x) debtLoader.ensure(x) }, [debtLoader, debtKey])
  const pickWay = (way: Way) => setForm(s => ({ ...s, way, currency: '', rate: '', cash: '', counter: '', settle: '', source: '' }))
  const shown = rows.filter(r => (!f.chip || (f.chip === 'in' ? r.kind === 'Contribution' : r.kind === 'Withdrawal')) && matchesQuery(`${r.partnerCode} ${r.partnerName} ${r.voucherNumber ?? ''} ${r.note ?? ''}`, r.amount, f.q))
  return (
    <>
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok">{info}</div>}
      <div className="panel form-row">
        <label>Chủ sở hữu<select value={form.holder} onChange={e => setForm({ ...form, holder: e.target.value, settle: '' })}><option value="">— chọn —</option>{holders.filter(h => h.isActive).map(h => <option key={h.id} value={h.id}>{h.partnerCode} – {h.partnerName}</option>)}</select></label>
        <label>Loại<select value={form.kind} onChange={e => setForm({ ...form, kind: e.target.value, settle: '' })}><option value="Contribution">Góp vốn</option><option value="Withdrawal">Rút vốn</option></select></label>
        <label>Hình thức<select value={form.way} onChange={e => pickWay(e.target.value as Way)}><option value="cash">Bằng tiền</option><option value="account">Tài sản, chuyển nợ thành vốn</option><option value="voucher">Theo chứng từ đã ghi sổ</option></select></label>
        <label>Ngày<input type="date" value={form.date} disabled={form.way === 'voucher'} onChange={e => setForm({ ...form, date: e.target.value, settle: '' })} /></label>
        {form.way === 'voucher' && <label>Chứng từ<select value={form.source} onChange={e => { const s = sources.find(x => x.voucherId === e.target.value); setForm({ ...form, source: e.target.value, date: s?.postingDate ?? form.date, amount: s ? formatMoney(s.remaining) : '' }) }}><option value="">— chọn —</option>{sources.map(s => <option key={s.voucherId} value={s.voucherId}>{s.number} · {formatDate(s.postingDate)} · {formatMoney(s.remaining)} · {s.description}</option>)}</select></label>}
        {form.way === 'cash' && <label>Loại tiền<CurrencySelect value={form.currency} onChange={currency => setForm({ ...form, currency, rate: '' })} /></label>}
        <label>{form.currency ? `Số ${form.currency}` : form.way === 'account' ? 'Giá trị ghi nhận' : 'Số tiền'}<MoneyInput value={form.amount} onChange={e => setForm({ ...form, amount: e.target.value })} /></label>
        {form.currency && <label>Tỷ giá ghi vốn<QtyInput className="num" size={10} value={form.rate} onChange={e => setForm({ ...form, rate: e.target.value })} /></label>}
        {form.way === 'cash' && <label>Tài khoản tiền<AccountSelect accounts={accounts} value={form.cash} onChange={id => setForm({ ...form, cash: id })} filter={a => a.cashKind === 'Cash' || a.cashKind === 'Bank'} /></label>}
        {form.way === 'account' && <label>Tài khoản đối ứng<AccountSelect accounts={accounts} value={form.counter} onChange={id => setForm({ ...form, counter: id, settle: '' })} filter={a => a.cashKind !== 'Cash' && a.cashKind !== 'Bank'} /></label>}
        {owes && <label>Khoản công nợ<select value={form.settle} disabled={debtsLoad?.status !== 'ready'} onChange={e => setForm({ ...form, settle: e.target.value })}><option value="">— chọn khoản đang mở —</option>{debts.map(d => <option key={d.journalLineId} value={d.journalLineId}>{d.voucherNumber} · {formatDate(d.postingDate)} · còn {formatMoney(d.open)}</option>)}</select>
          <OpenItemState load={debtsLoad} what="khoản công nợ" day={formatDate(form.date)} onRetry={() => debtLoader.retry(debtQuery)} /></label>}
        {form.way !== 'cash' && <label style={{ flex: 1, minWidth: 200 }}>Biên bản định giá, hợp đồng<input value={form.evidence} onChange={e => setForm({ ...form, evidence: e.target.value })} /></label>}
        <label style={{ flex: 1, minWidth: 180 }}>Ghi chú<input value={form.note} onChange={e => setForm({ ...form, note: e.target.value })} /></label>
        <button className="primary" style={{ alignSelf: 'flex-end' }} disabled={busy} onClick={() => run(async () => {
          const amount = parseMoney(form.amount)
          if (!form.holder || !(form.way === 'cash' ? form.cash : form.way === 'account' ? form.counter : form.source) || !amount) { setError(new Error(`Chọn chủ sở hữu, ${form.way === 'cash' ? 'tài khoản tiền' : form.way === 'account' ? 'tài khoản đối ứng' : 'chứng từ'} và nhập số tiền.`)); return }
          if (form.settle && !debtLoader.verified(debtQuery, d => d.journalLineId === form.settle)) { setError(new Error(`Khoản công nợ đã chọn chưa được xác nhận còn mở tại ngày ${formatDate(form.date)} (danh sách đang tải, tải lỗi hoặc điều kiện đã đổi). Chờ tải xong hoặc bấm Thử lại, rồi chọn lại.`)); return }
          const rate = form.currency ? parseRate(form.rate) : null
          if (form.currency && (!rate || rate === '0')) { setError(new Error(`Nhập tỷ giá ghi vốn của ${form.currency}.`)); return }
          const v = await post<{ number: string }>('/equity/movements', { shareholderId: form.holder, kind: form.kind, date: form.date, amount: form.currency ? '0' : amount, currency: form.currency || null, foreignAmount: form.currency ? amount : null, exchangeRate: rate, cashAccountId: form.cash || null,
            counterAccountId: form.counter || null, settleJournalLineId: form.settle || null, sourceVoucherId: form.source || null, evidence: form.evidence || null, note: form.note || null })
          setInfo(form.way === 'voucher' ? `Đã nối chứng từ ${v.number} với chủ sở hữu; không ghi sổ thêm.` : `Đã lập chứng từ ${v.number} (nháp) — duyệt và ghi sổ ở màn Chứng từ; số thực góp chỉ tăng khi chứng từ còn hiệu lực.`); const next = { ...form, amount: '', rate: '', settle: '', source: '', evidence: '', note: '' }; setForm(next); markSaved(next); debtLoader.reset(); await load()
        })}>{form.way === 'voucher' ? 'Nối chứng từ' : 'Lập chứng từ'}</button>
        {form.currency && parseMoney(form.amount) && parseRate(form.rate) && <span className="muted">Ghi vốn: {formatMoney(mulMoney([parseMoney(form.amount)!, parseRate(form.rate)!], 0))} VND{form.kind === 'Withdrawal' && '; tiền xuất theo tỷ giá bình quân gia quyền của tài khoản, phần chênh ghi lãi hoặc lỗ tỷ giá'}.</span>}
      </div>
      <SmartFilter label="Góp / rút vốn" state={f} patch={pf} clear={cf} dateLabel="ngày góp / rút" shown={shown.length} total={rows.length} placeholder="Tìm chủ sở hữu, số chứng từ, số tiền"
        chips={[{ key: 'in', label: 'Góp vốn', count: rows.filter(r => r.kind === 'Contribution').length }, { key: 'out', label: 'Rút vốn', count: rows.filter(r => r.kind === 'Withdrawal').length }]} />
      <div className="scroll"><table className="grid">
        <thead><tr><th>Ngày</th><th>Chủ sở hữu</th><th>Loại</th><th className="num">Số tiền</th><th>Chứng từ</th><th>Ghi chú</th></tr></thead>
        <tbody>{shown.map(r => <tr key={r.id}><td>{formatDate(r.date)}</td><td>{r.partnerCode} – {r.partnerName}</td><td>{r.kind === 'Contribution' ? 'Góp vốn' : 'Rút vốn'}</td><td className="num">{formatMoney(r.amount)}{r.currency && <div className="muted">{formatMoney(r.foreignAmount)} {r.currency} × {formatMoney(r.exchangeRate)}</div>}</td>
          <td>{r.voucherNumber}{r.voucherPending ? ' (chờ ghi sổ)' : ''}</td><td>{[r.counterAccountCode && `Đối ứng ${r.counterAccountCode}`, r.evidence, r.note].filter(Boolean).join(' · ')}</td></tr>)}
          {shown.length === 0 && <tr><td colSpan={6} className="muted">Chưa có lần góp / rút vốn trong khoảng ngày.</td></tr>}</tbody>
      </table></div>
    </>
  )
}

function Dividends() {
  const { accounts } = useCatalog()
  const [rows, setRows] = useState<Div[]>([])
  const [view, setView] = useState<DView | null>(null)
  const [form, setForm] = useState<{ date: string; desc: string; total: string; pit: string } | null>(null)
  const [dec, setDec] = useState<{ date: string } | null>(null)
  const [pay, setPay] = useState<{ line: DLine; cash: string; date: string } | null>(null)
  const [info, setInfo] = useState('')
  const { busy, error, run, setError } = useAction()
  const formDirty = useOpenGuard(form, form ? 'new' : null), payDirty = useOpenGuard(pay && [pay.cash, pay.date], pay?.line.shareholderId ?? null)
  const load = useCallback(() => run(async () => setRows(await get<Div[]>('/equity/dividends'))), [run])
  useEffect(() => { load() }, [load])
  const open = (id: string) => run(async () => setView(await get<DView>(`/equity/dividends/${id}`)))
  const act = (msg: string, fn: () => Promise<unknown>) => run(async () => { await fn(); setInfo(msg); await load(); if (view) setView(await get<DView>(`/equity/dividends/${view.row.id}`)) })
  const v = view?.row
  return (
    <>
      <div className="toolbar"><button className="primary" onClick={() => setForm({ date: today(), desc: '', total: '', pit: '5' })}>Lập phương án chia cổ tức</button></div>
      <FlowStrip steps={[
        { label: 'Phương án chia theo vốn thực góp (nghị quyết)', journal: false, count: `${rows.filter(r => r.status === 'Draft').length} dự thảo` },
        { label: `Duyệt (${notPreparer()})`, journal: false, count: `${rows.filter(r => r.status === 'Approved' && !r.declarationVoucherNumber).length} chờ ghi nhận` },
        { label: 'Ghi nhận phải trả, khấu trừ TNCN (Nhật ký)', journal: true, screen: 'vouchers', count: `${rows.filter(r => r.status === 'Declared').length} đã ghi nhận` },
        { label: 'Chi từng người (bù trừ khoản phải trả)', journal: true, screen: 'cash', count: 'chứng từ chi theo người' },
      ]} />
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok">{info}</div>}
      <div className="scroll"><table className="grid">
        <thead><tr><th>Số</th><th>Ngày nghị quyết</th><th>Căn cứ</th><th className="num">Tổng chia</th><th className="num">Thuế TNCN</th><th className="num">Thực nhận</th><th>Trạng thái</th><th /></tr></thead>
        <tbody>{rows.map(r => <tr key={r.id}><td>{r.number}</td><td>{formatDate(r.resolutionDate)}</td><td>{r.description}</td><td className="num">{formatMoney(r.totalAmount)}</td><td className="num">{formatMoney(r.pitTotal)}</td><td className="num">{formatMoney(r.netTotal)}</td>
          <td>{DSTATUS_VI[r.status]}{r.declarationVoucherNumber ? ` · ${r.declarationVoucherNumber}${r.declarationPending ? ' (chờ ghi sổ)' : ''}` : ''}</td><td><button onClick={() => open(r.id)}>Chi tiết</button></td></tr>)}
          {rows.length === 0 && <tr><td colSpan={8} className="muted">Chưa có phương án chia cổ tức.</td></tr>}</tbody>
      </table></div>

      {form && <Modal title="Phương án chia cổ tức" onClose={() => setForm(null)} busy={busy} dirty={formDirty}
        footer={<><ModalClose disabled={busy} /><button className="primary" disabled={busy} onClick={() => run(async () => {
          const total = parseMoney(form.total), pit = parseRate(form.pit)
          if (!total || pit == null) { setError(new Error('Tổng cổ tức và thuế suất không hợp lệ.')); return }
          await post('/equity/dividends', { resolutionDate: form.date, description: form.desc, totalAmount: total, pitRatePercent: pit }); setForm(null); setInfo('Đã lập phương án (dự thảo): chia theo vốn thực góp đến ngày nghị quyết.'); await load()
        })}>Lập phương án</button></>}>
        <div className="form-row"><label>Ngày nghị quyết<input type="date" value={form.date} onChange={e => setForm({ ...form, date: e.target.value })} /></label>
          <label>Tổng số chia<MoneyInput value={form.total} onChange={e => setForm({ ...form, total: e.target.value })} /></label>
          <label>Thuế TNCN khấu trừ cổ đông cá nhân (%)<QtyInput className="num" size={6} value={form.pit} onChange={e => setForm({ ...form, pit: e.target.value })} /></label></div>
        <label style={{ display: 'block' }}>Căn cứ (số nghị quyết, kỳ lợi nhuận)<input style={{ width: '100%' }} value={form.desc} onChange={e => setForm({ ...form, desc: e.target.value })} /></label>
        <p className="muted">Thuế suất do kế toán khai báo theo quy định hiện hành về thuế thu nhập cá nhân; phần dư làm tròn dồn vào người góp nhiều nhất.</p>
      </Modal>}

      {view && v && <Modal title={`Phương án ${v.number}`} onClose={() => setView(null)} busy={busy}
        footer={<>{v.status === 'Draft' && <><button className="primary" disabled={busy} onClick={() => act('Đã duyệt phương án.', () => post(`/equity/dividends/${v.id}/decide`, { approve: true }))}>Duyệt</button>
          <button disabled={busy} onClick={async () => { const n = await askText('Lý do từ chối:'); if (n?.trim()) act('Đã từ chối.', () => post(`/equity/dividends/${v.id}/decide`, { approve: false, note: n.trim() })) }}>Từ chối</button></>}
          {v.status === 'Approved' && !v.declarationPending && <button className="primary" disabled={busy} onClick={() => setDec({ date: v.resolutionDate })}>Lập chứng từ ghi nhận phải trả</button>}
          {['Draft', 'Approved'].includes(v.status) && !v.declarationVoucherNumber && <button disabled={busy} onClick={async () => { const n = await askText('Lý do hủy:'); if (n?.trim()) act('Đã hủy phương án.', () => post(`/equity/dividends/${v.id}/cancel`, { reason: n.trim() })) }}>Hủy</button>}
          <PrintDividend view={view} /><button onClick={() => setView(null)}>Đóng</button></>}>
        <p>{v.description} · Nghị quyết ngày {formatDate(v.resolutionDate)} · Thuế TNCN {formatMoney(v.pitRatePercent)}% · <b>{DSTATUS_VI[v.status]}</b>{view.decisionNote ? ` · ${view.decisionNote}` : ''}</p>
        <div className="scroll"><table className="grid">
          <thead><tr><th>Chủ sở hữu</th><th className="num">Vốn thực góp</th><th className="num">Tỷ lệ %</th><th className="num">Chia (gộp)</th><th className="num">TNCN</th><th className="num">Thực nhận</th><th>Chi</th></tr></thead>
          <tbody>{view.lines.map(l => <tr key={l.shareholderId}><td>{l.partnerCode} – {l.partnerName}{l.isIndividual ? '' : ' (tổ chức)'}</td><td className="num">{formatMoney(l.capitalBasis)}</td><td className="num">{l.percent == null ? '' : formatMoney(l.percent)}</td>
            <td className="num">{formatMoney(l.gross)}</td><td className="num">{l.pitWithheld === '0' ? '' : formatMoney(l.pitWithheld)}</td><td className="num">{formatMoney(l.net)}</td>
            <td>{l.paid ? 'Đã chi' : l.paymentVoucherNumber ? `${l.paymentVoucherNumber} (chờ ghi sổ)` : v.status === 'Declared' && !v.declarationPending && <button disabled={busy} onClick={() => setPay({ line: l, cash: '', date: today() })}>Lập chứng từ chi</button>}</td></tr>)}</tbody>
          <tfoot><tr><td colSpan={3}><b>Cộng</b></td><td className="num"><b>{formatMoney(v.totalAmount)}</b></td><td className="num"><b>{formatMoney(v.pitTotal)}</b></td><td className="num"><b>{formatMoney(v.netTotal)}</b></td><td /></tr></tfoot>
        </table></div>
      </Modal>}

      {dec && view && <Modal title="Ghi nhận cổ tức phải trả" onClose={() => setDec(null)} busy={busy}
        footer={<><ModalClose disabled={busy} /><button className="primary" disabled={busy} onClick={() => run(async () => {
          const r = await post<{ number: string }>(`/equity/dividends/${view.row.id}/declare`, { date: dec.date }); setDec(null); setInfo(`Đã lập chứng từ ${r.number} (nháp): Nợ LNST chưa phân phối / Có cổ tức phải trả (theo người, gồm cả thuế TNCN sẽ khấu trừ khi chi). Duyệt và ghi sổ ở màn Chứng từ.`); await load(); setView(await get<DView>(`/equity/dividends/${view.row.id}`))
        })}>Lập chứng từ</button></>}>
        <label>Ngày hạch toán<input type="date" value={dec.date} onChange={e => setDec({ date: e.target.value })} /></label>
        <p className="muted">Cần ánh xạ vai trò DIVIDEND_SOURCE, DIVIDEND_PAYABLE (và DIVIDEND_PIT_PAYABLE khi có thuế) ở Thiết lập › Vai trò tài khoản.</p>
      </Modal>}

      {pay && view && <Modal title={`Chi cổ tức — ${pay.line.partnerName}`} onClose={() => setPay(null)} busy={busy} dirty={payDirty}
        footer={<><ModalClose disabled={busy} /><button className="primary" disabled={busy || !pay.cash} onClick={() => run(async () => {
          const r = await post<{ number: string }>(`/equity/dividends/${view.row.id}/pay`, { shareholderId: pay.line.shareholderId, cashAccountId: pay.cash, date: pay.date }); setPay(null); setInfo(`Đã lập chứng từ chi ${r.number} (nháp).`); await load(); setView(await get<DView>(`/equity/dividends/${view.row.id}`))
        })}>Lập chứng từ chi</button></>}>
        <p>Chi <b>{formatMoney(pay.line.net)}</b> (đã trừ thuế TNCN {formatMoney(pay.line.pitWithheld)}).</p>
        <div className="form-row"><label>Tài khoản tiền<AccountSelect accounts={accounts} value={pay.cash} onChange={id => setPay({ ...pay, cash: id })} filter={a => a.cashKind === 'Cash' || a.cashKind === 'Bank'} /></label>
          <label>Ngày chi<input type="date" value={pay.date} onChange={e => setPay({ ...pay, date: e.target.value })} /></label></div>
      </Modal>}
    </>
  )
}

/** Bảng chia cổ tức in kèm nghị quyết: chủ sở hữu, tỷ lệ, số chia, thuế, thực nhận, chữ ký nhận. */
function PrintDividend({ view }: { view: DView }) {
  const [on, setOn] = useState(false)
  const v = view.row
  return <>
    <button onClick={() => setOn(true)}>In bảng chia</button>
    {on && <PrintJob onDone={() => setOn(false)}>
      <div><b><PrintCompany /></b></div>
      <h1>BẢNG CHIA CỔ TỨC, LỢI NHUẬN</h1>
      <div className="center">Số: <b>{v.number}</b> · Theo nghị quyết ngày {formatDate(v.resolutionDate)} · {v.description}</div>
      <table><thead><tr><th>STT</th><th>Chủ sở hữu</th><th>Vốn thực góp</th><th>Tỷ lệ %</th><th>Số chia</th><th>Thuế TNCN</th><th>Thực nhận</th><th>Ký nhận</th></tr></thead>
        <tbody>{view.lines.map((l, i) => <tr key={l.shareholderId}><td className="center">{i + 1}</td><td>{l.partnerName}</td><td className="num">{formatMoney(l.capitalBasis)}</td><td className="num">{l.percent == null ? '' : formatMoney(l.percent)}</td><td className="num">{formatMoney(l.gross)}</td><td className="num">{formatMoney(l.pitWithheld)}</td><td className="num">{formatMoney(l.net)}</td><td /></tr>)}</tbody>
        <tfoot><tr><td colSpan={4}><b>Cộng</b></td><td className="num"><b>{formatMoney(v.totalAmount)}</b></td><td className="num"><b>{formatMoney(v.pitTotal)}</b></td><td className="num"><b>{formatMoney(v.netTotal)}</b></td><td /></tr></tfoot></table>
      <div className="signs"><div><b>Người lập</b><br /><i>(Ký, họ tên)</i></div><div><b>Kế toán trưởng</b><br /><i>(Ký, họ tên)</i></div><div><b>Giám đốc</b><br /><i>(Ký, họ tên, đóng dấu)</i></div></div>
      <div className="foot">Mẫu in nội bộ {PRODUCT_NAME}, chưa đối chiếu mẫu theo chế độ kế toán. In lúc <PrintedAt />.</div>
    </PrintJob>}
  </>
}
