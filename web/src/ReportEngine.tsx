import { useCallback, useEffect, useState } from 'react'
import { get, post } from './api'
import { ErrorBox, ExportButton, Modal } from './common'
import { navStore } from './nav'
import { useAction } from './hooks'
import { FormUpdateModal } from './FormUpdate'
import { rowUpdate, runNotice, type FormUpdate } from './formupdates'
import { sourceAccounts } from './drill'
import { IssueInfo, IssuePanel, type PackageIssue } from './ReportIssue'
import { PackagePrint, type PrintedPackage } from './PackagePrint'
import { lineCode, noteRef, plainSource } from './legalform'
import { cells, hasValue, valueHeaders, type Run } from './reportrun'
import { EMPTY_FORM, type DefInput } from './reportdef'
import { ReportFormEditor } from './ReportFormEditor'
import { ResultTable } from './ReportResult'
import { confirmLeave } from './unsaved'
import { Narratives } from './Narratives'
import { useFresh, useResetOnChange } from './fresh'
import { formatDate, formatDateTime, formatMoney, localDay, today } from './money'
import { useRemembered } from './remember'
import { intentTab } from './opentarget'
import { formsOf, yearToDate } from './reportpick'
import type { NavIntent } from './navIntents'

interface DefInfo { id: string; code: string; version: number; name: string; category: string; legalReference: string | null; status: 'Draft' | 'Verified'
  verificationNote: string | null; verifiedAt: string | null; lineCount: number; snapshots: number; createdAt: string }
interface LibraryForm { code: string; name: string; legalReference: string | null; duty: 'Required' | 'Encouraged' | 'WhenRequested'; notGoingConcern: boolean; choice: string | null; loaded: number | null; loadedStatus: string | null }
interface Library { regime: string; regimeName: string; regimeVerified: boolean; family: string | null; message: string | null; forms: LibraryForm[] }
interface PlannedForm { definitionId: string; code: string; compareFrom: string | null; compareTo: string | null; reason: string }
interface PackageNarrative { id: string; section: string; title: string; content: string; responsiblePerson: string | null; sourceReference: string | null; relatedLines: string | null; version: number; status: string }
interface PackagePlan { regime: string; type: string; official: boolean; types: { type: string; name: string; forms: string[] }[]; items: PlannedForm[]; blocking: string[]; gaps: string[]; hints: string[]; narratives: PackageNarrative[]; narrativesHash: string }
interface PackageInfo { id: string; typeName: string; toTaxOffice: boolean; regime: string; fromDate: string; toDate: string; gaps: string[]; narratives: PackageNarrative[]; narrativesIntact: boolean; narrativesChanged: boolean; note: string; createdAt: string; createdBy: string; issue: PackageIssue | null }
interface ReportAccount { id: string; code: string; name: string }
type PackCompare = 'own' | 'shared' | 'none'
interface SnapshotInfo { id: string; definitionCode: string; definitionVersion: number; definitionVerified: boolean; fromDate: string; toDate: string
  compareFrom: string | null; compareTo: string | null; sha256: string; note: string; createdAt: string; createdBy: string; periodsLocked: boolean; packageId: string | null; booksChanged: boolean }

const TABS = { run: 'Chạy báo cáo', notes: 'Thuyết minh bằng lời', defs: 'Mẫu báo cáo', snaps: 'Kết quả đã chốt' } as const

/** Báo cáo theo mẫu (Report Engine). Mẫu do doanh nghiệp khai báo; mẫu BCTC pháp lý chưa xác minh không được dựng sẵn. */
export function ReportEngineView() {
  const [tab, setTab] = useState(() => intentTab(Object.keys(TABS) as (keyof typeof TABS)[], 'run'))
  const [defs, setDefs] = useState<DefInfo[]>([])
  // Mở từ ô tìm kiếm theo họ mẫu (B01, B02…): đợi danh sách mẫu của công ty rồi mới biết mẫu nào.
  const [family] = useState(() => navStore.intent?.reportForm)
  const [loaded, setLoaded] = useState(false)
  const found = family && loaded ? formsOf(defs, family) : []
  const [editing, setEditing] = useState<DefInput | null>(null)
  const { error, run } = useAction()
  const [updates, setUpdates] = useState<FormUpdate[]>([])
  const [comparing, setComparing] = useState<string | null>(null)   // mã mẫu đang so với bản đi kèm
  const [taken, setTaken] = useState('')
  const load = useCallback(() => run(async () => {
    try {
      const [d, u] = await Promise.all([get<DefInfo[]>('/report-definitions'), get<FormUpdate[]>('/report-library/updates')])
      setDefs(d); setUpdates(u)
    } finally { setLoaded(true) }
  }), [run])
  useEffect(() => { load() }, [load])
  return (
    <>
      <div className="toolbar"><h2>Báo cáo theo mẫu</h2>
        {Object.entries(TABS).map(([k, v]) => <button key={k} className={tab === k ? 'primary' : ''} onClick={async () => { if (await confirmLeave()) { setEditing(null); setTab(k as keyof typeof TABS); setTaken('') } }}>{v}</button>)}
      </div>
      <ErrorBox error={error} />
      {taken && !error && <div className="msg ok">{taken}</div>}
      {comparing && <FormUpdateModal code={comparing} onClose={() => setComparing(null)} onTaken={text => { setComparing(null); setTaken(text); load() }} />}
      {tab === 'run' && family && loaded && !error && found.length !== 1 && <div className="msg" role="status">{found.length === 0 ? `Công ty chưa nạp mẫu ${family}. Nạp ở tab Mẫu báo cáo rồi chạy.` : `Công ty có ${found.length} mẫu ${family}: ${found.map(d => d.code).join(', ')}. Chọn mẫu cần chạy ở ô Mẫu.`}</div>}
      {tab === 'run' && (!family || loaded) && <RunReport blank={!!family} first={found.length === 1 ? yearToDate(found[0].id) : navStore.intent?.report} defs={defs} updates={updates} onCompare={setComparing} onSnapshot={load} />}
      {tab === 'defs' && (editing
        ? <ReportFormEditor initial={editing} onDone={() => { setEditing(null); load() }} />
        : <Definitions defs={defs} updates={updates} onCompare={setComparing} reload={load} onEdit={setEditing} />)}
      {tab === 'notes' && <Narratives />}
      {tab === 'snaps' && <Snapshots />}
    </>
  )
}

