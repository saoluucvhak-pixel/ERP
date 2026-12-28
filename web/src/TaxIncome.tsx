import { useCallback, useEffect, useState } from 'react'
import { get, post, type Partner } from './api'
import { askForm, askText } from './ask'
import { ErrorBox, ExportButton, Modal, PartnerSelect } from './common'
import { useAction, useCatalog } from './hooks'
import { useFresh } from './fresh'
import { addMoney, formatDate, formatMoney, parseMoney, today } from './money'
import { MoneyInput } from './MoneyInput'
import { hasPermission, usePermissions } from './perms'
import { CitExtras } from './TaxCitExtras'
import { CitSuggestionsPanel } from './TaxCitSuggestions'
import { INCOME_KIND, isRelief, mayTax, TAX_FORMS, taxPeriods } from './taxlib'

const thisYear = () => Number(today().slice(0, 4))
const YearSelect = ({ value, onChange }: { value: number; onChange: (y: number) => void }) => <label>Năm<select value={value} onChange={e => onChange(Number(e.target.value))}>{[1, 0, -1, -2, -3, -4, -5].map(d => thisYear() + d).map(y => <option key={y}>{y}</option>)}</select></label>
const money = (v: string | null) => v === null ? 'chưa có' : formatMoney(v)
const isAmount = (v: string) => { const m = parseMoney(v); return m && m !== '0' && !m.includes('.') ? null : 'Nhập số tiền lớn hơn 0, không có số lẻ.' }

// ---------------- TNDN ----------------

const ADJUSTMENTS: [string, string][] = [['B2', 'Điều chỉnh tăng doanh thu'], ['B3', 'Chi phí của phần doanh thu điều chỉnh giảm'], ['B4', 'Chi phí không được trừ'], ['B5', 'Thuế thu nhập đã nộp ở nước ngoài'], ['B6', 'Điều chỉnh tăng lợi nhuận do giao dịch liên kết'], ['B7', 'Khoản khác làm tăng'],
  ['B9', 'Giảm doanh thu đã tính thuế năm trước'], ['B10', 'Chi phí của phần doanh thu điều chỉnh tăng'], ['B11', 'Chi phí lãi vay không được trừ kỳ trước chuyển sang'], ['B12', 'Khoản khác làm giảm'], ['C2', 'Thu nhập miễn thuế']]
interface Adjustment { id: string; indicator: string; amount: string; description: string; legalBasis: string; evidence: string | null }
interface Loss { id: string; lossYear: number; amount: string; used: string; remaining: string; lastUseYear: number; reference: string; uses: { id: string; year: number; amount: string }[]; suggested: string | null }
interface Worksheet { year: number; accountingProfit: string | null; profitNote: string; adjustments: Adjustment[]; losses: Loss[]; incomeBeforeLoss: string | null
  provisional: { finalTax: string | null; paidInTime: string; paidTotal: string; countedThrough: string; required: string | null; shortfall: string | null; note: string } }

