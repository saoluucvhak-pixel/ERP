import { useCallback, useEffect, useState } from 'react'
import { get, post, put, type Period } from './api'
import { askForm, askText } from './ask'
import { AccountSelect, DoneMsg, ErrorBox, ExportButton, ShowHint } from './common'
import { CostCenterSelect } from './CostCenterSelect'
import { useCostCenters } from './costcenters'
import { type Info, voucherLink } from './done'
import { useFresh } from './fresh'
import { useAction, useCatalog } from './hooks'
import { formatDate, formatMoney, formatMonth, monthStart, parseMoney, parseRate, today } from './money'
import { intentTab } from './opentarget'
import { askDeclare } from './taxdeclare'
import { rateAt, RESOURCE_BASIS, resourceBlocked, type FeeListing, type ResourceMonth, type ResourceRow, type ResourceSource, type ResourceYear } from './taxbudget'

const num = (v: string | null) => (v == null ? '' : formatMoney(v))
const ROW_COLUMNS = [{ header: 'Mã' }, { header: 'Nguồn', width: 30 }, { header: 'Loại tài nguyên', width: 20 }, { header: 'Giấy phép' }, { header: 'ĐVT' }, { header: 'SL khai thác', numeric: true }, { header: 'SL thương phẩm', numeric: true }, { header: 'SL tính thuế', numeric: true },
  { header: 'Giá tính thuế', numeric: true }, { header: 'Thuế suất %', numeric: true }, { header: 'Thuế phát sinh', numeric: true }, { header: 'Miễn, giảm', numeric: true }, { header: 'Thuế phải nộp', numeric: true }, { header: 'Ghi chú', width: 30 }]
const rowCells = (r: ResourceRow) => [r.code, r.name, r.kind, r.licenseNo ?? '', r.unit, r.extracted, r.commercial, r.taxable, r.unitPrice, r.taxPercent, r.grossTax, r.relief, r.tax, r.problem ?? r.note ?? '']

/** Thuế tài nguyên (sản lượng khai thác, giá tính thuế và thuế suất do đơn vị khai theo quyết định của UBND tỉnh) và phí thu hộ trên hóa đơn bán. */
export function ResourceTaxView() {
  const [tab, setTab] = useState(() => intentTab(['sources', 'month', 'year', 'fees'], 'month'))
  const tabs = { sources: 'Nguồn khai thác, biểu giá', month: 'Sản lượng, tờ khai tháng (01/TAIN)', year: 'Quyết toán năm (02/TAIN)', fees: 'Phí thu hộ' } as const
  return <>
    <div className="toolbar"><h2>Thuế tài nguyên, phí thu hộ</h2>
      {(Object.keys(tabs) as (keyof typeof tabs)[]).map(k => <button key={k} className={tab === k ? 'primary' : ''} onClick={() => setTab(k)}>{tabs[k]}</button>)}</div>
    {tab === 'sources' && <Sources />}
    {tab === 'month' && <Month />}
    {tab === 'year' && <Year />}
    {tab === 'fees' && <Fees />}
  </>
}

const blankSource = { code: '', name: '', kind: '', unit: 'm3', basis: 'Extracted' as 'Extracted' | 'Commercial', expenseAccountId: '', taxCode: '', licenseNo: '', costCenterId: '' }