/** Mẫu mở ra để sửa cũng không còn phần dẫn số Công báo. */
const withoutGazette = (d: DefInput): DefInput => ({ ...d, legalReference: plainSource(d.legalReference) || null, lines: d.lines.map(l => ({ ...l, note: plainSource(l.note) || null })) })

const statusVi = (d: { status: string }) => (d.status === 'Verified' ? 'đã xác minh' : 'CHƯA xác minh (nháp)')

/** Tệp Excel: cột Thuyết minh chỉ có số tham chiếu như bản in, lời giải thích cách lấy số đứng riêng ở cột cuối. */
function exportColumns(r: Run) {
  return [{ header: 'Chỉ tiêu', width: 50 }, { header: 'Mã số' }, { header: 'Thuyết minh' }, ...valueHeaders(r).map(h => ({ header: h, numeric: true })), { header: 'Cách lấy số', width: 60 }]
}
/** Điều phải đọc trước khi dùng số của lần chạy này: đi vào cả tệp Excel lẫn bản in. */
function runWarnings(r: Run): string[] {
  const broken = r.lines.filter(l => l.error).length, failed = r.checks.filter(c => !c.passed || c.comparePassed === false).length
  return [...(r.verified ? [] : [`Mẫu ${r.code} chưa được xác minh, chỉ dùng nội bộ.`]), ...(broken ? [`Còn ${broken} chỉ tiêu chưa lập được, để trống trong bảng.`] : []), ...(failed ? [`${failed} kiểm tra số liệu không đạt.`] : []), ...(r.regimeNotes ?? [])]
}
const runPeriod = (r: Run) => `${r.code} · kỳ ${formatDate(r.fromDate)} → ${formatDate(r.toDate)}${r.compareFrom ? ` · so sánh ${formatDate(r.compareFrom)} → ${formatDate(r.compareTo)}` : ''}${r.legalReference ? ` · ${plainSource(r.legalReference)}` : ''}`
function exportRows(r: Run) {
  return r.lines.map(l => { const ref = noteRef(l.note); return ['\u00a0'.repeat(l.indent * 3) + l.name, lineCode(l), ref, ...cells(r, l), ref ? '' : plainSource(l.note)] })
}

