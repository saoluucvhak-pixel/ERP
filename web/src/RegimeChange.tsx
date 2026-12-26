import { useCallback, useEffect, useMemo, useState } from 'react'
import { get, post } from './api'
import { askForm, askText } from './ask'
import { ErrorBox, ExportButton } from './common'
import { useAction } from './hooks'
import { useFresh } from './fresh'
import { formatDate, formatDateTime, formatMoney } from './money'
import { MoneyInput } from './MoneyInput'
import { usePermission } from './perms'
import { editOf, fromInput, mapErrors, needsReview, splitLeft, toMap, type MapEdit, type MapInput, type ProposalRow } from './regimeMap'
import { useUnsavedGuard } from './unsaved'

interface Version { id: string; code: string; name: string; version: string; effectiveFrom: string; effectiveTo: string | null; verified: boolean }
interface Year { id: string; code: string; startDate: string; endDate: string; regimeVersionId: string; regime: string }
interface Options { versions: Version[]; years: Year[] }
interface Info { id: string; kind: 'Election' | 'Conversion'; status: 'Draft' | 'Applied' | 'Cancelled'; fromRegime: string; toRegime: string; fiscalYear: string; effectiveDate: string; basis: string
  noticeNo: string | null; noticeDate: string | null; explanation: string; voucherNumber: string | null; createdBy: string; createdAt: string; appliedBy: string | null; appliedAt: string | null; cancelReason: string | null; rowVersion: number }
interface Proposal { fromRegime: string; toRegime: string; date: string; hasSuggestions: boolean; chart: unknown[]; rows: ProposalRow[] }
interface BalanceRow { sourceCode: string; sourceName: string; partnerCode: string | null; currency: string | null; foreignBalance: string; balance: string; targetCode: string; targetName: string; targetBalance: string }
interface Simulation { fromRegime: string; toRegime: string; date: string; rows: BalanceRow[]; blocking: string[]; pending: string[]; warnings: string[]; recodedAccounts: number; newAccounts: number
  totalDebit: string; totalCredit: string; newTotalDebit: string; newTotalCredit: string; fingerprint: string; canApply: boolean }
interface ChangeInput { kind: 'Election' | 'Conversion'; toVersionId: string; fiscalYearId: string; basis: string; noticeNo: string | null; noticeDate: string | null; explanation: string; chart: unknown[]; map: MapInput[] }
interface Detail { input: ChangeInput; result: Simulation | null; hashValid: boolean }

const KIND_VI = { Election: 'Ghi nhận lựa chọn', Conversion: 'Chuyển chế độ' }
const STATUS_VI = { Draft: 'Nháp', Applied: 'Đã áp dụng', Cancelled: 'Đã hủy' }
const regimeText = (v: Version) => `${v.code} – ${v.name} (${v.version}, từ ${formatDate(v.effectiveFrom)}${v.verified ? '' : ', CHƯA xác minh'})`