function Sources() {
  const { postable } = useCatalog()
  const centers = useCostCenters()
  const [list, setList] = useState<ResourceSource[]>([])
  const [f, setF] = useState(blankSource)
  const [editing, setEditing] = useState<ResourceSource | null>(null)
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => setList(await get<ResourceSource[]>('/resource-tax/sources'))), [run])
  useEffect(() => { load() }, [load])
  const act = (fn: () => Promise<unknown>, msg: string) => run(async () => { await fn(); setInfo(msg); await load() }, { exclusive: true })
  const body = (x: typeof f, isActive = true) => ({ code: x.code.trim(), name: x.name.trim(), kind: x.kind.trim(), unit: x.unit.trim(), basis: x.basis, expenseAccountId: x.expenseAccountId, taxCode: x.taxCode.trim() || null, licenseNo: x.licenseNo.trim() || null, costCenterId: x.costCenterId || null, isActive })
  const ready = f.code.trim() && f.name.trim() && f.kind.trim() && f.unit.trim() && f.expenseAccountId
  const save = () => act(async () => {
    if (editing) await put(`/resource-tax/sources/${editing.id}`, { source: body(f, editing.isActive), rowVersion: editing.rowVersion }); else await post('/resource-tax/sources', { source: body(f) })
    setF(blankSource); setEditing(null)
  }, editing ? 'Đã lưu nguồn khai thác.' : 'Đã thêm nguồn khai thác. Khai biểu giá trước khi nhập sản lượng.')
  const edit = (s: ResourceSource) => { setEditing(s); setF({ code: s.code, name: s.name, kind: s.kind, unit: s.unit, basis: s.basis, expenseAccountId: s.expenseAccountId, taxCode: s.taxCode ?? '', licenseNo: s.licenseNo ?? '', costCenterId: s.costCenterId ?? '' }) }
  const addRate = async (s: ResourceSource) => {
    const a = await askForm({ title: `Biểu giá, thuế suất của ${s.code}`, note: 'Giá tính thuế đơn vị và thuế suất theo quyết định của UBND tỉnh, áp dụng từ ngày hiệu lực đến khi có biểu mới.', ok: 'Lưu biểu giá', fields: [
      { key: 'from', label: 'Hiệu lực từ ngày', type: 'date' }, { key: 'price', label: `Đơn giá tính thuế (đồng/${s.unit})`, type: 'money', check: v => (parseMoney(v) === null ? 'Số tiền không hợp lệ.' : null) },
      { key: 'rate', label: 'Thuế suất (%)', type: 'quantity', check: v => (parseRate(v) === null ? 'Tỷ lệ không hợp lệ.' : null) }, { key: 'basis', label: 'Căn cứ (số quyết định, ngày)' }] })
    if (a) void act(() => post('/resource-tax/rates', { sourceId: s.id, effectiveFrom: a.from, unitPrice: parseMoney(a.price), taxPercent: parseRate(a.rate), legalBasis: a.basis }), `Đã khai biểu giá cho ${s.code}.`)
  }
  return <>
    <ErrorBox error={error} />
    {info && !error && <div className="msg ok">{info}</div>}
    <section className="panel">
      <p className="muted">Mỗi nguồn khai thác (nước mặt, nước dưới đất…) khai tài khoản chi phí nhận thuế tài nguyên và cách tính sản lượng chịu thuế. Biểu giá và thuế suất không có sẵn: đơn vị khai theo quyết định đang áp dụng. Tài khoản thuế phải nộp lấy từ vai trò RESOURCE_TAX_PAYABLE.</p>
      <div className="scroll"><table className="grid" aria-label="Nguồn khai thác"><thead><tr><th>Mã</th><th>Nguồn</th><th>Loại, giấy phép</th><th>Sản lượng chịu thuế</th><th>TK chi phí</th><th>Biểu giá hiệu lực</th><th /></tr></thead>
        <tbody>{list.map(s => { const r = rateAt(s, today()); return <tr key={s.id}><td>{s.code}</td><td>{s.name}{!s.isActive && <span className="badge">Ngừng dùng</span>}{s.costCenter && <div className="muted">{s.costCenter}</div>}</td>
          <td style={{ whiteSpace: 'normal' }}>{s.kind}{s.licenseNo && <div className="muted">Giấy phép {s.licenseNo}</div>}</td><td>{RESOURCE_BASIS[s.basis]} ({s.unit})</td><td>{s.expenseAccount}</td>
          <td style={{ whiteSpace: 'normal' }}>{r ? `${formatMoney(r.unitPrice)} đ/${s.unit}, ${formatMoney(r.taxPercent)}% từ ${formatDate(r.effectiveFrom)}` : <span className="muted">chưa có, chưa tính được thuế</span>}
            {s.rates.filter(x => !x.voided).map(x => <div key={x.id} className="muted">{formatDate(x.effectiveFrom)}: {formatMoney(x.unitPrice)} đ, {formatMoney(x.taxPercent)}%, {x.legalBasis} <button className="link" disabled={busy} onClick={async () => { const why = await askText('Lý do hủy biểu giá'); if (why) void act(() => post(`/resource-tax/rates/${x.id}/void`, { reason: why }), 'Đã hủy biểu giá.') }}>hủy</button></div>)}</td>
          <td><span style={{ display: 'flex', gap: 4 }}><button disabled={busy} onClick={() => addRate(s)}>Khai biểu giá…</button><button disabled={busy} onClick={() => edit(s)}>Sửa</button>
            <button disabled={busy} onClick={() => act(() => put(`/resource-tax/sources/${s.id}`, { source: body({ ...blankSource, code: s.code, name: s.name, kind: s.kind, unit: s.unit, basis: s.basis, expenseAccountId: s.expenseAccountId, taxCode: s.taxCode ?? '', licenseNo: s.licenseNo ?? '', costCenterId: s.costCenterId ?? '' }, !s.isActive), rowVersion: s.rowVersion }), s.isActive ? `Đã ngừng dùng ${s.code}.` : `Đã dùng lại ${s.code}.`)}>{s.isActive ? 'Ngừng dùng' : 'Dùng lại'}</button></span></td></tr> })}
          {list.length === 0 && !busy && !error && <tr><td colSpan={7} className="muted">Chưa có nguồn khai thác nào.</td></tr>}</tbody></table></div>
      <h3>{editing ? `Sửa ${editing.code}` : 'Thêm nguồn khai thác'}</h3>
      <div className="form-grid">
        <label>Mã nguồn<input value={f.code} maxLength={30} disabled={!!editing} onChange={e => setF({ ...f, code: e.target.value.toUpperCase() })} /></label>
        <label>Tên nguồn<input value={f.name} maxLength={250} onChange={e => setF({ ...f, name: e.target.value })} /></label>
        <label>Loại tài nguyên<input value={f.kind} maxLength={100} placeholder="nước mặt, nước dưới đất…" onChange={e => setF({ ...f, kind: e.target.value })} /></label>
        <label>Đơn vị tính<input value={f.unit} maxLength={20} onChange={e => setF({ ...f, unit: e.target.value })} /></label>
        <label>Sản lượng chịu thuế<select value={f.basis} onChange={e => setF({ ...f, basis: e.target.value as typeof f.basis })}>{Object.entries(RESOURCE_BASIS).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select></label>
        <label>TK chi phí thuế tài nguyên<AccountSelect accounts={postable} value={f.expenseAccountId} onChange={v => setF({ ...f, expenseAccountId: v })} filter={a => a.cashKind === 'None' && a.openItemNature === 'None' && !a.requiresPartner} ariaLabel="TK chi phí thuế tài nguyên" /></label>
        <label>Mã loại tài nguyên trên tờ khai<input value={f.taxCode} maxLength={30} onChange={e => setF({ ...f, taxCode: e.target.value })} /></label>
        <label>Số giấy phép khai thác<input value={f.licenseNo} maxLength={100} onChange={e => setF({ ...f, licenseNo: e.target.value })} /></label>
        <label>Bộ phận<CostCenterSelect centers={centers} value={f.costCenterId} onChange={v => setF({ ...f, costCenterId: v })} /></label>
      </div>
      <div className="toolbar"><button className="primary" disabled={busy || !ready} onClick={save}>{editing ? 'Lưu' : 'Thêm nguồn'}</button>{editing && <button disabled={busy} onClick={() => { setEditing(null); setF(blankSource) }}>Thôi</button>}</div>
    </section>
  </>
}