function RunReport({ first, blank, defs, updates, onCompare, onSnapshot }: { first: NavIntent['report']; /** Hỏi một mẫu cụ thể mà chưa mở được: để trống, không hiện lại báo cáo xem lần trước. */ blank: boolean; defs: DefInfo[]; updates: FormUpdate[]; onCompare: (code: string) => void; onSnapshot: () => void }) {
  // Báo cáo tài chính xem lũy kế: mặc định từ đầu năm đến hôm nay; kỳ so sánh là cùng kỳ năm trước.
  const lastYear = (iso: string) => { const [y, m, d] = iso.split('-').map(Number); const t = new Date(y - 1, m - 1, d); return `${t.getFullYear()}-${String(t.getMonth() + 1).padStart(2, '0')}-${String(t.getDate()).padStart(2, '0')}` }
  const initial = () => ({ definitionId: '', fromDate: today().slice(0, 4) + '-01-01', toDate: today(), compare: false, compareFrom: lastYear(today().slice(0, 4) + '-01-01'), compareTo: lastYear(today()), ran: false })
  // Nhớ mẫu, kỳ và chỉ tiêu đang mở: xem Sổ chi tiết rồi quay lại thì chạy lại đúng báo cáo đó (số luôn lấy mới từ máy chủ).
  const [jump] = useState(first)
  const [p, setP] = useRemembered('reports.run', initial, jump ? { ...initial(), definitionId: jump.definitionId, fromDate: jump.from, toDate: jump.to, ran: true } : blank ? initial() : undefined)
  const [pickedCode, setPickedCode] = useRemembered('reports.picked', () => '', jump || blank ? '' : undefined)
  const [note, setNote] = useState('')
  const [info, setInfo] = useState('')
  const [printing, setPrinting] = useState<PrintedPackage | null>(null)
  const [pack, setPack] = useState<string[] | null>(null)   // đang chọn mẫu để chốt thành bộ
  const { busy, error, run } = useAction()
  const chosen = defs.find(d => d.id === p.definitionId), notice = runNotice(updates, chosen)
  const body = () => ({ definitionId: p.definitionId, fromDate: p.fromDate, toDate: p.toDate,
    compareFrom: p.compare ? p.compareFrom : null, compareTo: p.compare ? p.compareTo : null })
  // Kết quả, chi tiết chỉ tiêu và nút chốt chỉ tồn tại với đúng bộ tham số đã chạy: đổi mẫu, kỳ hoặc kỳ so sánh thì phải chạy lại.
  const key = JSON.stringify(body())
  const { value: result, ready, load } = useFresh<Run>(key)
  const review = useFresh<Review>(key)
  // Bộ báo cáo đã xem: đổi kỳ, kỳ so sánh hoặc danh sách mẫu thì phải xem lại; chốt gửi mã của đúng các số này để máy chủ so.
  const [packType, setPackType] = useState('')   // '' = theo mã mẫu đang chọn
  const [toTax, setToTax] = useState(false)
  const [packCompare, setPackCompare] = useState<PackCompare>('own')
  const planKey = JSON.stringify({ definitionIds: pack ?? [], fromDate: p.fromDate, toDate: p.toDate, type: packType || null, toTaxOffice: toTax })
  const { value: plan, load: fetchPlan } = useFresh<PackagePlan>(planKey)
  useEffect(() => { const q = JSON.parse(planKey) as { definitionIds: string[] }; if (q.definitionIds.length) void run(() => fetchPlan(() => post<PackagePlan>('/report-runs/package-plan', q))) }, [planKey, fetchPlan, run])
  const seen = useFresh<{ plan: PackagePlan; runs: Run[] }>(JSON.stringify([planKey, packCompare, packCompare === 'shared' && [p.compareFrom, p.compareTo]]))
  const viewPack = () => { const { fromDate, toDate } = body()
    return seen.load(async () => {
      const plan = await post<PackagePlan>('/report-runs/package-plan', JSON.parse(planKey))
      const runs = await Promise.all(plan.items.map(i => post<Run>('/report-runs', { definitionId: i.definitionId, fromDate, toDate,
        ...(packCompare === 'own' ? { compareFrom: i.compareFrom, compareTo: i.compareTo } : packCompare === 'shared' ? { compareFrom: p.compareFrom, compareTo: p.compareTo } : { compareFrom: null, compareTo: null }) })))
      return { plan, runs }
    }) }
  const shownPlan = seen.value?.plan ?? plan
  useResetOnChange(key, () => { setPickedCode(''); setInfo('') })
  const execute = () => load(() => post<Run>('/report-runs', body()))
  // oxlint-disable-next-line react-hooks/exhaustive-deps -- chạy một lần khi mở lại màn hoặc mở từ màn khác
  useEffect(() => { if (p.ran && p.definitionId) void run(execute) }, [])
  const picked = pickedCode ? result?.lines.find(l => l.code === pickedCode && hasValue(l)) ?? null : null
  const accounts = useFresh<ReportAccount[]>(p.toDate)
  const { load: fetchAccounts } = accounts
  useEffect(() => { if (pickedCode) void run(() => fetchAccounts(() => get<ReportAccount[]>(`/report-runs/accounts?asOf=${p.toDate}`))) }, [pickedCode, p.toDate, fetchAccounts, run])
  const byCode = new Map((accounts.value ?? []).map(a => [a.code, a]))
  return (
    <>
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok">{info}</div>}
      <section className="panel"><div className="form-row">
        <label style={{ flex: 1 }}>Mẫu <select value={p.definitionId} onChange={e => setP(x => ({ ...x, definitionId: e.target.value }))}>
          <option value="">—</option>{defs.map(d => <option key={d.id} value={d.id}>{d.code} v{d.version} – {d.name} ({statusVi(d)})</option>)}</select></label>
        <label>Từ ngày <input type="date" value={p.fromDate} onChange={e => setP(x => ({ ...x, fromDate: e.target.value }))} /></label>
        <label>Đến ngày <input type="date" value={p.toDate} onChange={e => setP(x => ({ ...x, toDate: e.target.value }))} /></label>
        <label><input type="checkbox" checked={p.compare} onChange={e => setP(x => ({ ...x, compare: e.target.checked }))} /> Cột so sánh</label>
        {p.compare && <>
          <label>Từ <input type="date" value={p.compareFrom} onChange={e => setP(x => ({ ...x, compareFrom: e.target.value }))} /></label>
          <label>Đến <input type="date" value={p.compareTo} onChange={e => setP(x => ({ ...x, compareTo: e.target.value }))} /></label></>}
        <button className="primary" disabled={busy || !p.definitionId} onClick={() => run(async () => { setInfo(''); setPickedCode(''); setP(x => ({ ...x, ran: true })); await execute() })}>Chạy</button>
        <button disabled={busy || !p.definitionId} title="Tìm tài khoản còn số dư mà mẫu bỏ sót hoặc lấy trùng, và khoản có hạn trả không khớp nhãn dài hạn" onClick={() => run(async () => { setInfo(''); await review.load(() => post<Review>('/report-runs/classification-review', body())) })}>Rà phân loại</button>
        <button disabled={busy || defs.length < 2} title="Chốt nhiều báo cáo cùng một mốc sổ; chỉ kế toán trưởng" onClick={() => setPack(pack ? null : [])}>Chốt trọn bộ…</button>
      </div>
      {notice && chosen && <div className="msg">{notice} <button onClick={() => onCompare(chosen.code)}>Xem chỗ khác nhau</button></div>}
      {pack && <div>
        <p className="muted">Chọn các báo cáo cho kỳ ở trên, bấm Xem trọn bộ, rồi chốt. Phần mềm so lại với số đang xem và lưu tất cả cùng một mốc sổ; sổ đã đổi, một báo cáo lỗi hoặc không cân thì không chốt báo cáo nào.</p>
        <div style={{ display: 'flex', flexWrap: 'wrap', gap: 12, margin: '6px 0' }}>{defs.map(d => <label key={d.id}><input type="checkbox" checked={pack.includes(d.id)}
          onChange={e => setPack(e.target.checked ? [...pack, d.id] : pack.filter(x => x !== d.id))} /> {d.code} v{d.version} ({statusVi(d)})</label>)}</div>
        {pack.length > 0 && <div className="form-row">
          {shownPlan && shownPlan.types.length > 0 && <label>Loại bộ <select value={packType} onChange={e => setPackType(e.target.value)}>
            <option value="">Theo mẫu đang chọn{shownPlan.official && !packType ? `: ${shownPlan.types.find(t => t.type === shownPlan.type)?.name ?? ''}` : ''}</option>
            {shownPlan.types.map(t => <option key={t.type} value={t.type}>{t.name} ({t.forms.join(', ')})</option>)}</select></label>}
          <label>Số so sánh <select value={packCompare} onChange={e => setPackCompare(e.target.value as PackCompare)}>
            <option value="own">Theo từng mẫu (đề xuất)</option><option value="shared">Một kỳ chung cho cả bộ</option><option value="none">Không lấy số so sánh</option></select></label>
          {packCompare === 'shared' && <><label>So sánh từ <input type="date" value={p.compareFrom} onChange={e => setP(x => ({ ...x, compareFrom: e.target.value }))} /></label>
            <label>So sánh đến <input type="date" value={p.compareTo} onChange={e => setP(x => ({ ...x, compareTo: e.target.value }))} /></label></>}
          <label><input type="checkbox" checked={toTax} onChange={e => setToTax(e.target.checked)} /> Bộ gửi cơ quan thuế</label></div>}
        {pack.length > 0 && shownPlan && <PlanPanel plan={shownPlan} compare={packCompare} />}
        <div className="form-row"><label style={{ flex: 1 }}>Ghi chú của bộ <input value={note} onChange={e => setNote(e.target.value)} /></label>
          <button disabled={busy || pack.length < 2} onClick={() => run(async () => { setInfo(''); await viewPack() })}>Xem trọn bộ</button>
          <button disabled={busy || !seen.ready} title="In cả bộ đang xem: báo cáo chính, bảng thuyết minh và phần lời" onClick={() => { const { plan, runs } = seen.value!
            setPrinting({ typeName: plan.types.find(t => t.type === plan.type)?.name ?? 'Bộ báo cáo', fromDate: p.fromDate, toDate: p.toDate, runs, narratives: plan.narratives, status: 'Bản xem trước, chưa chốt' }) }}>In trọn bộ</button>
          <button className="primary" disabled={busy || !seen.ready || seen.value!.plan.blocking.length > 0} title={!seen.ready ? 'Xem trọn bộ trước khi chốt' : seen.value!.plan.blocking.length > 0 ? 'Bộ còn lỗi thành phần, xem dòng đỏ ở trên' : undefined} onClick={() => run(async () => {
            const { fromDate, toDate } = body(), { plan, runs } = seen.value!
            const items = runs.map(x => ({ definitionId: x.definitionId, expectedHash: x.resultHash, compareFrom: x.compareFrom, compareTo: x.compareTo, ownCompare: true }))
            let r: { code: string; periodsLocked: boolean }[]
            try { r = await post('/report-runs/snapshots/package', { items, fromDate, toDate, compareFrom: null, compareTo: null, note, type: plan.official ? plan.type : null, toTaxOffice: toTax, expectedNarrativesHash: plan.narrativesHash }) }
            catch (e) { seen.clear(); throw e }   // số đang xem có thể đã cũ: bắt xem lại trước khi chốt lần nữa
            setPack(null); setInfo(`Đã chốt bộ ${r.map(x => x.code).join(', ')}.${plan.gaps.length ? ` Đây là bản nội bộ, còn ${plan.gaps.length} điểm thiếu.` : r.some(x => !x.periodsLocked) ? ' Kỳ chưa khóa sổ nên đây là bản nội bộ.' : ''} Xem ở tab ${TABS.snaps}.`); onSnapshot()
          })}>Chốt {pack.length} báo cáo</button></div>
        {seen.value?.runs.map(r => { const failed = r.checks.filter(c => !c.passed || c.comparePassed === false).length, broken = r.lines.filter(l => l.error).length
          return <details key={r.definitionId} open={failed + broken > 0}>
            <summary>{r.code} v{r.version} – {r.name}: {broken > 0 ? `${broken} chỉ tiêu lỗi` : failed > 0 ? `${failed} kiểm tra không đạt` : r.checks.length > 0 ? `đạt ${r.checks.length} kiểm tra` : 'không có kiểm tra'}</summary>
            <ResultTable r={r} /></details> })}
      </div>}
      {defs.length === 0 && <p className="muted">Chưa có mẫu nào — khai báo ở tab "Mẫu báo cáo".</p>}</section>
      {printing && <PackagePrint data={printing} onDone={() => setPrinting(null)} />}
      {review.value && <ReviewPanel r={review.value} />}
      {result && <section className="panel">
        <div className="toolbar">
          <ExportButton disabled={!ready} fileName={`${result.code}-${result.toDate}`} sheet={result.code} columns={exportColumns(result)} rows={exportRows(result)} title={result.name}
            subtitle={runPeriod(result)} warnings={[...runWarnings(result), 'Số chạy từ sổ hiện nay, chưa chốt.']} />
          <label style={{ flex: 1 }}>Ghi chú khi chốt <input value={note} onChange={e => setNote(e.target.value)} placeholder="VD: số liệu trình ban giám đốc quý 3" /></label>
          <button disabled={busy || !ready} title="Lưu nguyên kết quả này (kèm mã băm) — chỉ kế toán trưởng" onClick={() => run(async () => {
            const s = await post<{ id: string; sha256: string }>('/report-runs/snapshots', { ...body(), note, expectedHash: result.resultHash })
            setInfo(`Đã chốt số liệu (mã băm ${s.sha256.slice(0, 12)}…).`); onSnapshot()
          })}>Chốt số liệu</button>
        </div>
        <ResultTable r={result} onPick={l => hasValue(l) && setPickedCode(l.code)} picked={picked?.code} />
      </section>}
      {picked && <section className="panel">
        <h3>Chi tiết chỉ tiêu {picked.code} – {picked.name}{picked.value !== null && <>: {formatMoney(picked.value)}</>}</h3>
        <table className="grid"><thead><tr><th>Nguồn (TK, TK/đối ứng, chỉ tiêu)</th><th className="num">Số tiền</th></tr></thead>
          <tbody>{picked.contributions.map((c, i) => <tr key={i}><td>{c.source}{sourceAccounts(c.source, byCode).map(a =>
            <button key={a.id} className="link" style={{ marginLeft: 8 }} title={a.name} onClick={() => navStore.go?.('ledger', undefined, { ledger: { accountId: a.id, from: p.fromDate, to: p.toDate } })}>Sổ chi tiết {a.code}</button>)}</td>
            <td className="num">{formatMoney(c.amount)}</td></tr>)}</tbody></table>
        <p className="muted">Sổ chi tiết mở đúng tài khoản và kỳ này; quay lại Báo cáo theo mẫu thì báo cáo và chỉ tiêu đang xem được mở lại.</p>
      </section>}
    </>
  )
}