/** Chế độ kế toán của từng năm tài chính và hồ sơ chuyển chế độ. Không có bước nào tự chạy: lập, mô phỏng, rồi người có quyền khóa kỳ áp dụng. */
export function RegimeChangeView() {
  const [options, setOptions] = useState<Options>({ versions: [], years: [] })
  const [list, setList] = useState<Info[]>([])
  const [editing, setEditing] = useState<{ kind: 'Election' | 'Conversion'; draft?: { info: Info; input: ChangeInput } } | null>(null)
  const [viewing, setViewing] = useState<{ info: Info; detail: Detail } | null>(null)
  const [info, setInfo] = useState('')
  const manage = usePermission('config.manage'), apply = usePermission('period.lock')
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => { const [o, l] = await Promise.all([get<Options>('/regime-changes/options'), get<Info[]>('/regime-changes')]); setOptions(o); setList(l) }), [run])
  useEffect(() => { load() }, [load])

  const open = (c: Info) => run(async () => { setInfo(''); setViewing({ info: c, detail: await get<Detail>(`/regime-changes/${c.id}`) }) })
  const edit = (c: Info) => run(async () => { setInfo(''); const d = await get<Detail>(`/regime-changes/${c.id}`); setViewing(null); setEditing({ kind: c.kind, draft: { info: c, input: d.input } }) })
  const cancel = async (c: Info) => {
    const reason = await askText('Lý do hủy hồ sơ')
    if (reason) await run(async () => { await post(`/regime-changes/${c.id}/cancel`, { rowVersion: c.rowVersion, reason }); setViewing(null); setInfo('Đã hủy hồ sơ.'); await load() })
  }
  const applyChange = async (c: Info, fingerprint: string | null) => {
    const ok = await askForm(c.kind === 'Conversion'
      ? { title: `Chuyển sang ${c.toRegime} từ ${formatDate(c.effectiveDate)}`, ok: 'Áp dụng', danger: true, note: 'Bước này đổi số hiệu tài khoản của công ty và không có nút hoàn tác. Tạo một bản sao lưu ở Quản trị → Sao lưu trước khi áp dụng.',
          fields: [{ key: 'backup', label: 'Gõ DA SAO LUU để xác nhận đã có bản sao lưu', check: v => (v.trim().toUpperCase() === 'DA SAO LUU' ? null : 'Gõ đúng: DA SAO LUU') }] }
      : { title: `Ghi nhận ${c.toRegime} cho năm ${c.fiscalYear}`, ok: 'Ghi nhận', note: 'Chỉ lưu căn cứ và thông báo, không đổi sổ kế toán.' })
    if (!ok) return
    await run(async () => {
      const r = await post<{ voucherId: string | null }>(`/regime-changes/${c.id}/apply`, { rowVersion: c.rowVersion, fingerprint })
      setViewing(null); await load()
      setInfo(c.kind === 'Conversion' ? `Đã chuyển sang ${c.toRegime} từ ${formatDate(c.effectiveDate)}.${r.voucherId ? ' Có một chứng từ RCV tách số dư đầu năm.' : ''} Việc tiếp theo: lập bộ quy tắc kết chuyển mới, nạp bộ mẫu báo cáo của chế độ mới, xem lại vai trò tài khoản.` : 'Đã ghi nhận lựa chọn.')
    })
  }

  if (editing) return <ChangeForm key={editing.draft?.info.id ?? editing.kind} kind={editing.kind} draft={editing.draft} options={options} onClose={() => setEditing(null)}
    onSaved={text => { setEditing(null); setInfo(text); load() }} />
  return <>
    <ErrorBox error={error} />
    {info && !error && <div className="msg ok">{info}</div>}
    <section className="panel">
      <h3>Chế độ của từng năm tài chính</h3>
      <table className="grid"><thead><tr><th>Năm</th><th>Từ ngày</th><th>Đến ngày</th><th>Chế độ kế toán</th></tr></thead>
        <tbody>{options.years.map(y => { const v = options.versions.find(x => x.id === y.regimeVersionId); return <tr key={y.id}><td>{y.code}</td><td>{formatDate(y.startDate)}</td><td>{formatDate(y.endDate)}</td><td>{v ? regimeText(v) : y.regime}</td></tr> })}
          {options.years.length === 0 && <tr><td colSpan={4} className="muted">Chưa có năm tài chính.</td></tr>}</tbody></table>
      <p className="muted">Mỗi năm tài chính theo một chế độ từ ngày đầu đến ngày cuối. Phần mềm không tự đổi chế độ theo doanh thu, số lao động hay khi sang 01/01.</p>
    </section>
    <section className="panel">
      <div className="toolbar"><h3>Hồ sơ lựa chọn và chuyển chế độ</h3>
        {manage && <><button disabled={busy} onClick={() => { setInfo(''); setViewing(null); setEditing({ kind: 'Election' }) }}>Ghi nhận lựa chọn</button>
          <button className="primary" disabled={busy} onClick={() => { setInfo(''); setViewing(null); setEditing({ kind: 'Conversion' }) }}>Lập hồ sơ chuyển chế độ</button></>}</div>
      <div className="scroll"><table className="grid"><thead><tr><th>Loại</th><th>Từ → sang</th><th>Năm</th><th>Căn cứ</th><th>Thông báo cơ quan thuế</th><th>Trạng thái</th><th /></tr></thead>
        <tbody>{list.map(c => <tr key={c.id}><td>{KIND_VI[c.kind]}</td><td>{c.kind === 'Conversion' ? `${c.fromRegime} → ${c.toRegime}` : c.toRegime}</td><td>{c.fiscalYear} (từ {formatDate(c.effectiveDate)})</td><td style={{ whiteSpace: 'normal', minWidth: 180 }}>{c.basis}</td>
          <td>{c.noticeNo ? `${c.noticeNo}${c.noticeDate ? ` ngày ${formatDate(c.noticeDate)}` : ''}` : <span className="muted">chưa ghi</span>}</td>
          <td>{STATUS_VI[c.status]}<div className="muted">{c.status === 'Applied' ? `${c.appliedBy} · ${formatDateTime(c.appliedAt)}` : `lập: ${c.createdBy}`}{c.cancelReason && ` · ${c.cancelReason}`}</div></td>
          <td><div className="form-row"><button disabled={busy} onClick={() => open(c)}>Xem</button>
            {c.status === 'Draft' && manage && <><button disabled={busy} onClick={() => edit(c)}>Sửa</button><button disabled={busy} onClick={() => cancel(c)}>Hủy</button></>}</div></td></tr>)}
          {list.length === 0 && <tr><td colSpan={7} className="muted">Chưa có hồ sơ.</td></tr>}</tbody></table></div>
    </section>
    {viewing && <section className="panel">
      <div className="toolbar"><h3>{KIND_VI[viewing.info.kind]} {viewing.info.toRegime}, năm {viewing.info.fiscalYear}</h3>
        {viewing.info.status === 'Draft' && apply && <button className="primary" disabled={busy || (viewing.info.kind === 'Conversion' && !viewing.detail.result?.canApply)} onClick={() => applyChange(viewing.info, viewing.detail.result?.fingerprint ?? null)}>Áp dụng…</button>}
        <button onClick={() => setViewing(null)}>Đóng</button></div>
      {!viewing.detail.hashValid && <div className="msg error">Bảng chuyển đổi đã lưu không khớp mã băm. Báo người quản trị kiểm tra dữ liệu.</div>}
      {viewing.info.explanation && <p style={{ whiteSpace: 'pre-wrap' }}><b>Giải trình:</b> {viewing.info.explanation}</p>}
      {viewing.detail.result && <SimulationResult s={viewing.detail.result} applied={viewing.info.status === 'Applied'} ready />}
    </section>}
  </>
}