function Month() {
  const [periods, setPeriods] = useState<Period[]>([])
  const [periodId, setPeriodId] = useState('')
  const { value: m, ready, load } = useFresh<ResourceMonth>(periodId)
  const [info, setInfo] = useState<Info>(null)
  const { busy, error, run } = useAction()
  useEffect(() => { void run(async () => { const list = await get<Period[]>('/periods'); setPeriods(list); const now = today(); setPeriodId(p => p || (list.find(x => x.startDate <= now && now <= x.endDate) ?? list[0])?.id || '') }) }, [run])
  const show = useCallback(() => { if (periodId) void run(() => load(() => get<ResourceMonth>(`/resource-tax/month?periodId=${periodId}`))) }, [periodId, run, load])
  useEffect(() => { show() }, [show])
  const act = (fn: () => Promise<unknown>, msg: Info | ((r: never) => Info)) => run(async () => { const r = await fn(); await load(() => get<ResourceMonth>(`/resource-tax/month?periodId=${periodId}`)); setInfo(typeof msg === 'function' ? msg(r as never) : msg) }, { exclusive: true })
  const enter = async (r: ResourceRow) => {
    const a = await askForm({ title: `Sản lượng ${r.code} ${r.name}`, note: `Đơn vị ${r.unit}. Số thương phẩm chỉ cần khi nguồn tính thuế theo sản lượng thương phẩm. Miễn, giảm ghi số tiền thuế được miễn, giảm kèm căn cứ ở ghi chú.`, ok: 'Lưu sản lượng', fields: [
      { key: 'ex', label: 'Sản lượng khai thác thực tế', type: 'quantity', initial: r.extracted ?? '', check: v => (parseRate(v) === null ? 'Số lượng không hợp lệ.' : null) },
      { key: 'co', label: 'Sản lượng thương phẩm', type: 'quantity', initial: r.commercial ?? '', optional: true, check: v => (parseRate(v) === null ? 'Số lượng không hợp lệ.' : null) },
      { key: 'rel', label: 'Số tiền thuế miễn, giảm', type: 'money', initial: r.relief && r.relief !== '0' ? r.relief : '', optional: true, check: v => (parseMoney(v) === null ? 'Số tiền không hợp lệ.' : null) },
      { key: 'note', label: 'Ghi chú, căn cứ', initial: r.note ?? '', optional: true }] })
    if (a) void act(() => post('/resource-tax/entries', { sourceId: r.sourceId, periodId, extractedQuantity: parseRate(a.ex), commercialQuantity: a.co ? parseRate(a.co) : '0', relief: a.rel ? parseMoney(a.rel) : '0', note: a.note || null, seenEntryId: r.entryId }), `Đã lưu sản lượng ${r.code}.`)
  }
  const period = periods.find(p => p.id === periodId)
  return <>
    <div className="toolbar">
      <label>Tháng<select aria-label="Tháng" value={periodId} onChange={e => setPeriodId(e.target.value)}>{[...periods].sort((a, b) => (a.startDate < b.startDate ? 1 : -1)).map(p => <option key={p.id} value={p.id}>{formatMonth(p.startDate)}{p.status === 'Locked' ? ' (đã khóa)' : ''}</option>)}</select></label>
      <button disabled={busy || !periodId} onClick={show}>Tải lại</button>
      {m && !m.voucherId && <button className="primary" disabled={busy || resourceBlocked(m) || m.tax === '0'} title={resourceBlocked(m) ? 'Còn nguồn thiếu sản lượng hoặc biểu giá.' : undefined}
        onClick={() => act(() => post<{ id: string; number: string }>('/resource-tax/voucher', { periodId, fingerprint: m.fingerprint }), (r: { id: string; number: string }) => ({ text: `Đã lập chứng từ nháp ${r.number}: Nợ chi phí / Có thuế tài nguyên phải nộp. Gửi duyệt, ghi sổ ở Chứng từ kế toán.`, links: [voucherLink(r.id, r.number)] }))}>Lập chứng từ thuế tài nguyên</button>}
      {m && <button disabled={busy || m.tax === '0'} onClick={async () => { const d = await askDeclare(`Ghi nhận tờ khai 01/TAIN ${period ? formatMonth(period.startDate) : ''}`, `Số phải nộp ${formatMoney(m.tax)} đồng đưa vào sổ nghĩa vụ thuế.`); if (d) void act(() => post('/resource-tax/declare', { ...d, periodId }), 'Đã ghi số tờ khai tháng vào sổ nghĩa vụ thuế.') }}>Ghi vào sổ nghĩa vụ thuế…</button>}
      <ExportButton fileName={`Thue_tai_nguyen_${m?.periodStart ?? ''}`} sheet="01-TAIN" title="Bảng tổng hợp số liệu tờ khai thuế tài nguyên tháng (01/TAIN)" subtitle={m ? `Từ ngày ${formatDate(m.periodStart)} đến ngày ${formatDate(m.periodEnd)}` : ''} disabled={!ready || !m}
        columns={ROW_COLUMNS} rows={(m?.rows ?? []).map(rowCells)} totals={m ? [['', 'Cộng', '', '', '', null, null, null, null, null, m.grossTax, m.relief, m.tax, '']] : undefined} />
    </div>
    <ErrorBox error={error} />{!error && <DoneMsg done={info} />}
    {m && <>
      {m.voucherId && <div className="msg ok">Tháng này đã có chứng từ {m.voucherNumber} ({m.voucherStatus}). Muốn sửa sản lượng thì hủy chứng từ nháp hoặc đảo chứng từ đã ghi sổ trước.</div>}
      <div className="scroll"><table className="grid" aria-label="Thuế tài nguyên tháng"><thead><tr><th>Nguồn</th><th className="num">SL khai thác</th><th className="num">SL thương phẩm</th><th className="num">SL tính thuế</th><th className="num">Giá tính thuế</th><th className="num">Thuế suất</th><th className="num">Thuế phát sinh</th><th className="num">Miễn, giảm</th><th className="num">Phải nộp</th><th /></tr></thead>
        <tbody>{m.rows.map(r => <tr key={r.sourceId} className={r.problem ? 'warn' : ''}><td style={{ whiteSpace: 'normal' }}>{r.code} {r.name}<div className="muted">{r.kind}, {r.unit}</div>{r.problem && <div style={{ color: 'var(--danger)' }}>{r.problem}</div>}</td>
          <td className="num">{num(r.extracted)}</td><td className="num">{num(r.commercial)}</td><td className="num">{num(r.taxable)}</td><td className="num">{num(r.unitPrice)}</td><td className="num">{r.taxPercent == null ? '' : `${formatMoney(r.taxPercent)}%`}</td>
          <td className="num">{num(r.grossTax)}</td><td className="num">{num(r.relief)}</td><td className="num">{num(r.tax)}</td>
          <td><span style={{ display: 'flex', gap: 4 }}><button disabled={busy || !!m.voucherId} onClick={() => enter(r)}>{r.entryId ? 'Sửa sản lượng…' : 'Nhập sản lượng…'}</button>
            {r.entryId && <button disabled={busy || !!m.voucherId} onClick={async () => { const why = await askText('Lý do hủy số sản lượng'); if (why) void act(() => post(`/resource-tax/entries/${r.entryId}/void`, { reason: why }), 'Đã hủy số sản lượng.') }}>Hủy…</button>}</span></td></tr>)}
          {m.rows.length === 0 && <tr><td colSpan={10} className="muted">Chưa có nguồn khai thác. Khai ở tab Nguồn khai thác, biểu giá.</td></tr>}
          {m.rows.length > 0 && <tr><td><b>Cộng</b></td><td colSpan={5} /><td className="num"><b>{formatMoney(m.grossTax)}</b></td><td className="num"><b>{formatMoney(m.relief)}</b></td><td className="num"><b>{formatMoney(m.tax)}</b></td><td /></tr>}</tbody></table></div>
      <p className="muted">Theo sổ cái: {m.ledgerTax == null ? 'chưa so được' : formatMoney(m.ledgerTax)}. {m.ledgerNote}</p>
    </>}
  </>
}