interface Review { asOf: string; applicable: boolean; unmapped: { accountCode: string; accountName: string; closing: string; taken: string; problem: string; message: string }[]
  maturity: { accountCode: string; source: string; party: string; amount: string; dueDate: string | null; expectedLongTerm: boolean }[] }

/** Chỉ nêu ra để kế toán xem; phần mềm không tự đổi nhãn hay công thức. */
function ReviewPanel({ r }: { r: Review }) {
  const clean = r.unmapped.length === 0 && r.maturity.length === 0
  return <section className="panel">
    <h3>Rà phân loại tại {formatDate(r.asOf)}</h3>
    {!r.applicable && <p className="muted">Mẫu này không lập theo số dư cuối kỳ nên không rà được tài khoản bỏ sót.</p>}
    {clean && <div className="msg ok">{r.applicable ? 'Mọi tài khoản còn số dư đều vào chỉ tiêu đúng một lần, và hạn trả khớp nhãn dài hạn.' : 'Hạn trả khớp nhãn dài hạn.'}</div>}
    {r.unmapped.length > 0 && <><h4>{r.unmapped.length} tài khoản chưa vào báo cáo đúng số dư</h4><div className="scroll"><table className="grid">
      <thead><tr><th>Tài khoản</th><th>Vấn đề</th><th className="num">Số dư (âm là dư Có)</th><th className="num">Đã vào chỉ tiêu</th></tr></thead>
      <tbody>{r.unmapped.map(u => <tr key={u.accountCode}><td>{u.accountCode} {u.accountName}</td><td>{u.message}</td><td className="num">{formatMoney(u.closing)}</td><td className="num">{formatMoney(u.taken)}</td></tr>)}</tbody></table></div>
      <p className="muted">Kiểm tra lại công thức của mẫu, hoặc kết chuyển doanh thu, chi phí nếu chưa làm.</p></>}
    {r.maturity.length > 0 && <><h4>{r.maturity.length} khoản có hạn trả không khớp nhãn dài hạn (DH) của tài khoản</h4><div className="scroll"><table className="grid">
      <thead><tr><th>Tài khoản</th><th>Nguồn</th><th>Đối tượng</th><th>Đến hạn</th><th className="num">Số tiền</th><th>Cần xem</th></tr></thead>
      <tbody>{r.maturity.map((m, i) => <tr key={i}><td>{m.accountCode}</td><td>{m.source}</td><td>{m.party}</td><td>{formatDate(m.dueDate)}</td><td className="num">{formatMoney(m.amount)}</td>
        <td>{m.expectedLongTerm ? 'Đến hạn sau 12 tháng, đang nằm ở ngắn hạn' : 'Đến hạn trong 12 tháng, đang nằm ở dài hạn'}</td></tr>)}</tbody></table></div></>}
  </section>
}

