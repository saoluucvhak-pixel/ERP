import { useCallback, useEffect, useState } from 'react'
import { get, post, put, type Period } from './api'
import { askText } from './ask'
import { AccountSelect, ErrorBox, ExportButton, ShowHint } from './common'
import { CostCenterSelect } from './CostCenterSelect'
import { useCostCenters } from './costcenters'
import { useAction, useCatalog } from './hooks'
import { useFresh } from './fresh'
import { formatDate, formatDateTime, formatMoney, monthStart, today } from './money'
import { MoneyInput } from './MoneyInput'
import { hasPermission } from './perms'
import { approvedOf, BUDGET_CONTROL, BUDGET_STATUS, budgetDraftOf, budgetLinesBody, budgetSteps, currentYear, emptyBudgetLine, fiscalYearsOf, PNL_SECTION,
  type Budget, type BudgetComparison, type BudgetControl, type BudgetDraftLine, type FiscalYearChoice, type Pnl } from './taxbudget'
import { intentTab } from './opentarget'

const money = (v: string | null | undefined) => (v == null ? '' : formatMoney(v))

/** Báo cáo kết quả (doanh thu, chi phí, lãi lỗ) theo bộ phận. Nhóm doanh thu, chi phí theo nhóm khai trên bước kết chuyển; bộ phận cấp trên gồm cả cấp dưới theo cơ cấu lúc phát sinh, hoặc theo cơ cấu hiện tại khi chọn. */
export function CostCenterPnlView() {
  const centers = useCostCenters()
  const [from, setFrom] = useState(monthStart())
  const [to, setTo] = useState(today())
  const [center, setCenter] = useState('')
  const [basis, setBasis] = useState<'history' | 'current'>('history')
  const [open, setOpen] = useState<string | null>(null)
  const { value, ready, load } = useFresh<Pnl>(`${from}|${to}|${center}|${basis}`)
  const { busy, error, run } = useAction()
  const show = () => { const q = new URLSearchParams({ from, to }); if (center) q.set('costCenterId', center); if (basis === 'current') q.set('basis', 'current'); void run(() => load(() => get<Pnl>(`/cost-centers/pnl?${q}`))) }
  const rows = value?.rows ?? []
  const key = (id: string | null) => id ?? 'none'
  return <>
    <div className="toolbar"><h2>Kết quả theo bộ phận</h2>
      <label>Từ ngày<input type="date" value={from} onChange={e => setFrom(e.target.value)} /></label>
      <label>Đến ngày<input type="date" value={to} onChange={e => setTo(e.target.value)} /></label>
      <label>Bộ phận<CostCenterSelect centers={centers} value={center} onChange={setCenter} ariaLabel="Lọc bộ phận" empty="Tất cả" /></label>
      <label>Cơ cấu<select aria-label="Cơ cấu bộ phận" value={basis} onChange={e => setBasis(e.target.value as 'history' | 'current')}><option value="history">Lúc phát sinh</option><option value="current">Hiện tại</option></select></label>
      <button className="primary" disabled={busy} onClick={show}>Xem</button>
      <ExportButton fileName={`Ket_qua_bo_phan_${from}_${to}`} sheet="Kết quả bộ phận" title="Kết quả hoạt động theo bộ phận" subtitle={`Từ ngày ${formatDate(from)} đến ngày ${formatDate(to)} · cơ cấu bộ phận ${basis === 'current' ? 'hiện tại' : 'lúc phát sinh'}`} disabled={!ready} warnings={value?.notes}
        columns={[{ header: 'Mã' }, { header: 'Bộ phận', width: 36 }, { header: 'Doanh thu', numeric: true }, { header: 'Chi phí', numeric: true }, { header: 'Lãi, lỗ', numeric: true }, { header: 'Chi phí SX đang tập hợp', numeric: true }, { header: 'Chưa phân loại', numeric: true }]}
        rows={rows.map(r => [r.code, `${'  '.repeat(r.level)}${r.name}`, r.revenue, r.expense, r.profit, r.productionCost, r.unclassified ?? '0'])}
        totals={value ? [['', 'Cộng', value.revenue, value.expense, value.profit, '', value.unclassified ?? '0']] : undefined} />
    </div>
    <ErrorBox error={error} />
    <ShowHint shown={value || busy || error} />
    {value && <>
      {value.notes.map((n, i) => <div key={i} className="msg">{n}</div>)}
      <div className="scroll"><table className="grid" aria-label="Kết quả theo bộ phận">
        <thead><tr><th>Mã</th><th>Bộ phận</th><th className="num">Doanh thu</th><th className="num">Chi phí</th><th className="num">Lãi, lỗ</th><th className="num" title="Chi phí sản xuất đang tập hợp, chưa kết chuyển vào giá vốn">Chi phí SX đang tập hợp</th><th className="num" title="Tài khoản kết quả chưa khai nhóm doanh thu hay chi phí, chưa vào lãi lỗ">Chưa phân loại</th><th /></tr></thead>
        <tbody>{rows.map(r => <tr key={key(r.id)}><td>{'· '.repeat(r.level)}{r.code}</td><td>{r.name}</td><td className="num">{formatMoney(r.revenue)}</td><td className="num">{formatMoney(r.expense)}</td>
          <td className="num" style={r.profit.startsWith('-') ? { color: 'var(--danger)' } : undefined}>{formatMoney(r.profit)}</td><td className="num">{formatMoney(r.productionCost)}</td><td className="num">{formatMoney(r.unclassified ?? '0')}</td>
          <td><button onClick={() => setOpen(open === key(r.id) ? null : key(r.id))}>{open === key(r.id) ? 'Ẩn chi tiết' : 'Chi tiết'}</button></td></tr>)}
          {rows.length === 0 && <tr><td colSpan={8} className="muted">Chưa có số liệu trong khoảng này.</td></tr>}
          {rows.length > 0 && <tr><td /><td><b>Cộng</b></td><td className="num"><b>{formatMoney(value.revenue)}</b></td><td className="num"><b>{formatMoney(value.expense)}</b></td><td className="num"><b>{formatMoney(value.profit)}</b></td><td /><td className="num"><b>{formatMoney(value.unclassified ?? '0')}</b></td><td /></tr>}</tbody>
      </table></div>
      {open && <section className="panel" aria-label="Chi tiết theo tài khoản"><h3>Chi tiết theo tài khoản: {rows.find(r => key(r.id) === open)?.name}</h3>
        <p className="muted">Chỉ gồm số ghi thẳng vào bộ phận này; số của bộ phận cấp dưới xem ở dòng của bộ phận đó.</p>
        <table className="grid"><thead><tr><th>Phần</th><th>Tài khoản</th><th className="num">Số tiền</th></tr></thead>
          <tbody>{value.details.filter(d => key(d.costCenterId) === open).map(d => <tr key={d.section + d.accountId}><td>{PNL_SECTION[d.section]}</td><td>{d.accountCode} {d.accountName}</td><td className="num">{formatMoney(d.amount)}</td></tr>)}</tbody></table></section>}
    </>}
  </>
}