function Year() {
  const [year, setYear] = useState(() => Number(today().slice(0, 4)))
  const { value: y, ready, load } = useFresh<ResourceYear>(String(year))
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  const show = useCallback(() => { void run(() => load(() => get<ResourceYear>(`/resource-tax/year?year=${year}`))) }, [year, run, load])
  useEffect(() => { show() }, [show])
  return <>
    <div className="toolbar">
      <label>Năm<select value={year} onChange={e => setYear(Number(e.target.value))}>{[1, 0, -1, -2, -3].map(d => Number(today().slice(0, 4)) + d).map(v => <option key={v}>{v}</option>)}</select></label>
      {y && <button disabled={busy || y.difference === '0'} onClick={async () => { const d = await askDeclare(`Ghi nhận quyết toán 02/TAIN năm ${year}`, `Số chênh lệch so với các tháng đã khai ${formatMoney(y.difference)} đồng đưa vào sổ nghĩa vụ thuế.`); if (d) void run(async () => { await post('/resource-tax/declare', { ...d, year }); setInfo('Đã ghi số quyết toán vào sổ nghĩa vụ thuế.') }, { exclusive: true }) }}>Ghi vào sổ nghĩa vụ thuế…</button>}
      <ExportButton fileName={`Quyet_toan_thue_tai_nguyen_${year}`} sheet="02-TAIN" title={`Bảng tổng hợp số liệu quyết toán thuế tài nguyên năm ${year} (02/TAIN)`} disabled={!ready || !y}
        columns={ROW_COLUMNS} rows={(y?.rows ?? []).map(rowCells)} totals={y ? [['', 'Cộng', '', '', '', null, null, null, null, null, y.grossTax, y.relief, y.tax, '']] : undefined} />
    </div>
    <ErrorBox error={error} />{info && !error && <div className="msg ok">{info}</div>}
    {y && <>
      <div className="scroll"><table className="grid" aria-label="Quyết toán thuế tài nguyên"><thead><tr><th>Nguồn</th><th className="num">SL khai thác</th><th className="num">SL tính thuế</th><th className="num">Thuế phát sinh</th><th className="num">Miễn, giảm</th><th className="num">Phải nộp</th></tr></thead>
        <tbody>{y.rows.map(r => <tr key={r.sourceId} className={r.problem ? 'warn' : ''}><td>{r.code} {r.name}{r.problem && <div style={{ color: 'var(--danger)' }}>{r.problem}</div>}</td><td className="num">{num(r.extracted)}</td><td className="num">{num(r.taxable)}</td><td className="num">{num(r.grossTax)}</td><td className="num">{num(r.relief)}</td><td className="num">{num(r.tax)}</td></tr>)}</tbody></table></div>
      <table className="grid" style={{ maxWidth: 560 }}><tbody>
        <tr><td>Thuế phải nộp cả năm</td><td className="num">{formatMoney(y.tax)}</td></tr><tr><td>Đã khai các tháng</td><td className="num">{formatMoney(y.declaredMonthly)}</td></tr>
        <tr><td><b>Chênh lệch phải khai quyết toán</b></td><td className="num"><b>{formatMoney(y.difference)}</b></td></tr><tr><td>Theo sổ cái</td><td className="num">{num(y.ledgerTax)}</td></tr></tbody></table>
      <p className="muted">{y.ledgerNote}</p>
    </>}
  </>
}