/** Từ lợi nhuận kế toán sang thu nhập tính thuế, theo dõi lỗ và mức tạm nộp. Thuế TNDN quý chỉ tạm nộp, không có tờ khai quý. */
export function CitView() {
  usePermissions()
  const [year, setYear] = useState(thisYear)
  const [adding, setAdding] = useState(false)
  const { value: w, load } = useFresh<Worksheet>(String(year))
  const { busy, error, run } = useAction()
  const reload = useCallback(() => run(() => load(() => get(`/tax/cit/${year}`))), [run, load, year])
  useEffect(() => { reload() }, [reload])
  const may = mayTax('tax.prepare', hasPermission)
  const send = (path: string, body: object) => run(async () => { await post(path, body); await reload() }, { exclusive: true })
  const cancel = async (kind: string, id: string) => { const reason = await askText('Lý do hủy'); if (reason) send(`/tax/cit/${kind}/${id}/void`, { reason }) }
  return <>
    <div className="toolbar"><YearSelect value={year} onChange={setYear} />
      {may && <><button disabled={busy || !w} onClick={() => setAdding(true)}>Thêm khoản điều chỉnh</button>
        <button disabled={busy} onClick={async () => { const a = await askForm({ title: 'Khai số lỗ của một năm', fields: [{ key: 'y', label: 'Năm phát sinh lỗ', initial: String(year - 1), check: v => /^20\d\d$/.test(v) ? null : 'Ghi năm bốn chữ số.' }, { key: 'm', label: 'Số lỗ', type: 'money', check: isAmount }, { key: 'r', label: 'Chứng cứ (tờ khai quyết toán, biên bản)' }] })
          if (a) send('/tax/cit/losses', { lossYear: Number(a.y), amount: parseMoney(a.m), reference: a.r }) }}>Khai số lỗ năm trước</button></>}
    </div>
    <ErrorBox error={error} />
    {w && <>
      <section className="panel"><div>Lợi nhuận kế toán trước thuế năm {w.year}: <b>{money(w.accountingProfit)}</b> <span className="muted">{w.profitNote}</span></div>
        <div>Thu nhập trước khi chuyển lỗ (chưa tách bất động sản): <b>{money(w.incomeBeforeLoss)}</b></div></section>
      <section className="panel"><h3>Khoản điều chỉnh</h3>{w.adjustments.length === 0 ? <p className="muted">Chưa có khoản nào.</p> : <div className="scroll"><table className="grid"><thead><tr><th>Chỉ tiêu</th><th>Nội dung</th><th className="num">Số tiền</th><th>Căn cứ, chứng cứ</th><th /></tr></thead>
        <tbody>{w.adjustments.map(a => <tr key={a.id}><td>[{a.indicator}]</td><td style={{ whiteSpace: 'normal' }}>{a.description}</td><td className="num">{formatMoney(a.amount)}</td><td style={{ whiteSpace: 'normal' }}>{a.legalBasis}{a.evidence && <div className="muted">{a.evidence}</div>}</td>
          <td>{may && <button disabled={busy} onClick={() => cancel('adjustment', a.id)}>Hủy dòng…</button>}</td></tr>)}</tbody></table></div>}</section>
      <section className="panel"><h3>Lỗ được chuyển</h3><p className="muted">Lỗ chuyển liên tục không quá 5 năm kể từ năm sau năm phát sinh lỗ. Phần mềm đề xuất năm cũ trước; người lập quyết định số chuyển.</p>
        {w.losses.some(l => l.suggested !== null && l.suggested !== '0') && <div className="msg">Còn {formatMoney(addMoney(w.losses.map(l => l.suggested ?? '0')))} lỗ chưa chuyển trong khi năm {w.year} vẫn còn thu nhập. Quy định yêu cầu chuyển toàn bộ và liên tục; phần quá 5 năm không được chuyển nữa.</div>}
        {w.losses.length > 0 && <div className="scroll"><table className="grid"><thead><tr><th>Năm lỗ</th><th className="num">Số lỗ</th><th className="num">Đã chuyển</th><th className="num">Còn lại</th><th>Hạn dùng</th><th>Chứng cứ</th><th className="num">Đề xuất cho {w.year}</th><th /></tr></thead>
          <tbody>{w.losses.map(l => <tr key={l.id}><td>{l.lossYear}</td><td className="num">{formatMoney(l.amount)}</td><td className="num">{formatMoney(l.used)}{l.uses.map(u => <div key={u.id} className="muted">{u.year}: {formatMoney(u.amount)} {may && <button className="link" disabled={busy} onClick={() => cancel('use', u.id)}>hủy</button>}</div>)}</td>
            <td className="num">{formatMoney(l.remaining)}</td><td>hết năm {l.lastUseYear}</td><td style={{ whiteSpace: 'normal' }}>{l.reference}</td><td className="num">{money(l.suggested)}</td>
            <td>{may && <div className="form-row"><button disabled={busy || l.lastUseYear < w.year || l.lossYear >= w.year || l.remaining === '0'} onClick={async () => { const m = await askText(`Số lỗ năm ${l.lossYear} chuyển vào năm ${w.year}`, l.suggested === null || l.suggested === '0' ? '' : formatMoney(l.suggested), { type: 'money', check: isAmount }); if (m) send('/tax/cit/loss-uses', { lossId: l.id, year: w.year, amount: parseMoney(m) }) }}>Chuyển vào {w.year}…</button>
              {l.uses.length === 0 && <button disabled={busy} onClick={() => cancel('loss', l.id)}>Hủy số lỗ…</button>}</div>}</td></tr>)}</tbody></table></div>}</section>
      <section className="panel"><h3>Tạm nộp trong năm</h3><p className="muted">Thuế TNDN quý chỉ tạm nộp, không lập tờ khai quý. Số đã nộp lấy từ sổ nghĩa vụ thuế.</p>
        <div>Đã nộp đến {formatDate(w.provisional.countedThrough)}: <b>{formatMoney(w.provisional.paidInTime)}</b> (tổng đã nộp cho năm: {formatMoney(w.provisional.paidTotal)})</div>
        <div>Mức 80% của số phải nộp theo quyết toán: <b>{money(w.provisional.required)}</b>{w.provisional.shortfall !== null && w.provisional.shortfall !== '0' && <span style={{ color: 'var(--danger)' }}> · còn thiếu {formatMoney(w.provisional.shortfall)}</span>}</div>
        <div className="muted">{w.provisional.note}</div></section>
    </>}
    <CitSuggestionsPanel year={year} onAdded={reload} />
    <CitExtras year={year} />
    {adding && <AdjustmentModal year={year} onClose={() => setAdding(false)} onSaved={() => { setAdding(false); reload() }} />}
  </>
}