/** Ngân sách theo năm, theo tài khoản chi phí hoặc cặp tài khoản + bộ phận; luồng duyệt phiên bản và so sánh thực hiện với ngân sách. */
export function BudgetsView() {
  const [tab, setTab] = useState(() => intentTab(['list', 'compare', 'control'], 'list'))
  const [periods, setPeriods] = useState<Period[]>([])
  const [list, setList] = useState<Budget[]>([])
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => { setPeriods(await get<Period[]>('/periods')); setList(await get<Budget[]>('/budgets')) }), [run])
  useEffect(() => { load() }, [load])
  const years = fiscalYearsOf(periods)
  const tabs = { list: 'Lập, duyệt ngân sách', compare: 'Thực hiện so với ngân sách', control: 'Kiểm soát khi lập chứng từ' } as const
  return <>
    <div className="toolbar"><h2>Ngân sách</h2>
      {(Object.keys(tabs) as (keyof typeof tabs)[]).map(k => <button key={k} className={tab === k ? 'primary' : ''} onClick={() => setTab(k)}>{tabs[k]}</button>)}
      <button disabled={busy} onClick={load}>Tải lại</button></div>
    <ErrorBox error={error} />
    {tab === 'list' && <BudgetList years={years} list={list} reload={load} />}
    {tab === 'compare' && <BudgetCompare years={years} list={list} />}
    {tab === 'control' && <BudgetControlPanel />}
  </>
}

