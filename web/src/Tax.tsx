import { useCallback, useEffect, useState } from 'react'
import { get, post } from './api'
import { askForm } from './ask'
import { ErrorBox } from './common'
import { navStore } from './nav'
import { useAction } from './hooks'
import { formatDate, formatDateTime, formatMoney } from './money'
import { usePermission } from './perms'
import { TaxDossiers } from './TaxDossiers'
import { CitView, PitView } from './TaxIncome'
import { TaxLedger } from './TaxLedger'

const TABS = { dossiers: 'Hồ sơ khai thuế', cit: 'Bảng tính TNDN', pit: 'Bảng tính TNCN', ledger: 'Sổ nghĩa vụ thuế', forms: 'Danh mục mẫu' } as const
type Tab = keyof typeof TABS

/** Hồ sơ khai thuế dự thảo, bảng tính và sổ nghĩa vụ. Phần mềm không ký, không gửi hồ sơ, không nộp tiền. */
export function TaxView() {
  const [tab, setTab] = useState<Tab>(() => { const t = navStore.intent?.tab; return t && t in TABS ? t as Tab : 'dossiers' })
  const seePeople = usePermission('sensitive.view')
  return <>
    <div className="toolbar"><h2>Hồ sơ và nghĩa vụ thuế</h2>
      {(Object.keys(TABS) as Tab[]).filter(k => k !== 'pit' || seePeople).map(k => <button key={k} className={tab === k ? 'primary' : ''} onClick={() => setTab(k)}>{TABS[k]}</button>)}
    </div>
    {tab === 'dossiers' && <TaxDossiers />}
    {tab === 'cit' && <CitView />}
    {tab === 'pit' && seePeople && <PitView />}
    {tab === 'ledger' && <TaxLedger />}
    {tab === 'forms' && <Forms />}
  </>
}

interface Form { key: string; code: string; title: string; taxType: string; circular: string; taxPeriodFrom: string; taxPeriodTo: string | null; note: string | null; sources: string[]; indicators: number; hash: string
  verified: boolean; verifiedByName: string | null; verifiedAt: string | null; legalReference: string | null }
interface Definition { form: { indicators: { code: string; label: string; formula: string | null; default: string | null; source: string | null; note: string | null }[]; checks: { rule: string; message: string; blocking: boolean }[] } | null
  appendix: { sections: { title: string; blank: string | null; columns: { code: string; label: string; source: string | null; total: string | null; note: string | null }[] | null
    indicators: { code: string; label: string; formula: string | null; source: string | null; note: string | null }[] | null }[]; reconcile: { form: string; label: string }[] } | null
  pit: { selfDeduction: string; dependantDeduction: string; brackets: { upTo: string | null; rate: string }[] } | null }