function ChangeForm({ kind, draft, options, onClose, onSaved }: { kind: 'Election' | 'Conversion'; draft?: { info: Info; input: ChangeInput }; options: Options; onClose: () => void; onSaved: (text: string) => void }) {
  const [f, setF] = useState(() => ({ toVersionId: draft?.input.toVersionId ?? '', fiscalYearId: draft?.input.fiscalYearId ?? '', basis: draft?.input.basis ?? '', noticeNo: draft?.input.noticeNo ?? '',
    noticeDate: draft?.input.noticeDate ?? '', explanation: draft?.input.explanation ?? '' }))
  const [chart, setChart] = useState<unknown[]>([])
  const [rows, setRows] = useState<MapEdit[] | null>(null)
  const [suggested, setSuggested] = useState(true)
  const [all, setAll] = useState(false)
  const [touched, setTouched] = useState(false)
  const { busy, error, run } = useAction()
  useUnsavedGuard(touched)
  const conversion = kind === 'Conversion'
  const set = (patch: Partial<typeof f>) => { setTouched(true); setF(x => ({ ...x, ...patch })) }
  const year = options.years.find(y => y.id === f.fiscalYearId)
  const toVersionId = conversion ? f.toVersionId : year?.regimeVersionId ?? ''
  const targets = options.versions.filter(v => v.id !== year?.regimeVersionId && (!year || (v.effectiveFrom <= year.startDate && (!v.effectiveTo || v.effectiveTo >= year.startDate))))

  const propose = (saved?: MapInput[]) => run(async () => {
    const p = await post<Proposal>('/regime-changes/propose', { toVersionId: f.toVersionId, fiscalYearId: f.fiscalYearId, chart: null })
    setChart(p.chart); setSuggested(p.hasSuggestions); setRows(saved ? fromInput(p.rows, saved) : p.rows.map(editOf))
  })
  const [savedMap] = useState(() => (conversion && draft ? draft.input.map : null))
  useEffect(() => {
    if (!savedMap) return
    void run(async () => {
      const p = await post<Proposal>('/regime-changes/propose', { toVersionId: draft!.input.toVersionId, fiscalYearId: draft!.input.fiscalYearId, chart: null })
      setChart(p.chart); setSuggested(p.hasSuggestions); setRows(fromInput(p.rows, savedMap))
    })
  }, [savedMap, draft, run])

  const setRow = (code: string, patch: Partial<MapEdit>) => { setTouched(true); setRows(r => r && r.map(x => (x.sourceCode === code ? { ...x, ...patch } : x))) }
  const body: ChangeInput = useMemo(() => ({ kind, toVersionId, fiscalYearId: f.fiscalYearId, basis: f.basis, noticeNo: f.noticeNo || null, noticeDate: f.noticeDate || null, explanation: f.explanation, chart, map: rows ? toMap(rows) : [] }), [kind, toVersionId, f, chart, rows])
  // Kết quả mô phỏng chỉ thuộc về đúng năm, chế độ và ánh xạ đang hiện.
  const { value: sim, ready, load } = useFresh<Simulation>(JSON.stringify([body.toVersionId, body.fiscalYearId, body.map]))
  const problems = rows ? mapErrors(rows) : []
  const codes = useMemo(() => (chart as { code: string; name: string; isPostable: string }[]).filter(c => c.isPostable !== 'Không'), [chart])
  const shown = (rows ?? []).filter(r => all || needsReview(r) || problems.some(p => p.sourceCode === r.sourceCode))
  const complete = !!f.fiscalYearId && !!toVersionId && !!f.basis.trim() && (!conversion || (!!f.explanation.trim() && !!rows && problems.length === 0))

  return <>
    <ErrorBox error={error} />
    <section className="panel">
      <div className="toolbar"><h3>{conversion ? 'Hồ sơ chuyển chế độ' : 'Ghi nhận lựa chọn chế độ'}</h3><button onClick={onClose} disabled={busy}>Đóng</button></div>
      <p className="muted">{conversion ? 'Chỉ chuyển từ ngày đầu một năm tài chính, sau khi các kỳ trước đã khóa sổ. Sổ và báo cáo đã phát hành của năm cũ giữ nguyên.' : 'Lưu lý do doanh nghiệp chọn chế độ đang áp dụng và số thông báo gửi cơ quan thuế. Không đổi sổ kế toán.'}</p>
      <div className="form-row">
        <label>Năm tài chính <select value={f.fiscalYearId} onChange={e => { set({ fiscalYearId: e.target.value, toVersionId: '' }); setRows(null) }}><option value="">— chọn —</option>
          {options.years.map(y => <option key={y.id} value={y.id}>{y.code} (từ {formatDate(y.startDate)}, đang theo {y.regime})</option>)}</select></label>
        {conversion ? <label>Chuyển sang <select value={f.toVersionId} onChange={e => { set({ toVersionId: e.target.value }); setRows(null) }}><option value="">— chọn —</option>
          {targets.map(v => <option key={v.id} value={v.id}>{regimeText(v)}</option>)}</select></label>
          : year && <span>Chế độ: <b>{year.regime}</b></span>}
        {conversion && <button className="primary" disabled={busy || !f.fiscalYearId || !f.toVersionId} onClick={() => propose(rows ? toMap(rows) : undefined)}>{rows ? 'Lấy lại số dư' : 'Lấy bảng tài khoản'}</button>}
      </div>
      <div className="form-row">
        <label style={{ flex: 1 }}>Căn cứ áp dụng (quy mô, lĩnh vực, người quyết định) <input value={f.basis} onChange={e => set({ basis: e.target.value })} /></label>
        <label>Số thông báo gửi cơ quan thuế <input value={f.noticeNo} onChange={e => set({ noticeNo: e.target.value })} /></label>
        <label>Ngày thông báo <input type="date" value={f.noticeDate} onChange={e => set({ noticeDate: e.target.value })} /></label>
      </div>
      {conversion && <label>Giải trình đưa vào thuyết minh báo cáo tài chính (lý do chuyển, ảnh hưởng tới số so sánh)
        <textarea rows={2} style={{ width: '100%' }} value={f.explanation} onChange={e => set({ explanation: e.target.value })} /></label>}
    </section>
    {conversion && rows && <section className="panel">
      <div className="toolbar"><h3>Tài khoản cũ sang tài khoản mới</h3><label className="check"><input type="checkbox" checked={all} onChange={e => setAll(e.target.checked)} /> Hiện cả {rows.length} tài khoản (kể cả tài khoản giữ nguyên số hiệu)</label></div>
      <p className="muted">{suggested ? 'Cột tài khoản mới là gợi ý; xem lại từng dòng trước khi mô phỏng.' : 'Phần mềm chưa có gợi ý cho cặp chế độ này; chọn tài khoản mới cho từng dòng.'} Để trống là ngừng dùng, chỉ được khi số dư bằng 0. Số dư âm là dư Có.</p>
      <datalist id="regime-codes">{codes.map(c => <option key={c.code} value={c.code}>{c.name}</option>)}</datalist>
      <div className="scroll"><table className="grid"><thead><tr><th>TK cũ</th><th className="num">Số dư đầu năm</th><th>TK mới</th><th>Tách sang TK khác</th><th>Cần xem</th></tr></thead>
        <tbody>{shown.map(r => { const left = splitLeft(r); return <tr key={r.sourceCode}>
          <td style={{ whiteSpace: 'normal', minWidth: 160 }}>{r.sourceCode} {r.sourceName}</td><td className="num">{formatMoney(r.balance)}</td>
          <td><input list="regime-codes" aria-label={`TK mới của ${r.sourceCode}`} value={r.targetCode} onChange={e => setRow(r.sourceCode, { targetCode: e.target.value })} style={{ width: 90 }} /></td>
          <td>{r.splits.map((s, i) => { const put = (patch: Partial<typeof s>) => setRow(r.sourceCode, { splits: r.splits.map((x, j) => (j === i ? { ...x, ...patch } : x)) }); return <div className="form-row" key={i}>
            <input list="regime-codes" aria-label={`TK tách ${i + 1} của ${r.sourceCode}`} placeholder="TK" value={s.targetCode} onChange={e => put({ targetCode: e.target.value })} style={{ width: 80 }} />
            <MoneyInput signed aria-label={`Số tách ${i + 1} của ${r.sourceCode}`} placeholder="Số tiền (dư Có: âm)" value={s.amount} onChange={e => put({ amount: e.target.value })} style={{ width: 130 }} />
            <input aria-label={`Đối tượng tách ${i + 1} của ${r.sourceCode}`} placeholder="Mã đối tượng" value={s.partnerCode} onChange={e => put({ partnerCode: e.target.value })} style={{ width: 100 }} />
            <button onClick={() => setRow(r.sourceCode, { splits: r.splits.filter((_, j) => j !== i) })}>Bỏ</button></div> })}
            {r.splits.length > 0 && <div className="muted">Còn lại ở TK mới: {left === null ? 'chưa tính được' : formatMoney(left)}</div>}
            {Number(r.balance) !== 0 && <button onClick={() => setRow(r.sourceCode, { splits: [...r.splits, { targetCode: '', amount: '', partnerCode: '' }] })}>Tách…</button>}</td>
          <td style={{ whiteSpace: 'normal', minWidth: 220 }}>{r.note}{problems.filter(p => p.sourceCode === r.sourceCode).map((p, i) => <div key={i} style={{ color: 'var(--danger)' }}>{p.message}</div>)}</td></tr> })}
          {shown.length === 0 && <tr><td colSpan={5} className="muted">Mọi tài khoản giữ nguyên số hiệu.</td></tr>}</tbody></table></div>
    </section>}
    <div className="toolbar">
      {conversion && <button disabled={busy || !rows || problems.length > 0} onClick={() => run(() => load(() => post<Simulation>('/regime-changes/simulate', body)))}>Mô phỏng (không ghi gì)</button>}
      <button className="primary" disabled={busy || !complete} onClick={() => run(async () => {
        await post('/regime-changes', { input: body, id: draft?.info.id ?? null, rowVersion: draft?.info.rowVersion ?? null })
        setTouched(false); onSaved('Đã lưu hồ sơ ở trạng thái Nháp. Người có quyền khóa kỳ mở hồ sơ, xem bảng chuyển đổi rồi áp dụng.')
      })}>Lưu nháp</button>
    </div>
    {sim && <section className="panel"><SimulationResult s={sim} ready={ready} /></section>}
  </>
}