function download(name: string, text: string) {
  const url = URL.createObjectURL(new Blob([text], { type: 'application/json' }))
  const a = document.createElement('a'); a.href = url; a.download = name; document.body.appendChild(a); a.click(); a.remove()
  setTimeout(() => URL.revokeObjectURL(url), 1000)
}

function Definitions({ defs, updates, onCompare, reload, onEdit }: { defs: DefInfo[]; updates: FormUpdate[]; onCompare: (code: string) => void; reload: () => void; onEdit: (d: DefInput) => void }) {
  const [verifying, setVerifying] = useState<DefInfo | null>(null)
  const [note, setNote] = useState('')
  const [info, setInfo] = useState('')
  const [library, setLibrary] = useState(false)
  const { busy, error, run } = useAction()
  const verify = () => {
    if (!verifying || !note.trim() || busy) return
    const d = verifying
    void run(async () => { await post(`/report-definitions/${d.id}/verify`, { note: note.trim() }); setVerifying(null); setInfo(`Đã xác minh ${d.code} phiên bản ${d.version}.`); reload() })
  }
  return (
    <>
      {!verifying && <ErrorBox error={error} />}
      {info && !error && <div className="msg ok">{info}</div>}
      <section className="panel">
        <div className="toolbar">
          <button className="primary" onClick={() => onEdit(EMPTY_FORM)}>Mẫu mới</button>
          <button disabled={busy} onClick={() => setLibrary(x => !x)}>Nạp bộ mẫu đi kèm…</button>
          <label>Nhập mẫu từ tệp JSON <input type="file" accept=".json" onChange={e => {
            const f = e.target.files?.[0]; e.target.value = ''
            if (f) run(async () => { const d = JSON.parse(await f.text()) as DefInput; onEdit({ ...EMPTY_FORM, ...d, checks: d.checks ?? [] }) })
          }} /></label>
        </div>
        {library && <LibraryPanel onLoaded={text => { setInfo(text); reload() }} />}
        <div className="scroll"><table className="grid"><thead><tr><th>Mã</th><th>Phiên bản</th><th>Tên</th><th>Nhóm</th><th>Chỉ tiêu</th><th>Đã chốt</th><th>Trạng thái</th><th /></tr></thead>
          <tbody>{defs.map(d => { const update = rowUpdate(updates, d); return <tr key={d.id}>
            <td>{d.code}</td><td>{d.version}</td><td style={{ whiteSpace: 'normal' }}>{d.name}{d.legalReference && <div className="muted">{plainSource(d.legalReference)}</div>}
              {update && update.state !== 'Pending' && <div className="form-row"><strong>{update.state === 'Newer' ? 'Có bản mới' : 'Khác bản đi kèm'}</strong>
                <button aria-label={`Xem bản mới của ${d.code}`} onClick={() => { setInfo(''); onCompare(d.code) }}>Xem chỗ khác nhau</button></div>}</td><td>{d.category}</td>
            <td>{d.lineCount}</td><td>{d.snapshots}</td>
            <td>{d.status === 'Verified' ? <span title={d.verificationNote ?? ''}>Đã xác minh {formatDate(localDay(d.verifiedAt))}</span>
              : <div className="form-row"><span className="muted">Nháp</span>
                <button disabled={busy} aria-label={`Xác minh ${d.code} v${d.version}`} onClick={() => { setInfo(''); setNote(''); setVerifying(d) }}>Xác minh…</button></div>}</td>
            <td><div className="form-row">
              <button onClick={() => run(async () => onEdit(withoutGazette(await get<DefInput>(`/report-definitions/${d.id}`))))}>{d.status === 'Verified' ? 'Tạo phiên bản mới' : 'Sửa'}</button>
              <button onClick={() => run(async () => download(`${d.code}-v${d.version}.json`, JSON.stringify(await get<DefInput>(`/report-definitions/${d.id}`), null, 2)))}>Xuất JSON</button>
              {d.status === 'Draft' && d.snapshots === 0 && <button disabled={busy} onClick={() => run(async () => {
                await post(`/report-definitions/${d.id}/discard`); setInfo(`Đã xóa bản nháp ${d.code} v${d.version}.`); reload()
              })}>Xóa nháp</button>}</div></td></tr> })}</tbody></table></div>
        <p className="muted">Bộ mẫu đi kèm (TT 99/2025, TT 133/2016) nạp vào là bản nháp; chỉ dùng chính thức sau khi có người đối chiếu văn bản gốc và xác minh.
          Người xác minh phải khác người soạn; mẫu đã xác minh không sửa được — sửa thì tạo phiên bản mới.</p>
      </section>
      {verifying && <Modal title={`Xác minh mẫu ${verifying.code} phiên bản ${verifying.version}`} busy={busy} onClose={() => setVerifying(null)} onSubmit={verify}
        footer={<><button disabled={busy} onClick={() => setVerifying(null)}>Đóng</button><button className="primary" disabled={busy || !note.trim()} onClick={verify}>{busy ? 'Đang ghi…' : 'Xác minh'}</button></>}>
        <ErrorBox error={error} />
        <p><strong>{verifying.name}</strong> · {verifying.category} · {verifying.lineCount} chỉ tiêu{verifying.legalReference && <span className="muted"> · {plainSource(verifying.legalReference)}</span>}</p>
        <p className="muted">Sau khi xác minh, mẫu này không sửa được nữa; muốn sửa phải tạo phiên bản mới. Người xác minh phải khác người soạn, trừ khi công ty đã cho một người vừa lập vừa duyệt.</p>
        <label>Đã đối chiếu với văn bản hoặc số liệu nào, ai chịu trách nhiệm
          <textarea rows={3} aria-label={`Nội dung xác minh ${verifying.code}`} value={note} onChange={e => setNote(e.target.value)} /></label>
      </Modal>}
    </>
  )
}