function AdjustmentModal({ year, onClose, onSaved }: { year: number; onClose: () => void; onSaved: () => void }) {
  const [f, setF] = useState({ indicator: 'B4', amount: '', description: '', legalBasis: '', evidence: '' })
  const { busy, error, run } = useAction()
  const ready = isAmount(f.amount) === null && !!f.description.trim() && !!f.legalBasis.trim()
  const save = () => { if (ready) void run(async () => { await post('/tax/cit/adjustments', { ...f, year, amount: parseMoney(f.amount), evidence: f.evidence || null }); onSaved() }, { exclusive: true }) }
  return <Modal title={`Khoản điều chỉnh thuế TNDN năm ${year}`} busy={busy} onClose={onClose} onSubmit={ready ? save : undefined} footer={<><button disabled={busy} onClick={onClose}>Đóng</button><button className="primary" disabled={!ready || busy} onClick={save}>Lưu</button></>}>
    <ErrorBox error={error} /><div className="form-grid">
      <label>Chỉ tiêu nhận số<select value={f.indicator} onChange={e => setF({ ...f, indicator: e.target.value })}>{ADJUSTMENTS.map(([c, t]) => <option key={c} value={c}>[{c}] {t}</option>)}</select></label>
      <label>Số tiền<MoneyInput value={f.amount} onChange={e => setF({ ...f, amount: e.target.value })} /></label>
      <label>Nội dung<input value={f.description} maxLength={500} onChange={e => setF({ ...f, description: e.target.value })} /></label>
      <label>Căn cứ pháp lý<input value={f.legalBasis} maxLength={500} onChange={e => setF({ ...f, legalBasis: e.target.value })} /></label>
      <label>Chứng cứ<input value={f.evidence} maxLength={500} onChange={e => setF({ ...f, evidence: e.target.value })} /></label></div></Modal>
}

// ---------------- TNCN ----------------