function SimulationResult({ s, ready, applied }: { s: Simulation; ready: boolean; applied?: boolean }) {
  const list = (title: string, items: string[], cls: string) => items.length > 0 && <div className={cls}><b>{title}</b><ul>{items.map((t, i) => <li key={i}>{t}</li>)}</ul></div>
  return <>
    <div className="toolbar"><h3>{applied ? 'Bảng chuyển đổi số dư đã áp dụng' : 'Kết quả mô phỏng'}</h3>
      <ExportButton disabled={!ready} fileName={`Chuyen_che_do_${s.fromRegime}_${s.toRegime}_${s.date}`} sheet="Chuyển đổi số dư" title={`Bảng chuyển đổi số dư từ ${s.fromRegime} sang ${s.toRegime}`} subtitle={`Tại ngày ${formatDate(s.date)}${applied ? '' : ' (mô phỏng)'}; số âm là dư Có`}
        columns={[{ header: 'TK cũ' }, { header: 'Tên TK cũ', width: 40 }, { header: 'Đối tượng' }, { header: 'Ngoại tệ' }, { header: 'Số dư cũ', numeric: true }, { header: 'TK mới' }, { header: 'Tên TK mới', width: 40 }, { header: 'Số dư mới', numeric: true }]}
        rows={s.rows.map(r => [r.sourceCode, r.sourceName, r.partnerCode ?? '', r.currency ?? '', r.balance, r.targetCode, r.targetName, r.targetBalance])} /></div>
    {!applied && s.canApply && <div className="msg ok">Đủ điều kiện áp dụng.</div>}
    {list('Phải xử lý trước khi chuyển', s.blocking, 'msg error')}
    {list('Chờ phân loại', s.pending, 'msg error')}
    {list('Lưu ý', s.warnings, 'msg')}
    <p>{s.recodedAccounts} tài khoản đổi số hiệu, {s.newAccounts} tài khoản mở mới. Tổng dư Nợ / dư Có: trước {formatMoney(s.totalDebit)} / {formatMoney(s.totalCredit)}, sau {formatMoney(s.newTotalDebit)} / {formatMoney(s.newTotalCredit)}.</p>
    <div className="scroll"><table className="grid"><thead><tr><th>TK cũ</th><th>Đối tượng</th><th className="num">Số dư cũ</th><th>TK mới</th><th className="num">Số dư mới</th></tr></thead>
      <tbody>{s.rows.map((r, i) => <tr key={i}><td>{r.sourceCode} {r.sourceName}</td><td>{r.partnerCode}{r.currency && ` ${r.currency} ${formatMoney(r.foreignBalance)}`}</td><td className="num">{formatMoney(r.balance)}</td><td>{r.targetCode} {r.targetName}</td><td className="num">{formatMoney(r.targetBalance)}</td></tr>)}</tbody></table></div>
  </>
}