type Editing = { budget: Budget | null; fiscalYearId: string; name: string; note: string; lines: BudgetDraftLine[] }

function BudgetList({ years, list, reload }: { years: FiscalYearChoice[]; list: Budget[]; reload: () => Promise<unknown> }) {
  const { postable } = useCatalog()
  const centers = useCostCenters()
  const [editing, setEditing] = useState<Editing | null>(null)
  const [problems, setProblems] = useState<string[]>([])
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  const act = (fn: () => Promise<unknown>, msg: string) => run(async () => { await fn(); setInfo(msg); await reload() }, { exclusive: true })
  const start = (b: Budget | null) => { setProblems([]); setInfo(''); setEditing(b ? { budget: b, fiscalYearId: b.fiscalYearId, name: b.name, note: b.note ?? '', lines: budgetDraftOf(b) } : { budget: null, fiscalYearId: currentYear(years, today())?.id ?? '', name: '', note: '', lines: [emptyBudgetLine()] }) }
  const save = () => {
    if (!editing) return
    const { lines, errors } = budgetLinesBody(editing.lines)
    if (!editing.fiscalYearId) errors.unshift('Chọn năm tài chính.')
    if (!editing.name.trim()) errors.unshift('Ghi tên ngân sách.')
    setProblems(errors)
    if (errors.length) return
    const body = { fiscalYearId: editing.fiscalYearId, name: editing.name.trim(), note: editing.note.trim() || null, lines, rowVersion: editing.budget?.rowVersion ?? null }
    void act(async () => { if (editing.budget) await put(`/budgets/${editing.budget.id}`, body); else await post('/budgets', body); setEditing(null) }, editing.budget ? 'Đã lưu ngân sách.' : 'Đã lập ngân sách nháp. Gửi duyệt khi xong.')
  }
  const step = async (b: Budget, s: 'submit' | 'return' | 'approve' | 'cancel') => {
    const reason = s === 'return' || s === 'cancel' ? await askText(s === 'return' ? 'Lý do trả lại' : 'Lý do hủy ngân sách') : ''
    if (reason === null) return
    const msg = { submit: 'Đã gửi duyệt.', return: 'Đã trả lại để sửa.', approve: 'Đã duyệt. Bản duyệt trước của năm này (nếu có) không còn dùng để so sánh.', cancel: 'Đã hủy ngân sách.' }[s]
    void act(() => post(`/budgets/${b.id}/${s}`, { rowVersion: b.rowVersion, reason: reason || null }), msg)
  }
  const label = { edit: 'Sửa', submit: 'Gửi duyệt', return: 'Trả lại…', approve: 'Duyệt', cancel: 'Hủy…' } as const
  const upd = (i: number, p: Partial<BudgetDraftLine>) => setEditing(e => e && { ...e, lines: e.lines.map((l, j) => (j === i ? { ...l, ...p } : l)) })
  return <>
    <ErrorBox error={error} />
    {info && !error && <div className="msg ok">{info}</div>}
    <section className="panel">
      <p className="muted">Lập dự toán theo năm cho từng tài khoản chi phí, có thể tách theo bộ phận và theo kỳ (kỳ để trống là cả năm). Người lập gửi duyệt; người duyệt phải khác người lập. Mỗi năm chỉ một bản đã duyệt có hiệu lực, bản duyệt sau thay bản trước.</p>
      {!editing && <button className="primary" disabled={busy || years.length === 0} onClick={() => start(null)}>Lập ngân sách mới</button>}
      {years.length === 0 && <p className="muted">Chưa có năm tài chính. Mở năm ở Thiết lập → Năm tài chính trước.</p>}
      {editing && <div className="panel" aria-label="Soạn ngân sách">
        <div className="form-row">
          <label>Năm tài chính<select value={editing.fiscalYearId} disabled={!!editing.budget} onChange={e => setEditing({ ...editing, fiscalYearId: e.target.value })}><option value="">— chọn —</option>{years.map(y => <option key={y.id} value={y.id}>{y.label}</option>)}</select></label>
          <label>Tên ngân sách<input value={editing.name} maxLength={250} onChange={e => setEditing({ ...editing, name: e.target.value })} /></label>
          <label>Ghi chú<input value={editing.note} maxLength={500} onChange={e => setEditing({ ...editing, note: e.target.value })} /></label>
        </div>
        {problems.length > 0 && <div className="msg error" role="alert">{problems.map((p, i) => <div key={i}>{p}</div>)}</div>}
        <div className="scroll"><table className="grid"><thead><tr><th>Tài khoản</th><th>Bộ phận</th><th>Kỳ</th><th className="num">Số tiền</th><th>Ghi chú</th><th /></tr></thead>
          <tbody>{editing.lines.map((l, i) => <tr key={i}>
            <td><AccountSelect accounts={postable} value={l.accountId} onChange={v => upd(i, { accountId: v })} ariaLabel={`Tài khoản dòng ${i + 1}`} /></td>
            <td><CostCenterSelect centers={centers} value={l.costCenterId} onChange={v => upd(i, { costCenterId: v })} ariaLabel={`Bộ phận dòng ${i + 1}`} /></td>
            <td><input aria-label={`Kỳ dòng ${i + 1}`} className="num" inputMode="numeric" size={3} placeholder="cả năm" value={l.periodNo} onChange={e => upd(i, { periodNo: e.target.value })} /></td>
            <td><MoneyInput aria-label={`Số tiền dòng ${i + 1}`} value={l.amount} onChange={e => upd(i, { amount: e.target.value })} /></td>
            <td><input aria-label={`Ghi chú dòng ${i + 1}`} value={l.note} maxLength={500} onChange={e => upd(i, { note: e.target.value })} /></td>
            <td><button aria-label={`Xóa dòng ${i + 1}`} onClick={() => setEditing({ ...editing, lines: editing.lines.filter((_, j) => j !== i) })}>✕</button></td></tr>)}</tbody></table></div>
        <div className="toolbar"><button onClick={() => setEditing({ ...editing, lines: [...editing.lines, emptyBudgetLine()] })}>+ Thêm dòng</button>
          <button className="primary" disabled={busy} onClick={save}>{editing.budget ? 'Lưu ngân sách' : 'Lưu nháp'}</button>
          <button disabled={busy} onClick={() => setEditing(null)}>Thôi</button></div>
      </div>}
    </section>
    <div className="scroll"><table className="grid" aria-label="Danh sách ngân sách"><thead><tr><th>Năm</th><th>Phiên bản</th><th>Tên</th><th>Trạng thái</th><th className="num">Tổng</th><th>Người lập, duyệt</th><th /></tr></thead>
      <tbody>{list.map(b => <tr key={b.id}><td>{b.fiscalYear}</td><td>{b.version}</td><td style={{ whiteSpace: 'normal' }}>{b.name}{b.note && <div className="muted">{b.note}</div>}</td>
        <td>{BUDGET_STATUS[b.status]}{b.closeReason && <div className="muted">{b.closeReason}</div>}</td><td className="num">{b.total == null ? <span className="muted" title={(b.totalNotes ?? []).join(' ')}>không cộng được</span> : formatMoney(b.total)}{(b.totalNotes ?? []).map((n, i) => <div key={i} className="muted" style={{ whiteSpace: 'normal', textAlign: 'left' }}>{n}</div>)}</td>
        <td style={{ whiteSpace: 'normal' }}>{b.createdBy} ({formatDateTime(b.createdAt)}){b.approvedBy && <div className="muted">Duyệt: {b.approvedBy} ({formatDateTime(b.approvedAt)})</div>}</td>
        <td><span style={{ display: 'flex', gap: 4 }}>{budgetSteps(b.status).map(s => <button key={s} disabled={busy || !!editing} onClick={() => (s === 'edit' ? start(b) : step(b, s))}>{label[s]}</button>)}</span></td></tr>)}
        {list.length === 0 && <tr><td colSpan={7} className="muted">Chưa có ngân sách nào.</td></tr>}</tbody></table></div>
  </>
}