function Fees() {
  const [from, setFrom] = useState(monthStart())
  const [to, setTo] = useState(today())
  const { value: f, ready, load } = useFresh<FeeListing>(`${from}|${to}`)
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  const show = () => void run(() => load(() => get<FeeListing>(`/resource-tax/fees?${new URLSearchParams({ from, to })}`)))
  return <>
    <p className="muted">Phí thu hộ (phí bảo vệ môi trường đối với nước thải, tiền dịch vụ môi trường rừng…) là dòng hóa đơn bán của mặt hàng khai là phí thu hộ: không vào doanh thu, không chịu thuế GTGT, ghi Có tài khoản phải trả thu hộ. Bảng này cộng các dòng đó trên hóa đơn đã ghi sổ.</p>
    <div className="toolbar">
      <label>Từ ngày<input type="date" value={from} onChange={e => setFrom(e.target.value)} /></label>
      <label>Đến ngày<input type="date" value={to} onChange={e => setTo(e.target.value)} /></label>
      <button className="primary" disabled={busy} onClick={show}>Xem</button>
      {f && <button disabled={busy || f.total === '0'} onClick={async () => { const d = await askDeclare('Ghi nhận tờ khai phí thu hộ', `Số phí thu hộ ${formatMoney(f.total)} đồng đưa vào sổ nghĩa vụ thuế.`); if (d) void run(async () => { await post('/resource-tax/fees/declare', { ...d, from, to }); setInfo('Đã ghi số phí thu hộ vào sổ nghĩa vụ thuế.') }, { exclusive: true }) }}>Ghi vào sổ nghĩa vụ thuế…</button>}
      <ExportButton fileName={`Phi_thu_ho_${from}_${to}`} sheet="Phí thu hộ" title="Bảng kê phí thu hộ trên hóa đơn bán" subtitle={`Từ ngày ${formatDate(from)} đến ngày ${formatDate(to)}`} disabled={!ready || !f}
        columns={[{ header: 'Tài khoản', width: 30 }, { header: 'Khoản phí', width: 30 }, { header: 'Số lượng', numeric: true }, { header: 'Số tiền', numeric: true }, { header: 'Số hóa đơn', numeric: true }]}
        rows={(f?.rows ?? []).map(r => [`${r.accountCode} ${r.accountName}`, r.item, r.quantity, r.amount, String(r.invoices)])} totals={f ? [['Cộng', '', null, f.total, null]] : undefined} />
    </div>
    <ErrorBox error={error} />{info && !error && <div className="msg ok">{info}</div>}
    {!error && <ShowHint shown={f} />}
    {f && <>
      <table className="grid" aria-label="Phí thu hộ"><thead><tr><th>Tài khoản</th><th>Khoản phí</th><th className="num">Số lượng</th><th className="num">Số tiền</th><th className="num">Số hóa đơn</th></tr></thead>
        <tbody>{f.rows.map((r, i) => <tr key={i}><td>{r.accountCode} {r.accountName}</td><td>{r.item}</td><td className="num">{formatMoney(r.quantity)}</td><td className="num">{formatMoney(r.amount)}</td><td className="num">{r.invoices}</td></tr>)}
          {f.rows.length === 0 && <tr><td colSpan={5} className="muted">Không có phí thu hộ trên hóa đơn đã ghi sổ trong khoảng này.</td></tr>}</tbody></table>
      <p className="muted">Cộng {formatMoney(f.total)}; theo sổ cái {num(f.ledgerAmount)}. {f.ledgerNote}</p>
    </>}
  </>
}