interface Person { employeeId: string; code: string; name: string; resident: boolean | null; hasContract: boolean; income: string; exempt: string; insurance: string; taxWithheld: string; base: string | null; unpaidIncome: string; charity: string; pension: string }
interface YearRow { employeeId: string; code: string; name: string; income: string; priorIncome: string; insurance: string; dependantMonths: number; deduction: string; taxableIncome: string; taxDue: string; withheld: string; priorWithheld: string; difference: string; smallExempt: boolean; charity: string; pension: string }
interface Records { profiles: { id: string; code: string; name: string; effectiveFrom: string; effectiveTo: string | null; resident: boolean; hasContract: boolean; authorizesSettlement: boolean; taxCode: string | null }[]
  dependants: { id: string; code: string; name: string; fullName: string; relationship: string; taxCode: string | null; effectiveFrom: string; effectiveTo: string | null }[]
  items: { id: string; code: string; name: string; kind: string; paidDate: string; amount: string; insurance: string; taxWithheld: string; description: string; legalBasis: string | null }[] }

/** Thuế TNCN theo ngày trả thu nhập, từng người. Chỉ hiện với người có quyền xem dữ liệu lương. */
export function PitView() {
  const [year, setYear] = useState(thisYear), [picked, setPicked] = useState('M1')
  const [part, setPart] = useState<'period' | 'year' | 'records'>('period')
  const periods = taxPeriods(year, TAX_FORMS[0].yearly), period = periods.find(p => p.value === picked) ?? periods[0]
  return <>
    <div className="toolbar"><YearSelect value={year} onChange={setYear} />
      {part === 'period' && <label>Kỳ trả thu nhập<select value={period.value} onChange={e => setPicked(e.target.value)}>{periods.map(p => <option key={p.value} value={p.value}>{p.label}</option>)}</select></label>}
      {([['period', 'Theo kỳ'], ['year', 'Quyết toán năm'], ['records', 'Hồ sơ người lao động']] as const).map(([k, t]) => <button key={k} className={part === k ? 'primary' : ''} onClick={() => setPart(k)}>{t}</button>)}</div>
    {part === 'period' && <PeriodTable from={period.from} to={period.to} label={period.label} />}
    {part === 'year' && <YearTable year={year} />}
    {part === 'records' && <RecordsView />}
  </>
}

function PeriodTable({ from, to, label }: { from: string; to: string; label: string }) {
  const { value, ready, load } = useFresh<{ people: Person[]; issues: string[] }>(`${from}|${to}`)
  const { error, run } = useAction()
  useEffect(() => { run(() => load(() => get(`/tax/pit/period?from=${from}&to=${to}`))) }, [run, load, from, to])
  const rows = value?.people ?? []
  return <><ErrorBox error={error} /><p className="muted">Tính theo ngày trả tiền. Bảng lương trả nhiều đợt được chia theo số đã trả; lương chưa trả chưa vào kỳ.</p>
    {value?.issues.map(i => <div key={i} className="msg error">{i}</div>)}
    <div className="toolbar"><ExportButton fileName={`TNCN_${from}_${to}`} sheet="TNCN theo kỳ" sensitive title="Thuế thu nhập cá nhân theo kỳ trả" subtitle={`${label}. Bảng tính đối chiếu, chưa dùng để nộp`} disabled={!ready}
      columns={[{ header: 'Mã' }, { header: 'Họ tên', width: 28 }, { header: 'Cư trú' }, ...['Thu nhập chịu thuế', 'Miễn thuế', 'Bảo hiểm', 'Từ thiện, nhân đạo', 'Hưu trí tự nguyện', 'Thu nhập tính thuế', 'Thuế đã khấu trừ', 'Chưa trả'].map(header => ({ header, numeric: true }))]}
      rows={rows.map(p => [p.code, p.name, p.resident === null ? 'Chưa khai' : p.resident ? 'Có' : 'Không', p.income, p.exempt, p.insurance, p.charity, p.pension, p.base, p.taxWithheld, p.unpaidIncome])} /></div>
    {value && (rows.length === 0 ? <p className="muted">Kỳ này chưa trả khoản thu nhập nào.</p> : <div className="scroll"><table className="grid"><thead><tr><th>Người lao động</th><th>Hồ sơ thuế</th><th className="num">Thu nhập chịu thuế</th><th className="num">Miễn thuế</th><th className="num">Bảo hiểm</th><th className="num">Từ thiện, hưu trí tự nguyện</th><th className="num">Thu nhập tính thuế</th><th className="num">Thuế đã khấu trừ</th><th className="num">Chưa trả</th></tr></thead>
      <tbody>{rows.map(p => <tr key={p.employeeId}><td>{p.code} – {p.name}</td><td>{p.resident === null ? <span style={{ color: 'var(--danger)' }}>Chưa khai</span> : `${p.resident ? 'Cư trú' : 'Không cư trú'}${p.hasContract ? ', có hợp đồng' : ''}`}</td>
        <td className="num">{formatMoney(p.income)}</td><td className="num">{formatMoney(p.exempt)}</td><td className="num">{formatMoney(p.insurance)}</td><td className="num">{formatMoney(addMoney([p.charity, p.pension]))}</td><td className="num">{money(p.base)}</td><td className="num">{formatMoney(p.taxWithheld)}</td><td className="num">{formatMoney(p.unpaidIncome)}</td></tr>)}</tbody></table></div>)}</>
}