function BudgetCompare({ years, list }: { years: FiscalYearChoice[]; list: Budget[] }) {
  const centers = useCostCenters()
  const [yearId, setYearId] = useState(() => currentYear(years, today())?.id ?? '')
  const year = years.find(y => y.id === yearId) ?? currentYear(years, today())
  const [budgetId, setBudgetId] = useState('')
  const [through, setThrough] = useState('')
  const [center, setCenter] = useState('')
  const { value, ready, load } = useFresh<{ comparison: BudgetComparison | null }>(`${year?.id}|${budgetId}|${through}|${center}`)
  const { busy, error, run } = useAction()
  const options = list.filter(b => b.fiscalYearId === year?.id && (b.status === 'Approved' || b.status === 'Superseded'))
  const show = () => { if (!year) return; const q = new URLSearchParams({ fiscalYearId: year.id }); if (through) q.set('throughPeriod', through); if (budgetId) q.set('budgetId', budgetId); if (center) q.set('costCenterId', center)
    void run(() => load(() => get<{ comparison: BudgetComparison | null }>(`/budgets/actual?${q}`))) }
  const c = value?.comparison
  return <>
    <div className="toolbar">
      <label>Năm<select value={year?.id ?? ''} onChange={e => { setYearId(e.target.value); setBudgetId(''); setThrough('') }}>{years.map(y => <option key={y.id} value={y.id}>{y.label}</option>)}</select></label>
      <label>Ngân sách<select value={budgetId} onChange={e => setBudgetId(e.target.value)}><option value="">Bản đã duyệt mới nhất{approvedOf(list, year?.id ?? '') ? ` (phiên bản ${approvedOf(list, year?.id ?? '')?.version})` : ''}</option>{options.map(b => <option key={b.id} value={b.id}>Phiên bản {b.version}: {b.name}</option>)}</select></label>
      <label>Lũy kế đến kỳ<select value={through} onChange={e => setThrough(e.target.value)}><option value="">kỳ hiện tại</option>{year?.periods.map(p => <option key={p.id} value={p.periodNo}>{p.periodNo} ({formatDate(p.endDate)})</option>)}</select></label>
      <label>Bộ phận<CostCenterSelect centers={centers} value={center} onChange={setCenter} ariaLabel="Lọc bộ phận ngân sách" empty="Tất cả" /></label>
      <button className="primary" disabled={busy || !year} onClick={show}>So sánh</button>
      <ExportButton fileName={`Ngan_sach_thuc_hien_${c?.fiscalYear ?? ''}`} sheet="Thực hiện ngân sách" title="Thực hiện so với ngân sách" subtitle={c ? `${c.name}, phiên bản ${c.version}, lũy kế đến ${formatDate(c.through)}` : ''} disabled={!ready || !c}
        columns={[{ header: 'Tài khoản', width: 30 }, { header: 'Bộ phận', width: 24 }, { header: 'Kỳ' }, { header: 'Ngân sách', numeric: true }, { header: 'Thực hiện', numeric: true }, { header: '% sử dụng', numeric: true }, { header: 'Vượt', numeric: true }, { header: 'Còn lại', numeric: true }]}
        rows={(c?.rows ?? []).map(r => [`${r.accountCode} ${r.accountName}`, r.costCenterCode ? `${r.costCenterCode} ${r.costCenterName}` : '', r.periodNo == null ? 'cả năm' : String(r.periodNo), r.budget, r.actual, r.usedPercent, r.over, r.remaining])} />
    </div>
    <ErrorBox error={error} />
    <ShowHint shown={value || busy || error} />
    {value && !c && <div className="msg">Năm này chưa có ngân sách đã duyệt nên chưa so sánh được. Lập và duyệt ở tab Lập, duyệt ngân sách.</div>}
    {c && <>
      <p className="muted">{c.name}, phiên bản {c.version}, năm {c.fiscalYear}. Thực hiện lũy kế đến kỳ {c.throughPeriod} ({formatDate(c.through)}); dòng ngân sách cả năm so với lũy kế, dòng theo kỳ so với đúng kỳ đó.</p>
      <div className="scroll"><table className="grid" aria-label="Thực hiện so với ngân sách"><thead><tr><th>Tài khoản</th><th>Bộ phận</th><th>Kỳ</th><th className="num">Ngân sách</th><th className="num">Thực hiện</th><th className="num">% sử dụng</th><th className="num">Vượt</th><th className="num">Còn lại</th></tr></thead>
        <tbody>{c.rows.map((r, i) => <tr key={i} className={r.over !== '0' ? 'warn' : ''}><td>{r.accountCode} {r.accountName}</td><td>{r.costCenterCode ? `${r.costCenterCode} ${r.costCenterName}` : ''}</td><td>{r.periodNo ?? 'cả năm'}</td>
          <td className="num">{formatMoney(r.budget)}</td><td className="num">{formatMoney(r.actual)}</td><td className="num">{r.usedPercent == null ? <span className="muted" title="Ngân sách bằng 0">—</span> : `${formatMoney(r.usedPercent)}%`}</td>
          <td className="num">{r.over === '0' ? '' : formatMoney(r.over)}</td><td className="num">{money(r.remaining)}</td></tr>)}</tbody></table></div>
    </>}
  </>
}