const DUTY_VI = { Required: 'Bắt buộc', Encouraged: 'Khuyến khích', WhenRequested: 'Khi gửi cơ quan thuế' }

/** Bộ mẫu đi kèm phần mềm, theo chế độ của năm tài chính chứa ngày đã chọn. Mẫu công ty đã có thì giữ nguyên. */
function LibraryPanel({ onLoaded }: { onLoaded: (text: string) => void }) {
  const [date, setDate] = useState(today)
  const [picked, setPicked] = useState<string[]>([])
  const { busy, error, run } = useAction()
  const { value: lib, ready, load: fetchLib } = useFresh<Library>(date)
  const load = useCallback(() => run(() => fetchLib(() => get<Library>(`/report-library?date=${date}`))), [run, fetchLib, date])
  useEffect(() => { load() }, [load])
  const [check, setCheck] = useState<{ regime: string; blocking: string[]; missing: string[]; hints: string[] } | null>(null)
  useResetOnChange(date, () => { setPicked([]); setCheck(null) })
  useResetOnChange(picked.join(','), () => setCheck(null))
  const free = lib?.forms.filter(f => f.loaded === null) ?? []
  /** Bộ báo cáo của năm gồm các mẫu công ty đã có và các mẫu đang chọn nạp: còn thiếu mẫu bắt buộc nào, mẫu nào chọn trùng. Chỉ đọc, không nạp gì. */
  const checkPackage = () => run(async () => {
    const codes = [...new Set([...(lib?.forms.filter(f => f.loaded !== null).map(f => f.code) ?? []), ...picked])]
    setCheck(await post<{ regime: string; blocking: string[]; missing: string[]; hints: string[] }>('/report-library/package-check', { date, codes }))
  })
  return <section className="panel">
    <ErrorBox error={error} />
    <div className="form-row"><label>Bộ mẫu cho năm có ngày <input type="date" value={date} onChange={e => setDate(e.target.value)} /></label>
      {lib && <span>Chế độ: <b>{lib.regimeName}</b>{!lib.regimeVerified && ' (CHƯA xác minh)'}</span>}
      <button disabled={busy || !ready || free.length === 0} onClick={() => setPicked(free.filter(f => !f.notGoingConcern).map(f => f.code))}>Chọn các mẫu chưa có</button>
      <button className="primary" disabled={busy || !ready || picked.length === 0} onClick={() => run(async () => {
        const r = await post<{ created: string[]; skipped: string[] }>('/report-library/load', { date, codes: picked })
        setPicked([]); onLoaded(`Đã nạp ${r.created.length} mẫu ở trạng thái nháp${r.skipped.length ? `; giữ nguyên ${r.skipped.join(', ')} đã có` : ''}. Đối chiếu văn bản gốc rồi xác minh từng mẫu.`); await load()
      })}>Nạp {picked.length} mẫu</button>
      <button disabled={busy || !ready || !lib || lib.forms.length === 0} title="Xem bộ báo cáo năm (mẫu đã có cùng mẫu đang chọn) còn thiếu mẫu nào; không nạp, không sửa gì" onClick={checkPackage}>Kiểm tra bộ báo cáo</button></div>
    {check && <div aria-label="Kết quả kiểm tra bộ báo cáo">
      {check.blocking.map((t, i) => <div key={i} className="msg error">{t}</div>)}
      {check.missing.length > 0 && <div className="msg"><b>Còn thiếu ({check.missing.length}):</b><ul style={{ margin: '4px 0' }}>{check.missing.map((t, i) => <li key={i}>{t}</li>)}</ul></div>}
      {check.hints.length > 0 && <p className="muted">Có thể lập thêm: {check.hints.join('; ')}.</p>}
      {check.blocking.length === 0 && check.missing.length === 0 && <div className="msg ok">Không thấy mẫu bắt buộc nào còn thiếu.</div>}
    </div>}
    {lib?.message && <p className="muted">{lib.message}</p>}
    {lib && lib.forms.length > 0 && <div className="scroll"><table className="grid"><thead><tr><th /><th>Mã</th><th>Tên</th><th>Mức</th><th>Công ty đang có</th></tr></thead>
      <tbody>{lib.forms.map(f => <tr key={f.code}><td><input type="checkbox" aria-label={`Chọn mẫu ${f.code}`} disabled={f.loaded !== null} checked={picked.includes(f.code)} onChange={e => setPicked(x => (e.target.checked ? [...x, f.code] : x.filter(c => c !== f.code)))} /></td>
        <td>{f.code}</td><td style={{ whiteSpace: 'normal' }}>{f.name}{f.legalReference && <div className="muted">{plainSource(f.legalReference)}</div>}</td>
        <td>{f.notGoingConcern ? 'Khi không hoạt động liên tục' : DUTY_VI[f.duty]}{f.choice && !f.notGoingConcern && <div className="muted">chọn một mẫu {f.choice}</div>}</td>
        <td>{f.loaded === null ? '' : `v${f.loaded} (${statusVi({ status: f.loadedStatus ?? 'Draft' })})`}</td></tr>)}</tbody></table></div>}
  </section>
}