function YearTable({ year }: { year: number }) {
  const { value, ready, load } = useFresh<{ people: YearRow[]; issues: string[] }>(String(year))
  const { error, run } = useAction()
  useEffect(() => { run(() => load(() => get(`/tax/pit/year/${year}`))) }, [run, load, year])
  const rows = value?.people ?? []
  return <><ErrorBox error={error} /><p className="muted">Chỉ gồm người cư trú đã ủy quyền quyết toán và còn làm việc đến cuối năm. Biểu thuế và mức giảm trừ ở Danh mục mẫu, đang chờ xác minh.</p>
    {value?.issues.map(i => <div key={i} className="msg error">{i}</div>)}
    <div className="toolbar"><ExportButton fileName={`TNCN_quyet_toan_${year}`} sheet="Quyết toán TNCN" sensitive title="Bảng tính quyết toán thuế thu nhập cá nhân" subtitle={`Năm ${year}. Bảng tính đối chiếu, chưa dùng để nộp`} disabled={!ready}
      columns={[{ header: 'Mã' }, { header: 'Họ tên', width: 28 }, ...['Thu nhập', 'Thu nhập nơi cũ', 'Bảo hiểm', 'Giảm trừ gia cảnh', 'Từ thiện, nhân đạo', 'Hưu trí tự nguyện', 'Thu nhập tính thuế', 'Thuế phải nộp', 'Đã khấu trừ', 'Nơi cũ đã khấu trừ', 'Còn nộp (+), nộp thừa (−)'].map(header => ({ header, numeric: true }))]}
      rows={rows.map(p => [p.code, p.name, p.income, p.priorIncome, p.insurance, p.deduction, p.charity, p.pension, p.taxableIncome, p.taxDue, p.withheld, p.priorWithheld, p.difference])} /></div>
    {value && (rows.length === 0 ? <p className="muted">Chưa có ai đủ điều kiện quyết toán tại đây.</p> : <div className="scroll"><table className="grid"><thead><tr><th>Người lao động</th><th className="num">Thu nhập</th><th className="num">Bảo hiểm</th><th className="num">Giảm trừ gia cảnh</th><th className="num">Từ thiện, hưu trí tự nguyện</th><th className="num">Thu nhập tính thuế</th><th className="num">Thuế phải nộp</th><th className="num">Đã khấu trừ</th><th className="num">Còn nộp (+), nộp thừa (−)</th></tr></thead>
      <tbody>{rows.map(p => <tr key={p.employeeId}><td>{p.code} – {p.name}</td><td className="num">{formatMoney(p.income)}{p.priorIncome !== '0' && <div className="muted">nơi cũ {formatMoney(p.priorIncome)}</div>}</td><td className="num">{formatMoney(p.insurance)}</td><td className="num">{formatMoney(p.deduction)}<div className="muted">{p.dependantMonths} tháng người phụ thuộc</div></td><td className="num">{formatMoney(addMoney([p.charity, p.pension]))}</td>
        <td className="num">{formatMoney(p.taxableIncome)}</td><td className="num">{formatMoney(p.taxDue)}</td><td className="num">{formatMoney(p.withheld)}{p.priorWithheld !== '0' && <div className="muted">nơi cũ {formatMoney(p.priorWithheld)}</div>}</td><td className="num">{formatMoney(p.difference)}{p.smallExempt && <div className="muted">thuộc mức miễn nhỏ</div>}</td></tr>)}</tbody></table></div>)}</>
}

