import { useCallback, useEffect, useState } from 'react'
import { get, post } from './api'
import { askText } from './ask'
import { AccountSelect, DoneMsg, ErrorBox, ExportButton, PartnerSelect, ShowHint } from './common'
import { CostCenterSelect } from './CostCenterSelect'
import { useCostCenters } from './costcenters'
import { type Info, voucherLink } from './done'
import { everyInvoice } from './everytrade'
import { useFresh } from './fresh'
import { useAction, useCatalog } from './hooks'
import { formatDate, formatMoney, monthStart, parseRate, today } from './money'
import { MoneyInput } from './MoneyInput'
import { intentTab } from './opentarget'
import { QtyInput } from './QtyInput'
import { askDeclare } from './taxdeclare'
import { WITHHOLDING_METHOD, withholdingInput, type InvestmentPit, type WithholdingDraft, type WithholdingListing, type WithholdingPreview, type WithholdingTerm } from './taxbudget'

interface Inv { id: string; number: string; invoiceSeries: string; invoiceNo: string; status: string; partnerId: string }

/** Thuế nhà thầu nước ngoài (NET hoặc GROSS, tỷ lệ theo hợp đồng do kế toán nhập) và thuế TNCN khấu trừ từ cổ tức trả cá nhân. */
export function WithholdingTaxView() {
  const [tab, setTab] = useState(() => intentTab(['terms', 'make', 'listing', 'pit'], 'make'))
  const tabs = { terms: 'Điều khoản hợp đồng', make: 'Lập chứng từ thuế nhà thầu', listing: 'Bảng kê 01/NTNN', pit: 'TNCN đầu tư vốn (06/TNCN)' } as const
  return <>
    <div className="toolbar"><h2>Thuế nhà thầu, đầu tư vốn</h2>
      {(Object.keys(tabs) as (keyof typeof tabs)[]).map(k => <button key={k} className={tab === k ? 'primary' : ''} onClick={() => setTab(k)}>{tabs[k]}</button>)}</div>
    {tab === 'terms' && <Terms />}
    {tab === 'make' && <Make />}
    {tab === 'listing' && <Listing />}
    {tab === 'pit' && <Pit />}
  </>
}

const blankTerm = { partnerId: '', contractNo: '', contractDate: '', description: '', method: 'Net' as 'Net' | 'Gross', vatPercent: '', citPercent: '', expenseAccountId: '', legalBasis: '', vatDeductible: true, costCenterId: '' }

function useTerms() {
  const [terms, setTerms] = useState<WithholdingTerm[]>([])
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => setTerms(await get<WithholdingTerm[]>('/withholding-tax/terms'))), [run])
  useEffect(() => { load() }, [load])
  return { terms, busy, error, run, load }
}