/** Thành phần của bộ đang chọn: lỗi phải sửa, điểm còn thiếu, kỳ so sánh từng mẫu và phần lời sẽ đi cùng. Không thay cho việc kế toán trưởng rà soát. */
function PlanPanel({ plan, compare }: { plan: PackagePlan; compare: PackCompare }) {
  return <>
    {plan.blocking.map((t, i) => <div key={i} className="msg error">{t}</div>)}
    {plan.gaps.length > 0 && <div className="msg"><b>Còn thiếu ({plan.gaps.length}), chỉ chốt được làm bản nội bộ:</b><ul style={{ margin: '4px 0' }}>{plan.gaps.map((t, i) => <li key={i}>{t}</li>)}</ul></div>}
    {plan.hints.length > 0 && <p className="muted">Có thể lập thêm: {plan.hints.join('; ')}.</p>}
    {compare === 'own' && <div className="scroll"><table className="grid"><thead><tr><th>Mẫu</th><th>Kỳ so sánh</th><th>Lý do</th></tr></thead>
      <tbody>{plan.items.map(i => <tr key={i.definitionId}><td>{i.code}</td><td>{i.compareTo ? `${formatDate(i.compareFrom)} → ${formatDate(i.compareTo)}` : 'Không có'}</td><td>{i.reason}</td></tr>)}</tbody></table></div>}
    {plan.narratives.length > 0 && <details><summary>Phần lời thuyết minh đi cùng bộ: {plan.narratives.length} mục</summary><NarrativeList items={plan.narratives} /></details>}
  </>
}

const NarrativeList = ({ items }: { items: PackageNarrative[] }) => <>{items.map(n => <div key={n.id} style={{ margin: '8px 0' }}>
  <b>{n.section}. {n.title}</b> <span className="muted">phiên bản {n.version}, {n.status === 'Approved' ? 'đã duyệt' : 'chưa duyệt'}{n.responsiblePerson ? `, ${n.responsiblePerson}` : ''}{n.sourceReference ? `, nguồn: ${n.sourceReference}` : ''}</span>
  <div style={{ whiteSpace: 'pre-wrap' }}>{n.content || '(chưa có nội dung)'}</div></div>)}</>

/** Bản chốt chỉ là số chính thức của công ty khi mẫu đã xác minh và kỳ đã khóa; mọi trường hợp khác là bản nội bộ. Không có nghĩa là đã nộp. */
const snapshotKind = (s: SnapshotInfo) => (s.definitionVerified && s.periodsLocked ? 'Chốt sau khóa sổ, mẫu đã xác minh' : `Bản nội bộ (${[!s.periodsLocked && 'kỳ chưa khóa lúc chốt', !s.definitionVerified && 'mẫu chưa xác minh'].filter(Boolean).join(', ')})`)