function RecordsView() {
  const [r, setR] = useState<Records | null>(null)
  const [adding, setAdding] = useState<'profiles' | 'dependants' | 'income' | 'relief' | null>(null)
  const { busy, error, run } = useAction()
  const { partners } = useCatalog()
  const load = useCallback(() => run(async () => setR(await get('/tax/pit/records'))), [run])
  useEffect(() => { load() }, [load])
  const may = mayTax('tax.prepare', hasPermission)
  const end = async (kind: string, id: string) => { const a = await askForm({ title: 'Ghi ngày hết hiệu lực', fields: [{ key: 'd', label: 'Ngày cuối còn hiệu lực', type: 'date', initial: today() }] }); if (a) run(async () => { await post(`/tax/pit/${kind}/${id}/end`, { effectiveTo: a.d }); await load() }) }
  const cancel = async (kind: string, id: string) => { const reason = await askText('Lý do hủy dòng nhập sai'); if (reason) run(async () => { await post(`/tax/pit/${kind}/${id}/end`, { reason }); await load() }) }
  const Buttons = ({ kind, id, open }: { kind: string; id: string; open: boolean }) => may ? <div className="form-row">{open && <button disabled={busy} onClick={() => end(kind, id)}>Hết hiệu lực…</button>}<button disabled={busy} onClick={() => cancel(kind, id)}>Hủy dòng…</button></div> : null
  const span = (x: { effectiveFrom: string; effectiveTo: string | null }) => `${formatDate(x.effectiveFrom)} đến ${x.effectiveTo ? formatDate(x.effectiveTo) : 'nay'}`
  return <><ErrorBox error={error} />
    {may && <div className="toolbar"><button onClick={() => setAdding('profiles')}>Thêm hồ sơ thuế</button><button onClick={() => setAdding('dependants')}>Thêm người phụ thuộc</button><button onClick={() => setAdding('income')}>Thêm thu nhập ngoài bảng lương</button><button onClick={() => setAdding('relief')}>Thêm từ thiện, hưu trí tự nguyện</button></div>}
    {r && <>
      <section className="panel"><h3>Hồ sơ thuế</h3>{r.profiles.length === 0 ? <p className="muted">Chưa khai ai. Thiếu hồ sơ thì tờ khai chưa chia được cá nhân cư trú và không cư trú.</p> : <div className="scroll"><table className="grid"><thead><tr><th>Người lao động</th><th>Hiệu lực</th><th>Tình trạng</th><th>Mã số thuế</th><th /></tr></thead>
        <tbody>{r.profiles.map(p => <tr key={p.id}><td>{p.code} – {p.name}</td><td>{span(p)}</td><td style={{ whiteSpace: 'normal' }}>{p.resident ? 'Cư trú' : 'Không cư trú'}{p.hasContract ? ', có hợp đồng từ 3 tháng' : ''}{p.authorizesSettlement ? ', ủy quyền quyết toán' : ''}</td><td>{p.taxCode}</td><td><Buttons kind="profile" id={p.id} open={!p.effectiveTo} /></td></tr>)}</tbody></table></div>}</section>
      <section className="panel"><h3>Người phụ thuộc</h3>{r.dependants.length > 0 && <div className="scroll"><table className="grid"><thead><tr><th>Người lao động</th><th>Người phụ thuộc</th><th>Hiệu lực</th><th>Mã số thuế</th><th /></tr></thead>
        <tbody>{r.dependants.map(p => <tr key={p.id}><td>{p.code} – {p.name}</td><td>{p.fullName} ({p.relationship})</td><td>{span(p)}</td><td>{p.taxCode}</td><td><Buttons kind="dependant" id={p.id} open={!p.effectiveTo} /></td></tr>)}</tbody></table></div>}</section>
      <section className="panel"><h3>Thu nhập ngoài bảng lương, phần miễn thuế và khoản giảm trừ</h3>{r.items.length > 0 && <div className="scroll"><table className="grid"><thead><tr><th>Người lao động</th><th>Loại</th><th>Ngày trả, đóng góp</th><th className="num">Số tiền</th><th className="num">Bảo hiểm</th><th className="num">Thuế khấu trừ</th><th>Nội dung</th><th /></tr></thead>
        <tbody>{r.items.map(p => <tr key={p.id}><td>{p.code} – {p.name}</td><td>{INCOME_KIND[p.kind]}</td><td>{formatDate(p.paidDate)}</td><td className="num">{formatMoney(p.amount)}</td><td className="num">{formatMoney(p.insurance)}</td><td className="num">{formatMoney(p.taxWithheld)}</td><td style={{ whiteSpace: 'normal' }}>{p.description}{p.legalBasis && <div className="muted">{p.legalBasis}</div>}</td><td><Buttons kind="income" id={p.id} open={false} /></td></tr>)}</tbody></table></div>}</section></>}
    {adding && <RecordModal kind={adding === 'relief' ? 'income' : adding} first={adding === 'relief' ? 'Charity' : 'Other'} partners={partners} onClose={() => setAdding(null)} onSaved={() => { setAdding(null); load() }} />}
  </>
}