function Forms() {
  const [data, setData] = useState<{ forms: Form[]; unsupported: { taxType: string; name: string; when: string; missing: string }[] } | null>(null)
  const [shown, setShown] = useState<{ form: Form; def: Definition } | null>(null)
  const { busy, error, run } = useAction()
  const canVerify = usePermission('tax.approve'), canSetup = usePermission('config.manage')
  const load = useCallback(() => run(async () => setData(await get('/tax/forms'))), [run])
  useEffect(() => { load() }, [load])
  const verify = async (f: Form) => {
    const a = await askForm({ title: `Xác nhận mẫu ${f.code} của ${f.circular}`, ok: 'Đã đối chiếu, xác nhận', note: 'Chỉ xác nhận khi đã đối chiếu từng chỉ tiêu và công thức ở bảng bên dưới với văn bản gốc.',
      fields: [{ key: 'ref', label: 'Văn bản gốc đã đối chiếu (số, ngày, phụ lục)' }] })
    if (a) run(async () => { await post('/tax/forms/verify', { key: f.key, hash: f.hash, legalReference: a.ref }); await load() })
  }
  return <>
    <ErrorBox error={error} />
    <div className="panel">Mã và công thức của các mẫu dưới đây đã được so với văn bản gốc (đường dẫn ở từng mẫu), nhưng kế toán trưởng phải tự đối chiếu và xác nhận. Trước khi được xác nhận, mọi hồ sơ mang nhãn “Dự thảo đối chiếu, chưa dùng để nộp”. Mẫu được chọn theo kỳ tính thuế, không theo ngày nộp.</div>
    {data && <div className="scroll"><table className="grid">
      <thead><tr><th>Mẫu</th><th>Văn bản</th><th>Áp dụng cho kỳ</th><th>Tình trạng</th><th /></tr></thead>
      <tbody>{data.forms.map(f => <tr key={f.key}>
        <td style={{ whiteSpace: 'normal', minWidth: 220 }}><b>{f.code}</b> {f.title}{f.note && <div className="muted">{f.note}</div>}</td><td style={{ whiteSpace: 'normal' }}>{f.circular}</td>
        <td>từ {formatDate(f.taxPeriodFrom)}{f.taxPeriodTo && <> đến {formatDate(f.taxPeriodTo)}</>}</td>
        <td style={{ whiteSpace: 'normal' }}>{f.verified ? <>Đã đối chiếu: {f.legalReference}<div className="muted">{f.verifiedByName}, {formatDateTime(f.verifiedAt)}</div></> : 'Chờ xác minh'}</td>
        <td><button disabled={busy} onClick={() => run(async () => setShown({ form: f, def: await get(`/tax/forms/definition?key=${encodeURIComponent(f.key)}`) }))}>Xem để đối chiếu</button></td></tr>)}</tbody></table></div>}
    {shown && <section className="panel" aria-label={`Định nghĩa mẫu ${shown.form.code}`}>
      <div className="toolbar"><h3>{shown.form.code} · {shown.form.circular}</h3>
        {(canVerify || canSetup) && !shown.form.verified && <button disabled={busy} onClick={() => { void verify(shown.form); }}>Xác nhận đã đối chiếu…</button>}
        <button onClick={() => setShown(null)}>Đóng</button></div>
      <div className="muted">Nguồn đã đọc: {shown.form.sources.join('; ')}</div>
      {shown.def.form && <div className="scroll"><table className="grid"><thead><tr><th>Mã</th><th>Chỉ tiêu</th><th>Cách có số</th></tr></thead>
        <tbody>{shown.def.form.indicators.map(i => <tr key={i.code}><td>[{i.code}]</td><td style={{ whiteSpace: 'normal', minWidth: 240 }}>{i.label}{i.note && <div className="muted">{i.note}</div>}</td>
          <td style={{ whiteSpace: 'normal' }}>{i.formula ?? (i.default ? `Đề xuất ${i.default}` : i.source ? 'Lấy từ sổ hoặc bảng tính' : 'Nhập tay')}</td></tr>)}
          {shown.def.form.checks.map(c => <tr key={c.rule}><td>Kiểm tra</td><td style={{ whiteSpace: 'normal' }}>{c.message}</td><td style={{ whiteSpace: 'normal' }}>{c.rule}{c.blocking ? '' : ' (chỉ nhắc)'}</td></tr>)}</tbody></table></div>}
      {shown.def.appendix && <div className="scroll"><table className="grid"><thead><tr><th>Mã</th><th>Chỉ tiêu, cột</th><th>Mã ô tổng</th><th>Cách có số</th></tr></thead>
        {shown.def.appendix.sections.map(s => <tbody key={s.title}><tr><th colSpan={4}>{s.title}{s.blank && <div className="muted">{s.blank}</div>}</th></tr>
          {(s.columns ?? s.indicators ?? []).map(c => <tr key={c.code}><td>[{c.code}]</td><td style={{ whiteSpace: 'normal', minWidth: 240 }}>{c.label}{c.note && <div className="muted">{c.note}</div>}</td><td>{'total' in c && c.total && `[${c.total}]`}</td>
            <td style={{ whiteSpace: 'normal' }}>{'formula' in c && c.formula ? c.formula : c.source && !s.blank ? 'Lấy từ sổ hoặc hồ sơ người lao động' : 'Điền tay'}</td></tr>)}</tbody>)}
        <tbody>{shown.def.appendix.reconcile.map(r => <tr key={r.form}><td>Kiểm tra</td><td colSpan={3} style={{ whiteSpace: 'normal' }}>{r.label} (tờ khai chính {r.form})</td></tr>)}</tbody></table></div>}
      {shown.def.pit && <PitTable pit={shown.def.pit} />}
    </section>}
    {data && <section className="panel"><h3>Hồ sơ chưa hỗ trợ</h3>
      <div className="scroll"><table className="grid"><thead><tr><th>Sắc thuế</th><th>Hồ sơ</th><th>Phát sinh khi</th><th>Còn thiếu</th></tr></thead>
        <tbody>{data.unsupported.map(u => <tr key={u.name}><td>{u.taxType}</td><td style={{ whiteSpace: 'normal' }}>{u.name}</td><td style={{ whiteSpace: 'normal' }}>{u.when}</td><td style={{ whiteSpace: 'normal' }}>{u.missing}</td></tr>)}</tbody></table></div></section>}
  </>
}

function PitTable({ pit }: { pit: NonNullable<Definition['pit']> }) {
  const n = formatMoney
  return <><p>Giảm trừ mỗi tháng: bản thân {n(pit.selfDeduction)} đồng, mỗi người phụ thuộc {n(pit.dependantDeduction)} đồng.</p>
    <table className="grid"><thead><tr><th>Thu nhập tính thuế năm đến</th><th className="num">Thuế suất</th></tr></thead>
      <tbody>{pit.brackets.map((b, i) => <tr key={i}><td className="num">{b.upTo ? n(b.upTo) : 'Phần còn lại'}</td><td className="num">{b.rate}%</td></tr>)}</tbody></table></>
}