function Snapshots() {
  const [list, setList] = useState<SnapshotInfo[]>([])
  const [shown, setShown] = useState<{ run: Run; hashValid: boolean; info: SnapshotInfo } | null>(null)
  const { busy, error, run } = useAction()
  const [packs, setPacks] = useState<PackageInfo[]>([])
  const [printing, setPrinting] = useState<PrintedPackage | null>(null)
  const [issuing, setIssuing] = useState<string | null>(null)
  const [info, setInfo] = useState('')
  /** In đúng số đã chốt, không chạy lại báo cáo. Một mẫu hoặc phần lời không khớp mã băm thì không in. */
  const printPack = (k: PackageInfo) => run(async () => {
    const parts = await Promise.all(list.filter(s => s.packageId === k.id).map(s => get<{ run: Run; hashValid: boolean }>(`/report-runs/snapshots/${s.id}`)))
    if (!k.narrativesIntact || parts.some(x => !x.hashValid)) throw new Error('Mã băm của bộ không khớp nên không in. Kiểm tra lại dữ liệu của bộ này.')
    const verified = parts.every(x => x.run.verified)
    setPrinting({ typeName: k.typeName, fromDate: k.fromDate, toDate: k.toDate, runs: parts.map(x => x.run), narratives: k.narratives,
      status: k.issue ? `Bản phát hành lần ${k.issue.issueNo}, lúc ${formatDateTime(k.issue.issuedAt)}${k.issue.inForce ? '' : ', đã có bản thay thế'}` : k.gaps.length > 0 || !verified ? `Bản nội bộ, chốt lúc ${formatDateTime(k.createdAt)}` : `Chốt lúc ${formatDateTime(k.createdAt)}` })
  })
  const load = useCallback(async () => { const [l, k] = await Promise.all([get<SnapshotInfo[]>('/report-runs/snapshots'), get<PackageInfo[]>('/report-runs/packages')]); setList(l); setPacks(k) }, [])
  useEffect(() => { void run(load) }, [run, load])
  return (
    <>
      <ErrorBox error={error} />
      {printing && <PackagePrint data={printing} onDone={() => setPrinting(null)} />}
      {info && <div className="msg ok">{info}</div>}
      {packs.length > 0 && <section className="panel"><h3>Bộ báo cáo đã chốt</h3>
        {packs.map(k => <details key={k.id}><summary>Bộ {k.id.slice(-6)}: {k.typeName}{k.toTaxOffice ? ', gửi cơ quan thuế' : ''}, kỳ {formatDate(k.fromDate)} → {formatDate(k.toDate)}{k.issue ? `, ĐÃ PHÁT HÀNH lần ${k.issue.issueNo}${k.issue.inForce ? '' : ' (đã thay thế)'}` : k.gaps.length > 0 ? `, bản nội bộ còn ${k.gaps.length} điểm thiếu` : ', bản nội bộ'}{k.narrativesChanged ? ', phần lời đã sửa sau khi chốt' : ''}</summary>
          <p className="muted">{k.regime} · chốt bởi {k.createdBy} lúc {formatDateTime(k.createdAt)}{k.note ? ` · ${k.note}` : ''} · mẫu: {list.filter(s => s.packageId === k.id).map(s => s.definitionCode).join(', ')}</p>
          <div className="toolbar"><button disabled={busy} onClick={() => printPack(k)}>In trọn bộ</button>
            {!k.issue && issuing !== k.id && <button disabled={busy} title="Chỉ người có quyền khóa kỳ" onClick={() => { setInfo(''); setIssuing(k.id) }}>Phát hành chính thức…</button>}</div>
          {k.issue && <IssueInfo issue={k.issue} />}
          {issuing === k.id && <IssuePanel packageId={k.id} onClose={() => setIssuing(null)} onDone={text => { setIssuing(null); setInfo(text); void run(load) }} />}
          {!k.narrativesIntact && <div className="msg error">Mã băm phần lời không khớp: dữ liệu đã bị thay đổi sau khi chốt.</div>}
          {k.narrativesChanged && <div className="msg">Phần lời của kỳ này đã được sửa hoặc duyệt lại sau khi chốt. Bản trong bộ vẫn giữ nguyên; muốn dùng bản mới thì chốt bộ mới.</div>}
          {k.gaps.length > 0 && <ul>{k.gaps.map((g, i) => <li key={i}>{g}</li>)}</ul>}
          {k.narratives.length > 0 ? <NarrativeList items={k.narratives} /> : <p className="muted">Bộ này chốt khi chưa có phần lời.</p>}</details>)}</section>}
      <section className="panel"><div className="scroll"><table className="grid">
        <thead><tr><th>Thời điểm chốt</th><th>Mẫu</th><th>Kỳ</th><th>Tính chất</th><th>Người chốt</th><th>Ghi chú</th><th>Mã băm</th><th /></tr></thead>
        <tbody>{list.map(s => <tr key={s.id}><td>{formatDateTime(s.createdAt)}</td>
          <td>{s.definitionCode} v{s.definitionVersion}{s.definitionVerified ? '' : ' (chưa xác minh)'}</td>
          <td>{formatDate(s.fromDate)} → {formatDate(s.toDate)}{s.compareFrom && <div className="muted">so sánh {formatDate(s.compareFrom)} → {formatDate(s.compareTo)}</div>}</td>
          <td style={{ whiteSpace: 'normal' }}>{snapshotKind(s)}{s.packageId && <div className="muted">Bộ {s.packageId.slice(-6)}</div>}{s.booksChanged && <div style={{ color: 'var(--danger)' }}>Sổ có bút toán ghi thêm sau khi chốt</div>}</td>
          <td>{s.createdBy}</td><td>{s.note}</td><td><code>{s.sha256.slice(0, 12)}…</code></td>
          <td><button onClick={() => run(async () => setShown(await get(`/report-runs/snapshots/${s.id}`)))}>Xem</button></td></tr>)}</tbody></table></div>
        {list.length === 0 && <p className="muted">Chưa chốt kết quả nào.</p>}</section>
      {shown && <section className="panel">
        <div className={shown.hashValid ? 'msg ok' : 'msg error'}>{shown.hashValid ? 'Mã băm khớp — nội dung đúng như lúc chốt.' : 'MÃ BĂM KHÔNG KHỚP — dữ liệu đã bị thay đổi sau khi chốt!'}
          {' '}Chốt bởi {shown.info.createdBy} lúc {formatDateTime(shown.info.createdAt)}. {snapshotKind(shown.info)}.{shown.info.booksChanged ? ' Sổ đã có bút toán ghi thêm vào kỳ này sau khi chốt.' : ''}</div>
        <div className="toolbar"><ExportButton fileName={`${shown.run.code}-${shown.run.toDate}`} status={`chot-${shown.info.sha256.slice(0, 8)}`} sheet={shown.run.code} title={shown.run.name} company={shown.run.companyName} subtitle={runPeriod(shown.run)}
          warnings={[...(shown.hashValid ? [] : ['Mã băm KHÔNG khớp, dữ liệu đã bị thay đổi sau khi chốt.']), `${snapshotKind(shown.info)}, chốt lúc ${formatDateTime(shown.info.createdAt)}.`, ...(shown.info.booksChanged ? ['Sổ có bút toán ghi thêm vào kỳ này sau khi chốt.'] : []), ...runWarnings(shown.run)]}
          columns={exportColumns(shown.run)} rows={exportRows(shown.run)} /></div>
        <ResultTable r={shown.run} />
      </section>}
    </>
  )
}