interface Sheet { id: string; sourceId: string; periodFrom: string; postingDate: string }
function RecordModal({ kind, first, partners, onClose, onSaved }: { first: string; kind: 'profiles' | 'dependants' | 'income'; partners: Partner[]; onClose: () => void; onSaved: () => void }) {
  const [employeeId, setEmployee] = useState(''), [from, setFrom] = useState(`${thisYear()}-01-01`), [to, setTo] = useState('')
  const [flags, setFlags] = useState({ resident: true, hasContract: true, authorizesSettlement: false })
  const [t, setT] = useState({ taxCode: '', fullName: '', relationship: '', evidence: '', description: '', legalBasis: '', amount: '', insurance: '0', taxWithheld: '0' })
  const [income, setIncome] = useState(first), [sheetId, setSheet] = useState(''), [sheets, setSheets] = useState<Sheet[]>([])
  const { busy, error, run } = useAction()
  const exempt = kind === 'income' && income === 'ExemptInSheet', relief = kind === 'income' && isRelief(income), plain = exempt || relief   // plain: chỉ có số tiền, không kèm bảo hiểm và thuế
  useEffect(() => { if (exempt) run(async () => setSheets(await get(`/payroll/sheets?from=${thisYear() - 1}-01-01&to=${thisYear()}-12-31`))) }, [run, exempt])
  const Text = (key: keyof typeof t, label: string) => <label>{label}<input value={t[key]} maxLength={500} onChange={e => setT({ ...t, [key]: e.target.value })} /></label>
  const Money = (key: 'amount' | 'insurance' | 'taxWithheld', label: string) => <label>{label}<MoneyInput value={t[key]} onChange={e => setT({ ...t, [key]: e.target.value })} /></label>
  const zero = (v: string) => parseMoney(v || '0')
  const ready = !!employeeId && !!from && (kind === 'profiles' || (kind === 'dependants' ? !!t.fullName.trim() && !!t.relationship.trim()
    : isAmount(t.amount) === null && !!t.description.trim() && (plain ? (relief || !!sheetId) && !!t.legalBasis.trim() : zero(t.insurance) !== null && zero(t.taxWithheld) !== null)))
  const save = () => { if (ready) void run(async () => {
    const taxCode = t.taxCode || null, range = { employeeId, effectiveFrom: from, effectiveTo: to || null }
    if (kind === 'profiles') await post('/tax/pit/profiles', { ...range, ...flags, taxCode })
    else if (kind === 'dependants') await post('/tax/pit/dependants', { ...range, taxCode, fullName: t.fullName, relationship: t.relationship, evidence: t.evidence || null })
    else await post('/tax/pit/income', { employeeId, kind: income, paidDate: from, amount: parseMoney(t.amount), insurance: plain ? '0' : zero(t.insurance), taxWithheld: plain ? '0' : zero(t.taxWithheld), description: t.description, legalBasis: t.legalBasis || null, sheetId: exempt ? sheetId : null })
    onSaved() }, { exclusive: true }) }
  return <Modal title={kind === 'profiles' ? 'Hồ sơ thuế của người lao động' : kind === 'dependants' ? 'Người phụ thuộc' : relief ? 'Khoản giảm trừ thuế TNCN' : 'Thu nhập ngoài bảng lương'} busy={busy} onClose={onClose} footer={<><button disabled={busy} onClick={onClose}>Đóng</button><button className="primary" disabled={!ready || busy} onClick={save}>Lưu</button></>}>
    <ErrorBox error={error} /><div className="form-grid">
      <label>Người lao động<PartnerSelect partners={partners} value={employeeId} onChange={setEmployee} /></label>
      {kind === 'income' ? <><label>Loại<select value={income} onChange={e => setIncome(e.target.value)}>{Object.entries(INCOME_KIND).filter(([k]) => isRelief(k) === isRelief(first)).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select></label>
        <label>{relief ? 'Ngày đóng góp' : 'Ngày trả'}<input type="date" value={from} onChange={e => setFrom(e.target.value)} /></label>
        {exempt && <label>Bảng lương<select value={sheetId} onChange={e => setSheet(e.target.value)}><option value="">Chọn bảng lương</option>{sheets.map(s => <option key={s.id} value={s.id}>{s.sourceId}, ghi sổ {formatDate(s.postingDate)}</option>)}</select></label>}
        {Money('amount', 'Số tiền')}{!plain && Money('insurance', 'Bảo hiểm đã trừ')}{!plain && Money('taxWithheld', 'Thuế đã khấu trừ')}{Text('description', 'Nội dung')}{Text('legalBasis', exempt ? 'Căn cứ miễn thuế' : relief ? 'Căn cứ, số chứng từ chứng minh' : 'Căn cứ (nếu có)')}</>
        : <><label>Hiệu lực từ<input type="date" value={from} onChange={e => setFrom(e.target.value)} /></label><label>Đến (để trống nếu còn hiệu lực)<input type="date" value={to} onChange={e => setTo(e.target.value)} /></label></>}
      {kind === 'dependants' && <>{Text('fullName', 'Họ tên người phụ thuộc')}{Text('relationship', 'Quan hệ')}{Text('evidence', 'Hồ sơ chứng minh')}</>}
      {kind !== 'income' && Text('taxCode', kind === 'profiles' ? 'Mã số thuế cá nhân' : 'Mã số thuế người phụ thuộc')}
    </div>
    {relief && <p className="muted">Từ thiện trừ vào thu nhập của năm đóng góp. Hưu trí tự nguyện chỉ được trừ trong mức tối đa mỗi tháng của năm tính thuế; phần vượt phần mềm tự loại. Nhập cả phần công ty đóng thay.</p>}
    {kind === 'profiles' && ([['resident', 'Cá nhân cư trú'], ['hasContract', 'Có hợp đồng lao động từ 3 tháng trở lên'], ['authorizesSettlement', 'Ủy quyền quyết toán cho công ty']] as const).map(([k, label]) => <div key={k}><label><input type="checkbox" checked={flags[k]} onChange={e => setFlags({ ...flags, [k]: e.target.checked })} /> {label}</label></div>)}
  </Modal>
}