function Terms() {
  const { partners, postable } = useCatalog()
  const centers = useCostCenters()
  const { terms, busy, error, run, load } = useTerms()
  const [f, setF] = useState(blankTerm)
  const [info, setInfo] = useState('')
  const vat = parseRate(f.vatPercent), cit = parseRate(f.citPercent)
  const ready = f.partnerId && f.contractNo.trim() && f.description.trim() && vat !== null && cit !== null && f.expenseAccountId && f.legalBasis.trim()
  const save = () => run(async () => {
    await post('/withholding-tax/terms', { partnerId: f.partnerId, contractNo: f.contractNo.trim(), contractDate: f.contractDate || null, description: f.description.trim(), method: f.method, vatPercent: vat, citPercent: cit, expenseAccountId: f.expenseAccountId, legalBasis: f.legalBasis.trim(), vatDeductible: f.vatDeductible, costCenterId: f.costCenterId || null })
    setF(blankTerm); setInfo('Đã khai điều khoản thuế nhà thầu.'); await load()
  }, { exclusive: true })
  return <>
    <ErrorBox error={error} />{info && !error && <div className="msg ok">{info}</div>}
    <section className="panel">
      <p className="muted">Mỗi hợp đồng với nhà thầu nước ngoài (dịch vụ, bản quyền, phần mềm) khai một điều khoản: phương pháp nộp thuế và tỷ lệ % GTGT, % TNDN trên doanh thu tính thuế theo hợp đồng và quy định đang áp dụng. Phần mềm không có tỷ lệ mặc định. Tài khoản thuế phải nộp lấy từ vai trò FCT_VAT_PAYABLE, FCT_CIT_PAYABLE; thuế GTGT nộp thay được khấu trừ ghi vào vai trò VAT_INPUT.</p>
      <div className="scroll"><table className="grid" aria-label="Điều khoản thuế nhà thầu"><thead><tr><th>Nhà thầu</th><th>Hợp đồng</th><th>Phương pháp</th><th className="num">% GTGT</th><th className="num">% TNDN</th><th>TK chi phí</th><th>Căn cứ</th><th /></tr></thead>
        <tbody>{terms.map(t => <tr key={t.id} className={t.voided ? 'muted' : ''}><td>{t.partner}</td><td style={{ whiteSpace: 'normal' }}>{t.contractNo}{t.contractDate && ` ngày ${formatDate(t.contractDate)}`}<div className="muted">{t.description}</div></td>
          <td>{WITHHOLDING_METHOD[t.method]}{!t.vatDeductible && <div className="muted">GTGT nộp thay không khấu trừ</div>}</td><td className="num">{formatMoney(t.vatPercent)}</td><td className="num">{formatMoney(t.citPercent)}</td><td>{t.expenseAccount}{t.costCenter && <div className="muted">{t.costCenter}</div>}</td>
          <td style={{ whiteSpace: 'normal' }}>{t.legalBasis}{t.voided && <div>Đã hủy: {t.voidReason}</div>}</td>
          <td>{!t.voided && <button disabled={busy} onClick={async () => { const why = await askText('Lý do hủy điều khoản'); if (why) void run(async () => { await post(`/withholding-tax/terms/${t.id}/void`, { reason: why }); await load() }, { exclusive: true }) }}>Hủy…</button>}</td></tr>)}
          {terms.length === 0 && !busy && !error && <tr><td colSpan={8} className="muted">Chưa có điều khoản nào.</td></tr>}</tbody></table></div>
      <h3>Khai điều khoản mới</h3>
      <div className="form-grid">
        <label>Nhà thầu<PartnerSelect partners={partners} value={f.partnerId} onChange={v => setF({ ...f, partnerId: v })} ariaLabel="Nhà thầu" /></label>
        <label>Số hợp đồng<input value={f.contractNo} maxLength={100} onChange={e => setF({ ...f, contractNo: e.target.value })} /></label>
        <label>Ngày hợp đồng<input type="date" value={f.contractDate} onChange={e => setF({ ...f, contractDate: e.target.value })} /></label>
        <label>Nội dung công việc<input value={f.description} maxLength={500} onChange={e => setF({ ...f, description: e.target.value })} /></label>
        <label>Phương pháp<select value={f.method} onChange={e => setF({ ...f, method: e.target.value as typeof f.method })}>{Object.entries(WITHHOLDING_METHOD).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select></label>
        <label>Tỷ lệ GTGT trên doanh thu tính thuế (%)<QtyInput value={f.vatPercent} onChange={e => setF({ ...f, vatPercent: e.target.value })} /></label>
        <label>Tỷ lệ TNDN trên doanh thu tính thuế (%)<QtyInput value={f.citPercent} onChange={e => setF({ ...f, citPercent: e.target.value })} /></label>
        <label>TK chi phí<AccountSelect accounts={postable} value={f.expenseAccountId} onChange={v => setF({ ...f, expenseAccountId: v })} filter={a => a.cashKind === 'None' && a.openItemNature === 'None' && !a.requiresPartner} ariaLabel="TK chi phí thuế nhà thầu" /></label>
        <label>Bộ phận<CostCenterSelect centers={centers} value={f.costCenterId} onChange={v => setF({ ...f, costCenterId: v })} /></label>
        <label>Căn cứ của tỷ lệ<input value={f.legalBasis} maxLength={500} onChange={e => setF({ ...f, legalBasis: e.target.value })} /></label>
        <label><input type="checkbox" checked={f.vatDeductible} onChange={e => setF({ ...f, vatDeductible: e.target.checked })} /> Thuế GTGT nộp thay được khấu trừ đầu vào</label>
      </div>
      <button className="primary" disabled={busy || !ready} onClick={save}>Lưu điều khoản</button>
    </section>
  </>
}

function Make() {
  const { terms, busy: loading, error: loadError } = useTerms()
  const [d, setD] = useState<WithholdingDraft>({ termId: '', taxDate: today(), amount: '', currency: '', foreignAmount: '', exchangeRate: '', description: '' })
  const [invoiceId, setInvoiceId] = useState('')
  const [invoices, setInvoices] = useState<Inv[]>([])
  const [preview, setPreview] = useState<WithholdingPreview | null>(null)
  const [problems, setProblems] = useState<string[]>([])
  const [info, setInfo] = useState<Info>(null)
  const { busy, error, run } = useAction()
  const term = terms.find(t => t.id === d.termId)
  const set = (p: Partial<WithholdingDraft>) => { setD(x => ({ ...x, ...p })); setPreview(null) }
  const pickTerm = (id: string) => { set({ termId: id }); setInvoiceId(''); setInvoices([]); const t = terms.find(x => x.id === id); if (t) void run(async () => setInvoices(await everyInvoice<Inv>({ kind: 'Purchase', partnerId: t.partnerId }))) }
  const input = () => { const r = withholdingInput(d); setProblems(r.errors); return r.input ? { ...r.input, invoiceId: invoiceId || null } : null }
  const view = () => { const i = input(); if (i) void run(async () => setPreview(await post<WithholdingPreview>('/withholding-tax/preview', i))) }
  const make = () => { const i = input(); if (i && preview) void run(async () => { const v = await post<{ id: string; number: string }>('/withholding-tax/vouchers', { input: i, fingerprint: preview.fingerprint }); setPreview(null); setInfo({ text: `Đã lập chứng từ nháp ${v.number}. Gửi duyệt, ghi sổ ở Chứng từ kế toán.`, links: [voucherLink(v.id, v.number)] }) }, { exclusive: true }) }
  const foreign = !!d.currency.trim() && d.currency.trim().toUpperCase() !== 'VND'
  return <>
    <ErrorBox error={loadError ?? error} />{!error && <DoneMsg done={info} />}
    <section className="panel">
      <p className="muted">NET: doanh thu tính thuế được quy đổi ngược (gross-up) từ số trả nhà thầu, thuế là chi phí của công ty. GROSS: thuế khấu trừ từ số trả nhà thầu. Xem trước để kiểm tra từng dòng hạch toán; chứng từ lập ra là nháp, ghi sổ như mọi chứng từ.</p>
      {problems.length > 0 && <div className="msg error" role="alert">{problems.map((p, i) => <div key={i}>{p}</div>)}</div>}
      <div className="form-grid">
        <label>Điều khoản<select aria-label="Điều khoản thuế nhà thầu" value={d.termId} disabled={loading} onChange={e => pickTerm(e.target.value)}><option value="">— chọn —</option>{terms.filter(t => !t.voided).map(t => <option key={t.id} value={t.id}>{t.partner}, {t.contractNo} ({t.method})</option>)}</select></label>
        <label>Ngày phát sinh<input type="date" value={d.taxDate} onChange={e => set({ taxDate: e.target.value })} /></label>
        <label>Hóa đơn mua (nếu có)<select value={invoiceId} disabled={!term} onChange={e => { setInvoiceId(e.target.value); setPreview(null) }}><option value="">— không gắn —</option>{invoices.map(i => <option key={i.id} value={i.id}>{i.number}{i.invoiceNo ? ` (${i.invoiceSeries}/${i.invoiceNo})` : ''}{i.status !== 'Posted' ? ' — chưa ghi sổ' : ''}</option>)}</select></label>
        <label>Loại tiền<input value={d.currency} maxLength={3} placeholder="VND" size={4} onChange={e => set({ currency: e.target.value.toUpperCase() })} /></label>
        {!foreign && <label>Số tiền theo hợp đồng (đồng)<MoneyInput value={d.amount} onChange={e => set({ amount: e.target.value })} /></label>}
        {foreign && <><label>Số tiền nguyên tệ<MoneyInput value={d.foreignAmount} onChange={e => set({ foreignAmount: e.target.value })} /></label><label>Tỷ giá<MoneyInput value={d.exchangeRate} onChange={e => set({ exchangeRate: e.target.value })} /></label></>}
        <label>Diễn giải<input value={d.description} maxLength={500} onChange={e => set({ description: e.target.value })} /></label>
      </div>
      <div className="toolbar"><button className={preview ? '' : 'primary'} disabled={busy || !d.termId} onClick={view}>Xem trước</button>
        <button className="primary" disabled={busy || !preview} onClick={make}>Lập chứng từ nháp</button></div>
      {preview && <>
        <table className="grid" style={{ maxWidth: 640 }} aria-label="Tính thuế nhà thầu"><tbody>
          <tr><td>Giá trị hợp đồng (đồng)</td><td className="num">{formatMoney(preview.contractAmount)}</td></tr>
          <tr><td>Doanh thu tính thuế GTGT</td><td className="num">{formatMoney(preview.vatRevenue)}</td></tr>
          <tr><td>Thuế GTGT ({formatMoney(preview.vatPercent)}%)</td><td className="num">{formatMoney(preview.vatTax)}</td></tr>
          <tr><td>Doanh thu tính thuế TNDN</td><td className="num">{formatMoney(preview.citRevenue)}</td></tr>
          <tr><td>Thuế TNDN ({formatMoney(preview.citPercent)}%)</td><td className="num">{formatMoney(preview.citTax)}</td></tr>
          <tr><td><b>Tổng thuế nhà thầu</b></td><td className="num"><b>{formatMoney(preview.totalTax)}</b></td></tr>
          <tr><td>Số trả nhà thầu</td><td className="num">{formatMoney(preview.payToContractor)}</td></tr>
          {preview.invoiceAmount != null && <tr><td>Giá trị hóa đơn, đã tính thuế trước</td><td className="num">{formatMoney(preview.invoiceAmount)} / {formatMoney(preview.alreadyTaxed ?? '0')}</td></tr>}
        </tbody></table>
        <table className="grid" style={{ maxWidth: 640 }}><thead><tr><th>Tài khoản</th><th>Nợ / Có</th><th className="num">Số tiền</th><th>Diễn giải</th></tr></thead>
          <tbody>{preview.lines.map((l, i) => <tr key={i}><td>{l.accountCode} {l.accountName}</td><td>{l.side === 'Debit' ? 'Nợ' : 'Có'}</td><td className="num">{formatMoney(l.amount)}</td><td>{l.description}</td></tr>)}</tbody></table>
      </>}
    </section>
  </>
}

function Listing() {
  const [from, setFrom] = useState(monthStart())
  const [to, setTo] = useState(today())
  const { value: l, ready, load } = useFresh<WithholdingListing>(`${from}|${to}`)
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  const show = () => void run(() => load(() => get<WithholdingListing>(`/withholding-tax/listing?${new URLSearchParams({ from, to })}`)))
  return <>
    <div className="toolbar">
      <label>Từ ngày<input type="date" value={from} onChange={e => setFrom(e.target.value)} /></label>
      <label>Đến ngày<input type="date" value={to} onChange={e => setTo(e.target.value)} /></label>
      <button className="primary" disabled={busy} onClick={show}>Xem</button>
      {l && <button disabled={busy || l.total === '0'} onClick={async () => { const d = await askDeclare('Ghi nhận tờ khai 01/NTNN', `Thuế nhà thầu ${formatMoney(l.total)} đồng đưa vào sổ nghĩa vụ thuế.`); if (d) void run(async () => { await post('/withholding-tax/declare', { ...d, from, to }); setInfo('Đã ghi số tờ khai thuế nhà thầu vào sổ nghĩa vụ thuế.') }, { exclusive: true }) }}>Ghi vào sổ nghĩa vụ thuế…</button>}
      <ExportButton fileName={`Bang_ke_NTNN_${from}_${to}`} sheet="01-NTNN" title="Bảng kê thuế nhà thầu nước ngoài (phục vụ tờ khai 01/NTNN)" subtitle={`Từ ngày ${formatDate(from)} đến ngày ${formatDate(to)}`} disabled={!ready || !l}
        columns={[{ header: 'Ngày' }, { header: 'Nhà thầu', width: 30 }, { header: 'MST' }, { header: 'Hợp đồng' }, { header: 'Nội dung', width: 30 }, { header: 'Phương pháp' }, { header: 'Loại tiền' }, { header: 'Nguyên tệ', numeric: true }, { header: 'Giá trị hợp đồng', numeric: true },
          { header: 'DT tính GTGT', numeric: true }, { header: '% GTGT', numeric: true }, { header: 'Thuế GTGT', numeric: true }, { header: 'DT tính TNDN', numeric: true }, { header: '% TNDN', numeric: true }, { header: 'Thuế TNDN', numeric: true }, { header: 'Chứng từ' }]}
        rows={(l?.rows ?? []).map(r => [r.postingDate, r.partner, r.partnerTaxCode ?? '', r.contractNo, r.description, r.method, r.currency, r.foreignAmount, r.contractAmount, r.vatRevenue, r.vatPercent, r.vatTax, r.citRevenue, r.citPercent, r.citTax, r.voucherNumber])}
        totals={l ? [['Cộng', '', '', '', '', '', '', null, null, null, null, l.vatTax, null, null, l.citTax, '']] : undefined} />
    </div>
    <ErrorBox error={error} />{info && !error && <div className="msg ok">{info}</div>}
    <ShowHint shown={l || busy || error} />
    {l && <>
      {l.pending.length > 0 && <div className="msg">Còn {l.pending.length} chứng từ thuế nhà thầu chưa ghi sổ nên chưa vào bảng kê: {l.pending.map(p => `${p.voucherNumber} (${p.partner}, ${formatMoney(p.tax)})`).join('; ')}.</div>}
      <div className="scroll"><table className="grid" aria-label="Bảng kê thuế nhà thầu"><thead><tr><th>Ngày</th><th>Nhà thầu</th><th>Hợp đồng</th><th>Phương pháp</th><th className="num">Giá trị hợp đồng</th><th className="num">Thuế GTGT</th><th className="num">Thuế TNDN</th><th>Chứng từ</th></tr></thead>
        <tbody>{l.rows.map(r => <tr key={r.entryId + (r.reversal ? 'r' : '')}><td>{formatDate(r.postingDate)}</td><td>{r.partner}</td><td>{r.contractNo}</td><td>{r.method}</td><td className="num">{formatMoney(r.contractAmount)}</td><td className="num">{formatMoney(r.vatTax)}</td><td className="num">{formatMoney(r.citTax)}</td><td>{r.voucherNumber}{r.reversal && ' (đảo)'}</td></tr>)}
          {l.rows.length === 0 && <tr><td colSpan={8} className="muted">Không có thuế nhà thầu đã ghi sổ trong khoảng này.</td></tr>}
          {l.rows.length > 0 && <tr><td colSpan={5}><b>Cộng</b></td><td className="num"><b>{formatMoney(l.vatTax)}</b></td><td className="num"><b>{formatMoney(l.citTax)}</b></td><td /></tr>}</tbody></table></div>
      <p className="muted">Tổng {formatMoney(l.total)}; theo sổ cái {l.ledgerTax == null ? 'chưa so được' : formatMoney(l.ledgerTax)}. {l.ledgerNote}</p>
    </>}
  </>
}

function Pit() {
  const [from, setFrom] = useState(monthStart())
  const [to, setTo] = useState(today())
  const { value: p, ready, load } = useFresh<InvestmentPit>(`${from}|${to}`)
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  const show = () => void run(() => load(() => get<InvestmentPit>(`/withholding-tax/investment-pit?${new URLSearchParams({ from, to })}`)))
  return <>
    <p className="muted">Thuế TNCN khấu trừ khi chia cổ tức, lợi nhuận cho cá nhân (vai trò DIVIDEND_PIT_PAYABLE ở phần Vốn góp, cổ tức), tổng hợp để khai 06/TNCN.</p>
    <div className="toolbar">
      <label>Từ ngày<input type="date" value={from} onChange={e => setFrom(e.target.value)} /></label>
      <label>Đến ngày<input type="date" value={to} onChange={e => setTo(e.target.value)} /></label>
      <button className="primary" disabled={busy} onClick={show}>Xem</button>
      {p && <button disabled={busy || p.tax === '0'} onClick={async () => { const d = await askDeclare('Ghi nhận tờ khai 06/TNCN', `Thuế TNCN từ đầu tư vốn ${formatMoney(p.tax)} đồng đưa vào sổ nghĩa vụ thuế.`); if (d) void run(async () => { await post('/withholding-tax/investment-pit/declare', { ...d, from, to }); setInfo('Đã ghi số tờ khai 06/TNCN vào sổ nghĩa vụ thuế.') }, { exclusive: true }) }}>Ghi vào sổ nghĩa vụ thuế…</button>}
      <ExportButton fileName={`TNCN_dau_tu_von_${from}_${to}`} sheet="06-TNCN" title="Bảng kê thuế TNCN khấu trừ từ đầu tư vốn (phục vụ tờ khai 06/TNCN)" subtitle={`Từ ngày ${formatDate(from)} đến ngày ${formatDate(to)}`} disabled={!ready || !p} sensitive
        columns={[{ header: 'Ngày' }, { header: 'Cá nhân', width: 30 }, { header: 'MST' }, { header: 'Nghị quyết chia', width: 30 }, { header: 'Thu nhập', numeric: true }, { header: 'Thuế khấu trừ', numeric: true }, { header: 'Chứng từ' }]}
        rows={(p?.rows ?? []).map(r => [r.postingDate, r.partner, r.taxCode ?? '', r.resolution, r.income, r.tax, r.voucherNumber])} totals={p ? [['Cộng', `${p.people} người`, '', '', p.income, p.tax, '']] : undefined} />
    </div>
    <ErrorBox error={error} />{info && !error && <div className="msg ok">{info}</div>}
    <ShowHint shown={p || busy || error} />
    {p && <>
      <div className="scroll"><table className="grid" aria-label="TNCN đầu tư vốn"><thead><tr><th>Ngày</th><th>Cá nhân</th><th>MST</th><th>Nghị quyết chia</th><th className="num">Thu nhập</th><th className="num">Thuế khấu trừ</th><th>Chứng từ</th></tr></thead>
        <tbody>{p.rows.map((r, i) => <tr key={i}><td>{formatDate(r.postingDate)}</td><td>{r.partner}</td><td>{r.taxCode}</td><td>{r.resolution}</td><td className="num">{formatMoney(r.income)}</td><td className="num">{formatMoney(r.tax)}</td><td>{r.voucherNumber}{r.reversal && ' (đảo)'}</td></tr>)}
          {p.rows.length === 0 && <tr><td colSpan={7} className="muted">Không có thuế TNCN từ đầu tư vốn trong khoảng này.</td></tr>}</tbody></table></div>
      <p className="muted">{p.people} người, thu nhập {formatMoney(p.income)}, thuế {formatMoney(p.tax)}; theo sổ cái {p.ledgerTax == null ? 'chưa so được' : formatMoney(p.ledgerTax)}. {p.ledgerNote}</p>
    </>}
  </>
}