function BudgetControlPanel() {
  const [control, setControl] = useState<BudgetControl | null>(null)
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  useEffect(() => { void run(async () => setControl((await get<{ control: BudgetControl }>('/budgets/control')).control)) }, [run])
  const may = hasPermission('config.manage')
  return <section className="panel">
    <ErrorBox error={error} />
    {info && !error && <div className="msg ok">{info}</div>}
    <p className="muted">Khi lập chứng từ chi phí, phần mềm so số lũy kế của tài khoản (và bộ phận) với ngân sách đã duyệt của kỳ và cả năm. Cảnh báo thì vẫn cho lưu; chặn thì chứng từ vượt không lưu được. Chỉ người có quyền thiết lập đổi được.</p>
    {control && <div className="form-row">{(Object.keys(BUDGET_CONTROL) as BudgetControl[]).map(k => <label key={k}><input type="radio" name="budget-control" checked={control === k} disabled={busy || !may}
      onChange={() => run(async () => { await put('/budgets/control', { control: k }); setControl(k); setInfo(`Đã đổi: ${BUDGET_CONTROL[k]}.`) }, { exclusive: true })} /> {BUDGET_CONTROL[k]}</label>)}</div>}
    {!may && <p className="muted">Bạn chưa có quyền thiết lập nên chỉ xem được chế độ đang dùng.</p>}
  </section>
}
