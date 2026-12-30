import { useCallback, useEffect, useState } from 'react'
import { get, post, put } from './api'
import { who } from './approval'
import { askForm, askText } from './ask'
import { DoneMsg, ErrorBox, ExportButton, Modal, ModalClose, PartnerSelect } from './common'
import { voucherLink, type Info } from './done'
import { enterMoves } from './enternav'
import { useAction, useCatalog } from './hooks'
import { ItemSelect } from './ItemSelect'
import { CostCenterSelect } from './CostCenterSelect'
import { useCostCenters } from './costcenters'
import type { CostCenter } from './taxbudget'
import { STATUS_VI } from './labels'
import { addMoney, formatDate, formatMoney, parseMoney, today } from './money'
import { MoneyInput } from './MoneyInput'
import { intentTab, wantsNew } from './opentarget'
import { PasteLines } from './PasteLines'
import type { PasteColumn, PasteRow } from './pastetable'
import { draftOf, EXEMPTION_NOTE, EXEMPTIONS, EXPENSE_GROUPS, LINE_LABELS, lineBody, mergeTimesheet, newLine, POLICY_FIELDS, policyBody, policyDraft, RUN_STATUS, targetOf, TAX_METHODS,
  type Advance, type Candidate, type Compensation, type CompensationRow, type LineDraft, type LineNumber, type Policy, type RunRow, type RunView } from './payrollrun'
import { usePermission } from './perms'
import { QtyInput } from './QtyInput'
import { useFormShortcuts } from './shortcuts'
import { confirmLeave, useDraftGuard } from './unsaved'

interface Target { id: string; code: string; name: string }
interface Targets { objects: Target[]; projects: Target[] }

/** Đối tượng giá thành, công trình để gắn chi phí lương. Thiếu quyền xem một danh sách thì danh sách đó trống. */
function useTargets(): Targets {
  const [t, setT] = useState<Targets>({ objects: [], projects: [] })
  useEffect(() => { void Promise.all([get<Target[]>('/production/cost-objects').catch(() => []), get<Target[]>('/books/construction/projects').catch(() => [])]).then(([objects, projects]) => setT({ objects, projects })) }, [])
  return t
}

/** Lập và tính bảng lương trên HAK: bảng lương tháng, hồ sơ lương từng người, tham số bảo hiểm và làm thêm giờ. */
export function PayrollCalcView() {
  const seesPay = usePermission('sensitive.view')
  const tabs = { runs: 'Bảng lương tháng', pay: 'Hồ sơ lương', policy: 'Tham số bảo hiểm, làm thêm giờ' } as const
  const [tab, setTab] = useState(() => intentTab(['runs', 'pay', 'policy'], 'runs'))
  const shown = seesPay ? tab : 'policy'
  return <>
    <div className="toolbar"><h2>Lập bảng lương</h2>
      {(Object.keys(tabs) as (keyof typeof tabs)[]).filter(k => seesPay || k === 'policy').map(k => <button key={k} className={shown === k ? 'primary' : ''} onClick={async () => { if (k !== shown && await confirmLeave()) setTab(k) }}>{tabs[k]}</button>)}</div>
    {shown === 'runs' && <Runs />}
    {shown === 'pay' && <Compensations />}
    {shown === 'policy' && <Policies />}
  </>
}

// ---------------- bảng lương tháng ----------------

function Runs() {
  const [rows, setRows] = useState<RunRow[] | null>(null), [info, setInfo] = useState<Info>(null)
  const [open, setOpen] = useState<{ key: number; view: RunView | null } | null>(() => wantsNew() ? { key: 0, view: null } : null)
  const { busy, error, run } = useAction(), may = usePermission('voucher.create'), why = may ? undefined : 'Cần quyền lập chứng từ.'
  const load = useCallback(() => run(async () => setRows(await get<RunRow[]>('/payroll/runs'))), [run])
  useEffect(() => { void load() }, [load])
  const show = (id: string) => run(async () => { const view = await get<RunView>(`/payroll/runs/${id}`); setOpen(o => ({ key: (o?.key ?? 0) + 1, view })) })
  const change = async (r: RunRow, action: 'reopen' | 'cancel') => {
    const reason = action === 'cancel' ? await askText(`Lý do hủy bảng lương ${r.number}`) : null
    if (action === 'cancel' && !reason) return
    await run(async () => {
      if (action === 'cancel') await post(`/payroll/runs/${r.id}/cancel`, { rowVersion: r.rowVersion, reason }); else await post(`/payroll/runs/${r.id}/reopen`, { rowVersion: r.rowVersion })
      setInfo(action === 'cancel' ? `Đã hủy bảng lương ${r.number}.` : `Đã mở lại bảng lương ${r.number}, phiên bản ${r.version + 1}.`); setOpen(null); await load()
    }, { exclusive: true })
  }
  if (open) return <RunEditor key={open.key} view={open.view} onSaved={async id => { await show(id); await load() }} onClose={(done?: Info) => { setOpen(null); if (done) setInfo(done); void load() }} />
  return <>
    <DoneMsg done={info} /><ErrorBox error={error} />
    <div className="toolbar"><button className="primary" disabled={!may} title={why} onClick={() => { setInfo(null); setOpen({ key: 0, view: null }) }}>Lập bảng lương tháng</button>
      <span className="muted">Nhập công, giờ làm thêm, thưởng, khoản trừ; phần mềm tính bảo hiểm và thuế TNCN để kế toán xem lại trước khi xác nhận.</span></div>
    <div className="scroll"><table className="grid"><thead><tr><th>Số</th><th>Kỳ lương</th><th>Nội dung</th><th>Ngày hạch toán</th><th>Ngày trả</th><th className="num">Số người</th><th className="num">Lương gộp</th><th className="num">Thực lĩnh</th><th>Trạng thái</th><th>Chứng từ</th><th /></tr></thead>
      <tbody>{rows?.map(r => <tr key={r.id}><td>{r.number}{r.version > 1 && ` (lần ${r.version})`}</td><td>{formatDate(r.periodFrom)} – {formatDate(r.periodTo)}</td><td style={{ whiteSpace: 'normal' }}>{r.description}</td><td>{formatDate(r.postingDate)}</td><td>{formatDate(r.payDate)}</td>
        <td className="num">{r.employees}</td><td className="num">{formatMoney(r.gross)}</td><td className="num">{formatMoney(r.net)}</td><td>{RUN_STATUS[r.status] ?? r.status}</td><td>{r.voucherNumber && `${r.voucherNumber} (${STATUS_VI[r.voucherStatus ?? ''] ?? r.voucherStatus})`}</td>
        <td><button disabled={busy} onClick={() => { setInfo(null); void show(r.id) }}>{r.status === 'Draft' && may ? 'Nhập, xem' : 'Xem'}</button>
          {may && r.canReopen && <> <button disabled={busy} title="Chứng từ lương đã hủy hoặc đảo: sửa rồi xác nhận lại" onClick={() => change(r, 'reopen')}>Mở lại</button></>}
          {may && (r.status === 'Draft' || r.canReopen) && <> <button disabled={busy} onClick={() => change(r, 'cancel')}>Hủy…</button></>}</td></tr>)}
        {rows?.length === 0 && <tr><td colSpan={11} className="muted">Chưa có bảng lương nào lập trên phần mềm.</td></tr>}</tbody></table></div>
  </>
}

const MAIN: readonly LineNumber[] = ['actualDays', 'overtimeWeekdayHours', 'overtimeWeekendHours', 'overtimeHolidayHours', 'nightHours', 'bonus', 'deduction']
const isHours = (k: LineNumber) => k === 'actualDays' || k.endsWith('Hours')

function RunEditor({ view, onSaved, onClose }: { view: RunView | null; onSaved: (id: string) => Promise<unknown>; onClose: (done?: Info) => void }) {
  const month = today().slice(0, 7), run0 = view?.run
  const [head, setHead] = useState(() => ({ from: run0?.periodFrom ?? `${month}-01`, to: run0?.periodTo ?? monthEnd(month), posting: run0?.postingDate ?? monthEnd(month), pay: run0?.payDate ?? monthEnd(month), text: run0?.description ?? `Lương tháng ${month.slice(5)}/${month.slice(0, 4)}`, days: view ? formatMoney(view.standardDays) : '' }))
  const [lines, setLines] = useState<LineDraft[]>(() => view?.lines.map(l => draftOf(l.employeeCode, l.employeeName, l.line)) ?? [])
  const [undo, setUndo] = useState<LineDraft[]>([]), [detail, setDetail] = useState<string | null>(null), [people, setPeople] = useState<Candidate[] | null>(null)
  const lists = useAction(), { busy, error, run } = useAction(), targets = useTargets()
  const may = usePermission('voucher.create') && (!run0 || run0.status === 'Draft')
  const [dirty, markSaved] = useDraftGuard([head, lines])
  const listsRun = lists.run, { from, to } = head, valid = from >= '1900' && from <= to
  useEffect(() => { if (valid) void listsRun(async () => { setPeople(null); setPeople(await get<Candidate[]>(`/payroll/candidates?from=${from}&to=${to}`)) }) }, [listsRun, from, to, valid])
  const set = (patch: Partial<typeof head>) => setHead(h => ({ ...h, ...patch })), setLine = (id: string, patch: Partial<LineDraft>) => setLines(ls => ls.map(l => l.employeeId === id ? { ...l, ...patch } : l))
  const result = (id: string) => dirty ? undefined : view?.lines.find(l => l.line.employeeId === id)   // đang sửa thì số đã tính không còn đúng với phần nhập
  const missing = people?.filter(p => !lines.some(l => l.employeeId === p.employeeId)) ?? []
  const columns: PasteColumn[] = [{ key: 'employee', label: 'Mã nhân viên', aliases: ['Mã NV', 'Mã'], kind: 'code', unique: true, codes: people?.map(p => ({ id: p.employeeId, code: p.code, name: p.name })) ?? [] },
    ...MAIN.map(k => ({ key: k, label: LINE_LABELS[k], optional: true, kind: isHours(k) ? 'quantity' as const : 'money' as const }))]
  const save = () => { if (may && !busy) void run(async () => {
    const standardDays = parseMoney(head.days)
    if (standardDays === null) throw new Error('Nhập số ngày công chuẩn của tháng.')
    if (lines.length === 0) throw new Error('Thêm ít nhất một người vào bảng lương.')
    const bodies = lines.map(l => { const { body, error } = lineBody(l); if (error) throw new Error(error); return body })
    const input = { periodFrom: from, periodTo: to, postingDate: head.posting, payDate: head.pay, description: head.text, standardDays, lines: bodies, rowVersion: run0?.rowVersion ?? 0 }
    const { id } = run0 ? await put<{ id: string }>(`/payroll/runs/${run0.id}`, input) : await post<{ id: string }>('/payroll/runs', input)
    markSaved([head, lines]); await onSaved(id)
  }, { exclusive: true }) }
  const blocked = view ? [...view.problems, ...view.lines.flatMap(l => l.problems.filter(p => p.blocking).map(p => `${l.employeeCode}: ${p.message}`))] : []
  const confirm = () => run(async () => {
    const v = await post<{ voucherId: string; number: string }>(`/payroll/runs/${run0!.id}/confirm`, { rowVersion: run0!.rowVersion })
    onClose({ text: `Đã xác nhận bảng lương ${run0!.number} và lập chứng từ nháp ${v.number}. ${who()} duyệt rồi ghi sổ; sau đó người lao động vào hàng chờ trả lương.`, links: [voucherLink(v.voucherId, v.number)] })
  }, { exclusive: true })
  const leave = async () => { if (await confirmLeave()) onClose() }
  useFormShortcuts({ save, close: leave, busy, off: detail !== null })
  const sum = (pick: (l: RunView['lines'][number]['line']) => string) => formatMoney(addMoney(view!.lines.map(l => pick(l.line))))
  const open = lines.find(l => l.employeeId === detail)
  return <section className="panel" onKeyDown={enterMoves}>
    <div className="toolbar"><h3>{run0 ? `Bảng lương ${run0.number}` : 'Bảng lương mới'}{run0 && ` · ${RUN_STATUS[run0.status]}`}</h3><button disabled={busy} onClick={leave}>Về danh sách</button></div>
    <ErrorBox error={error ?? lists.error} />
    <div className="form-grid">
      <label>Kỳ lương từ<input type="date" disabled={!may} value={from} onChange={e => set({ from: e.target.value })} /></label><label>Đến<input type="date" disabled={!may} value={to} onChange={e => set({ to: e.target.value })} /></label>
      <label>Ngày hạch toán<input type="date" disabled={!may} value={head.posting} onChange={e => set({ posting: e.target.value })} /></label><label>Ngày trả lương (kỳ tính thuế TNCN)<input type="date" disabled={!may} value={head.pay} onChange={e => set({ pay: e.target.value })} /></label>
      <label>Ngày công chuẩn<QtyInput className="num" disabled={!may} value={head.days} onChange={e => set({ days: e.target.value })} /></label><label>Nội dung<input disabled={!may} maxLength={400} value={head.text} onChange={e => set({ text: e.target.value })} /></label>
    </div>
    {view?.cancelReason && <p className="muted">Lý do hủy: {view.cancelReason}</p>}
    {may && <div className="toolbar">
      <button disabled={missing.length === 0} onClick={() => setLines(ls => [...ls, ...missing.map(p => newLine(p))])}>Thêm tất cả người có hồ sơ lương ({missing.length})</button>
      <label>Thêm một người<ItemSelect items={missing.map(p => ({ id: p.employeeId, code: p.code, name: p.name }))} value="" onChange={id => { const p = missing.find(x => x.employeeId === id); if (p) setLines(ls => [...ls, newLine(p)]) }} /></label>
      <button disabled={parseMoney(head.days) === null || lines.every(l => l.actualDays)} title={parseMoney(head.days) === null ? 'Nhập ngày công chuẩn trước' : undefined} onClick={() => setLines(ls => ls.map(l => l.actualDays ? l : { ...l, actualDays: head.days }))}>Điền đủ công cho ô trống</button>
      <PasteLines columns={columns} disabled={busy || !people} onAdd={(rows: PasteRow[]) => { setUndo(lines); setLines(ls => mergeTimesheet(ls, rows, people ?? [])) }} onUndo={() => setLines(undo)} /></div>}
    {people?.length === 0 && <p className="muted">Chưa có ai có mức lương trong kỳ này. Khai ở Hồ sơ lương.</p>}
    {!dirty && view?.problems.map(p => <div key={p} className="msg error">{p}</div>)}
    {!dirty && view?.stale && <div className="msg error">Hồ sơ lương, hồ sơ thuế hoặc tham số đã đổi sau lần lưu cuối. Số dưới đây là số tính lại; bấm Tính và lưu nháp trước khi xác nhận.</div>}
    {dirty && view && <p className="muted">Phần nhập đã đổi. Bấm Tính và lưu nháp để xem số mới.</p>}
    {lines.length > 0 && <div className="scroll"><table className="grid"><thead><tr><th>Nhân viên</th>{MAIN.map(k => <th key={k} className="num" style={{ whiteSpace: 'normal' }}>{LINE_LABELS[k]}</th>)}<th className="num">Lương gộp</th><th className="num">Miễn thuế</th><th className="num">Bảo hiểm</th><th className="num">Thuế TNCN</th><th className="num">Thực lĩnh</th><th /></tr></thead>
      <tbody>{lines.map(l => { const r = result(l.employeeId), x = r?.line
        return <tr key={l.employeeId}><td style={{ whiteSpace: 'normal', minWidth: 130 }}>{l.code} – {l.name}{r?.problems.map(p => <div key={p.message} style={{ color: p.blocking ? 'var(--danger)' : 'var(--muted)' }}>{p.message}</div>)}</td>
          {MAIN.map(k => <td key={k} className="num">{!may ? l[k] : isHours(k) ? <QtyInput className="num" style={{ width: 56 }} aria-label={`${LINE_LABELS[k]} ${l.code}`} value={l[k]} onChange={e => setLine(l.employeeId, { [k]: e.target.value })} />
            : <MoneyInput style={{ width: 96 }} aria-label={`${LINE_LABELS[k]} ${l.code}`} value={l[k]} onChange={e => setLine(l.employeeId, { [k]: e.target.value })} />}</td>)}
          <td className="num">{x && formatMoney(x.gross)}</td><td className="num">{x && formatMoney(x.exempt)}</td><td className="num">{x && formatMoney(addMoney([x.socialInsurance, x.healthInsurance, x.unemploymentInsurance]))}</td>
          <td className="num" title={x && TAX_METHODS[x.taxMethod]}>{x && formatMoney(x.personalIncomeTax)}</td><td className="num"><b>{x && formatMoney(x.net)}</b></td>
          <td><button onClick={() => setDetail(l.employeeId)}>Chi tiết</button>{may && <> <button aria-label={`Bỏ ${l.code}`} onClick={() => setLines(ls => ls.filter(o => o.employeeId !== l.employeeId))}>Bỏ</button></>}</td></tr> })}</tbody>
      {!dirty && view && <tfoot><tr><td colSpan={8}>Cộng {view.lines.length} người</td><td className="num">{sum(l => l.gross)}</td><td className="num">{sum(l => l.exempt)}</td><td className="num">{sum(l => addMoney([l.socialInsurance, l.healthInsurance, l.unemploymentInsurance]))}</td><td className="num">{sum(l => l.personalIncomeTax)}</td><td className="num">{sum(l => l.net)}</td><td /></tr></tfoot>}</table></div>}
    <div className="toolbar">
      {may && <button className="primary" disabled={busy || (!dirty && !!view && !view.stale)} onClick={save}>Tính và lưu nháp</button>}
      {may && view && <button className="primary" disabled={busy || dirty || view.stale || blocked.length > 0} title={dirty || view.stale ? 'Tính và lưu nháp trước' : blocked.length > 0 ? 'Còn vấn đề phải xử lý' : undefined} onClick={confirm}>Xác nhận, lập chứng từ nháp</button>}
      {view && <ExportButton sensitive disabled={dirty} fileName={`Bang_tinh_luong_${view.run.number}`} sheet="Bảng tính lương" title={`Bảng tính lương ${view.run.number}`} subtitle={`${view.run.description}. Kỳ ${formatDate(view.run.periodFrom)} đến ${formatDate(view.run.periodTo)}`}
        columns={[{ header: 'Mã' }, { header: 'Họ tên', width: 28 }, ...['Ngày công', 'Lương theo công', 'Phụ cấp chịu thuế', 'Phụ cấp miễn thuế', 'Tiền làm thêm', 'Thưởng', 'Khoản miễn thuế khác', 'Lương gộp', 'Trong đó miễn thuế', 'BHXH', 'BHYT', 'BHTN', 'Thu nhập tính thuế', 'Thuế TNCN', 'Trừ khác', 'Thực lĩnh', 'DN đóng BHXH', 'DN đóng BHYT', 'DN đóng BHTN', 'KPCĐ'].map(header => ({ header, numeric: true }))]}
        rows={view.lines.map(({ employeeCode, employeeName, line: l }) => [employeeCode, employeeName, l.actualDays, l.salary, l.allowance, l.exemptAllowance, l.overtimePay, l.bonus, l.exemptOther, l.gross, l.exempt, l.socialInsurance, l.healthInsurance, l.unemploymentInsurance, l.taxableIncome, l.personalIncomeTax, l.deduction, l.net,
          l.employerSocialInsurance, l.employerHealthInsurance, l.employerUnemploymentInsurance, l.employerUnionFee])} />}
    </div>
    {open && <LineDetail line={open} result={result(open.employeeId)} advances={people?.find(p => p.employeeId === open.employeeId)?.advances ?? []} targets={targets} readOnly={!may} onClose={next => { if (next) setLine(open.employeeId, next); setDetail(null) }} />}
  </section>
}

function monthEnd(month: string) { const [y, m] = month.split('-').map(Number); return `${month}-${String(new Date(y, m, 0).getDate()).padStart(2, '0')}` }

/** Phần ít dùng của một dòng: nhóm chi phí, cấn trừ tạm ứng, khoản miễn thuế khác, sửa tay căn cứ bảo hiểm và thuế; kèm cách ra số. */
function LineDetail({ line, result, advances, targets, readOnly, onClose }: { line: LineDraft; result?: RunView['lines'][number]; advances: Advance[]; targets: Targets; readOnly: boolean; onClose: (next?: LineDraft) => void }) {
  const [d, setD] = useState(line), set = (patch: Partial<LineDraft>) => setD(x => ({ ...x, ...patch })), x = result?.line
  const fixed = !!d.insuranceBaseOverride.trim() || !!d.taxOverride.trim(), exempt = !!d.exemptOther.trim() && parseMoney(d.exemptOther) !== '0'
  const { error } = lineBody({ ...d, actualDays: d.actualDays || '0' }), problem = error ?? (fixed && !d.adjustReason.trim() ? 'Ghi lý do sửa tay.' : exempt && !d.exemptOtherBasis.trim() ? 'Ghi căn cứ miễn thuế.' : null)
  return <Modal title={`${line.code} – ${line.name}`} dirty={JSON.stringify(d) !== JSON.stringify(line)} onClose={() => onClose()} footer={<><ModalClose />{!readOnly && <button className="primary" disabled={!!problem} title={problem ?? undefined} onClick={() => onClose(d)}>Nhận</button>}</>}>
    <fieldset className="plain" disabled={readOnly}><div className="form-grid">
      <label>Nhóm chi phí<select value={d.expenseGroup} onChange={e => set({ expenseGroup: e.target.value, costObjectId: '', constructionProjectId: '' })}><option value="">Theo hồ sơ lương</option>{Object.entries(EXPENSE_GROUPS).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select></label>
      {targetOf(d.expenseGroup) === 'object' && <label>Đối tượng tập hợp chi phí<ItemSelect items={targets.objects} value={d.costObjectId} onChange={costObjectId => set({ costObjectId })} empty="Không gắn" /></label>}
      {targetOf(d.expenseGroup) === 'project' && <label>Công trình<ItemSelect items={targets.projects} value={d.constructionProjectId} onChange={constructionProjectId => set({ constructionProjectId })} empty="Không gắn" /></label>}
      <label>Trừ tạm ứng, khoản khác<MoneyInput value={d.deduction} onChange={e => set({ deduction: e.target.value })} /></label>
      <label>Cấn trừ vào khoản tạm ứng<select value={d.settleJournalLineId} onChange={e => { const a = advances.find(o => o.journalLineId === e.target.value); set({ settleJournalLineId: e.target.value, ...(a && !d.deduction ? { deduction: formatMoney(a.open) } : {}) }) }}><option value="">Không chỉ định</option>{advances.map(a => <option key={a.journalLineId} value={a.journalLineId}>{a.voucherNumber} ngày {formatDate(a.date)}, còn {formatMoney(a.open)}</option>)}</select></label>
      <label>{LINE_LABELS.exemptOther}<MoneyInput value={d.exemptOther} onChange={e => set({ exemptOther: e.target.value })} /></label>
      <label>Căn cứ miễn thuế<input maxLength={500} value={d.exemptOtherBasis} onChange={e => set({ exemptOtherBasis: e.target.value })} /></label>
      <label>{LINE_LABELS.insuranceBaseOverride}<MoneyInput value={d.insuranceBaseOverride} placeholder="Để trống: theo hồ sơ" onChange={e => set({ insuranceBaseOverride: e.target.value })} /></label>
      <label>{LINE_LABELS.taxOverride}<MoneyInput value={d.taxOverride} placeholder="Để trống: phần mềm tính" onChange={e => set({ taxOverride: e.target.value })} /></label>
      {fixed && <label>Lý do sửa tay<input maxLength={500} value={d.adjustReason} onChange={e => set({ adjustReason: e.target.value })} /></label>}
    </div></fieldset>
    {!readOnly && problem && <p className="muted">{problem}</p>}
    {x && <><h4>Cách ra số (lần tính đã lưu)</h4><table className="grid"><tbody>
      {([['Lương theo ngày công', x.salary], ['Phụ cấp chịu thuế', x.allowance], ['Phụ cấp miễn thuế', x.exemptAllowance], ['Tiền làm thêm giờ, làm đêm', x.overtimePay], ['Thưởng, phụ cấp khác', x.bonus], ['Khoản miễn thuế khác', x.exemptOther], ['Lương gộp', x.gross], ['Tiền làm thêm được miễn thuế', x.overtimeExempt], ['Căn cứ đóng bảo hiểm trước khi áp trần', x.insuranceBase], ['BHXH người lao động đóng', x.socialInsurance], ['BHYT người lao động đóng', x.healthInsurance], ['BHTN người lao động đóng', x.unemploymentInsurance], [`Thu nhập tính thuế (${x.dependants} người phụ thuộc)`, x.taxableIncome], [`Thuế TNCN, ${(TAX_METHODS[x.taxMethod] ?? '').toLowerCase()}`, x.personalIncomeTax], ['Trừ tạm ứng, khoản khác', x.deduction], ['Thực lĩnh', x.net]] as [string, string][]).map(([label, value]) => <tr key={label}><td>{label}</td><td className="num">{formatMoney(value)}</td></tr>)}</tbody></table></>}
  </Modal>
}

// ---------------- hồ sơ lương ----------------

function Compensations() {
  const [rows, setRows] = useState<CompensationRow[] | null>(null), [old, setOld] = useState(false), [adding, setAdding] = useState(false), [info, setInfo] = useState<string | null>(null)
  const centers = useCostCenters(), centerCode = (id?: string | null) => centers.find(c => c.id === id)?.code
  const { busy, error, run } = useAction(), { partners } = useCatalog(), targets = useTargets(), may = usePermission('voucher.create'), staff = partners.filter(p => p.isEmployee && p.isActive)
  const load = useCallback(() => run(async () => setRows(await get<CompensationRow[]>('/payroll/compensations'))), [run])
  useEffect(() => { void load() }, [load])
  const send = (rows: Partial<Compensation>[]) => run(async () => { const { count } = await post<{ count: number }>('/payroll/compensations', { rows }); setAdding(false); setInfo(`Đã khai mức lương cho ${count} người.`); await load() }, { exclusive: true })
  const end = async (r: CompensationRow) => { const a = await askForm({ title: `Ngày hết hiệu lực mức lương của ${r.employeeCode}`, fields: [{ key: 'd', label: 'Ngày cuối còn hiệu lực', type: 'date', initial: today() }] }); if (a) await run(async () => { await post(`/payroll/compensations/${r.id}/end`, { effectiveTo: a.d }); await load() }, { exclusive: true }) }
  const drop = async (r: CompensationRow) => { const reason = await askText(`Lý do hủy mức lương khai sai của ${r.employeeCode}`); if (reason) await run(async () => { await post(`/payroll/compensations/${r.id}/end`, { reason }); await load() }, { exclusive: true }) }
  const day = today(), shown = rows?.filter(r => old || !r.values.effectiveTo || r.values.effectiveTo >= day), target = (v: Compensation) => [...targets.objects, ...targets.projects].find(t => t.id === (v.costObjectId ?? v.constructionProjectId))
  const code = (key: string, label: string, aliases: string[], codes: PasteColumn['codes'], optional = false): PasteColumn => ({ key, label, aliases, kind: 'code', codes, optional })
  const yes = [{ id: 'yes', code: 'Có' }, { id: 'no', code: 'Không' }, { id: 'yes', code: 'x' }], groups = Object.entries(EXPENSE_GROUPS).flatMap(([id, name]) => [{ id, code: name }, { id, code: id }])
  const columns: PasteColumn[] = [{ ...code('employee', 'Mã nhân viên', ['Mã NV', 'Mã'], staff), unique: true }, { key: 'agreedSalary', label: 'Lương thỏa thuận', kind: 'money' }, { key: 'insuranceSalary', label: 'Lương đóng bảo hiểm', kind: 'money' },
    { key: 'taxableAllowance', label: 'Phụ cấp chịu thuế', kind: 'money', optional: true }, { key: 'exemptAllowance', label: 'Phụ cấp miễn thuế', kind: 'money', optional: true }, { key: 'exemptBasis', label: 'Căn cứ miễn thuế', kind: 'text', optional: true },
    code('byDays', 'Phụ cấp theo ngày công', [], yes, true), code('social', 'Đóng BHXH, BHYT', [], yes, true), code('unemployment', 'Đóng BHTN', [], yes, true), code('group', 'Nhóm chi phí', [], groups, true),
    ...(centers.length > 0 ? [code('center', 'Bộ phận', ['Mã bộ phận'], centers.filter(c => c.isActive), true)] : [])]
  const paste = async (pasted: PasteRow[]) => {
    const a = await askForm({ title: `Khai mức lương cho ${pasted.length} người`, note: 'Mức đang mở của từng người tự đóng vào ngày trước. Cột đóng bảo hiểm để trống là có đóng.', fields: [{ key: 'd', label: 'Hiệu lực từ', type: 'date', initial: `${day.slice(0, 8)}01` }] })
    if (a) await send(pasted.map(({ cells: c }) => ({ employeeId: c.employee.value, effectiveFrom: a.d, effectiveTo: null, agreedSalary: parseMoney(c.agreedSalary.value)!, insuranceSalary: parseMoney(c.insuranceSalary.value)!, taxableAllowance: parseMoney(c.taxableAllowance.value) ?? '0', exemptAllowance: parseMoney(c.exemptAllowance.value) ?? '0',
      exemptBasis: c.exemptBasis.value || null, allowanceByDays: c.byDays.value === 'yes', joinsSocialHealth: c.social.value !== 'no', joinsUnemployment: c.unemployment.value !== 'no', expenseGroup: c.group.value || 'General', costCenterId: c.center?.value || null })))
  }
  return <>
    {info && <DoneMsg done={info} />}<ErrorBox error={error} />
    <div className="toolbar">{may && <><button className="primary" disabled={busy} onClick={() => setAdding(true)}>Khai mức lương</button><PasteLines columns={columns} disabled={busy} onAdd={r => void paste(r)} /></>}<label><input type="checkbox" checked={old} onChange={e => setOld(e.target.checked)} /> Cả mức đã hết hiệu lực</label></div>
    <div className="scroll"><table className="grid"><thead><tr><th>Nhân viên</th><th>Hiệu lực</th><th className="num">Lương thỏa thuận</th><th className="num">Lương đóng bảo hiểm</th><th className="num">Phụ cấp chịu thuế</th><th className="num">Phụ cấp miễn thuế</th><th>Bảo hiểm</th><th>Nhóm chi phí</th>{centers.length > 0 && <th>Bộ phận</th>}<th /></tr></thead>
      <tbody>{shown?.map(({ values: v, ...r }) => <tr key={r.id}><td>{r.employeeCode} – {r.employeeName}</td><td>{formatDate(v.effectiveFrom)} đến {v.effectiveTo ? formatDate(v.effectiveTo) : 'nay'}</td><td className="num">{formatMoney(v.agreedSalary)}</td><td className="num">{formatMoney(v.insuranceSalary)}</td><td className="num">{formatMoney(v.taxableAllowance)}</td>
        <td className="num" title={v.exemptBasis ?? undefined}>{formatMoney(v.exemptAllowance)}</td><td>{v.joinsSocialHealth ? v.joinsUnemployment ? 'Đủ' : 'BHXH, BHYT' : v.joinsUnemployment ? 'BHTN' : 'Không đóng'}</td><td>{EXPENSE_GROUPS[v.expenseGroup]}{target(v) && <div className="muted">{target(v)!.code} – {target(v)!.name}</div>}</td>{centers.length > 0 && <td>{centerCode(v.costCenterId) ?? ''}</td>}
        <td>{may && !v.effectiveTo && <button disabled={busy} onClick={() => end({ values: v, ...r })}>Hết hiệu lực…</button>} {may && <button disabled={busy} onClick={() => drop({ values: v, ...r })}>Hủy dòng…</button>}</td></tr>)}
        {shown?.length === 0 && <tr><td colSpan={centers.length > 0 ? 10 : 9} className="muted">Chưa có hồ sơ lương nào đang hiệu lực.</td></tr>}</tbody></table></div>
    {adding && <CompensationModal staff={staff} rows={rows ?? []} targets={targets} centers={centers} busy={busy} error={error} onSave={v => void send([v])} onClose={() => setAdding(false)} />}
  </>
}

function CompensationModal({ staff, rows, targets, centers, busy, error, onSave, onClose }: { staff: ReturnType<typeof useCatalog>['partners']; rows: CompensationRow[]; targets: Targets; centers: CostCenter[]; busy: boolean; error: unknown; onSave: (v: Partial<Compensation>) => void; onClose: () => void }) {
  const [d, setD] = useState({ employeeId: '', effectiveFrom: `${today().slice(0, 8)}01`, effectiveTo: '', agreedSalary: '', insuranceSalary: '', taxableAllowance: '', exemptAllowance: '', exemptBasis: '', allowanceByDays: false, joinsSocialHealth: true, joinsUnemployment: true, expenseGroup: 'General', costObjectId: '', constructionProjectId: '', costCenterId: '' })
  const set = (patch: Partial<typeof d>) => setD(x => ({ ...x, ...patch }))
  const choose = (employeeId: string) => { const last = rows.find(r => r.values.employeeId === employeeId)?.values   // mức gần nhất của người đó làm sẵn, đỡ gõ lại
    set({ employeeId, ...(last ? { agreedSalary: formatMoney(last.agreedSalary), insuranceSalary: formatMoney(last.insuranceSalary), taxableAllowance: formatMoney(last.taxableAllowance), exemptAllowance: formatMoney(last.exemptAllowance), exemptBasis: last.exemptBasis ?? '', allowanceByDays: last.allowanceByDays,
      joinsSocialHealth: last.joinsSocialHealth, joinsUnemployment: last.joinsUnemployment, expenseGroup: last.expenseGroup, costObjectId: last.costObjectId ?? '', constructionProjectId: last.constructionProjectId ?? '', costCenterId: last.costCenterId ?? '' } : {}) }) }
  const amount = (v: string) => parseMoney(v.trim() || '0'), values = { agreedSalary: parseMoney(d.agreedSalary), insuranceSalary: amount(d.insuranceSalary), taxableAllowance: amount(d.taxableAllowance), exemptAllowance: amount(d.exemptAllowance) }
  const ready = !!d.employeeId && !!d.effectiveFrom && Object.values(values).every(v => v !== null) && (values.exemptAllowance === '0' || !!d.exemptBasis.trim())
  const save = () => { if (ready) onSave({ ...d, ...(values as Record<keyof typeof values, string>), effectiveTo: d.effectiveTo || null, exemptBasis: d.exemptBasis.trim() || null, costObjectId: d.costObjectId || null, constructionProjectId: d.constructionProjectId || null, costCenterId: d.costCenterId || null }) }
  const Money = (key: keyof typeof values, label: string) => <label>{label}<MoneyInput value={d[key]} onChange={e => set({ [key]: e.target.value })} /></label>
  const Check = (key: 'allowanceByDays' | 'joinsSocialHealth' | 'joinsUnemployment', label: string) => <label className="inline"><input type="checkbox" checked={d[key]} onChange={e => set({ [key]: e.target.checked })} /> {label}</label>
  return <Modal title="Khai mức lương" busy={busy} onClose={onClose} onSubmit={ready ? save : undefined} footer={<><ModalClose disabled={busy} /><button className="primary" disabled={!ready || busy} onClick={save}>Lưu</button></>}>
    <ErrorBox error={error} /><p className="muted">Mức đang mở của người này tự đóng vào ngày trước ngày hiệu lực mới.</p><div className="form-grid">
      <label>Nhân viên<PartnerSelect partners={staff} value={d.employeeId} onChange={choose} ariaLabel="Nhân viên" /></label><label>Hiệu lực từ<input type="date" value={d.effectiveFrom} onChange={e => set({ effectiveFrom: e.target.value })} /></label><label>Đến (trống: còn hiệu lực)<input type="date" value={d.effectiveTo} onChange={e => set({ effectiveTo: e.target.value })} /></label>
      {Money('agreedSalary', 'Lương thỏa thuận một tháng')}{Money('insuranceSalary', 'Lương đóng bảo hiểm')}{Money('taxableAllowance', 'Phụ cấp chịu thuế')}{Money('exemptAllowance', 'Phụ cấp miễn thuế')}
      {values.exemptAllowance !== '0' && <label>Căn cứ miễn thuế<input maxLength={500} value={d.exemptBasis} onChange={e => set({ exemptBasis: e.target.value })} /></label>}
      <label>Nhóm chi phí<select value={d.expenseGroup} onChange={e => set({ expenseGroup: e.target.value, costObjectId: '', constructionProjectId: '' })}>{Object.entries(EXPENSE_GROUPS).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select></label>
      {targetOf(d.expenseGroup) === 'object' && <label>Đối tượng tập hợp chi phí<ItemSelect items={targets.objects} value={d.costObjectId} onChange={costObjectId => set({ costObjectId })} empty="Không gắn" /></label>}
      {targetOf(d.expenseGroup) === 'project' && <label>Công trình<ItemSelect items={targets.projects} value={d.constructionProjectId} onChange={constructionProjectId => set({ constructionProjectId })} empty="Không gắn" /></label>}
      {centers.length > 0 && <label title="Chi phí lương, bảo hiểm doanh nghiệp đóng của người này ghi cho bộ phận này từ ngày hiệu lực">Bộ phận<CostCenterSelect centers={centers} value={d.costCenterId} onChange={costCenterId => set({ costCenterId })} /></label>}</div>
    {Check('allowanceByDays', 'Phụ cấp tính theo ngày công thực tế')}{Check('joinsSocialHealth', 'Đóng BHXH, BHYT')}{Check('joinsUnemployment', 'Đóng BHTN')}
  </Modal>
}

// ---------------- tham số ----------------

function Policies() {
  const [rows, setRows] = useState<Policy[] | null>(null), [each, setEach] = useState<boolean | null>(null), [adding, setAdding] = useState(false)
  const { busy, error, run } = useAction(), may = usePermission('config.manage'), why = may ? undefined : 'Cần quyền Thiết lập hệ thống.'
  const load = useCallback(() => run(async () => { const [p, s] = await Promise.all([get<Policy[]>('/payroll/policies'), get<{ perEmployee: boolean }>('/payroll/deduction-setting')]); setRows(p); setEach(s.perEmployee) }), [run])
  useEffect(() => { void load() }, [load])
  const drop = async (p: Policy) => { const reason = await askText(`Lý do hủy tham số hiệu lực từ ${formatDate(p.effectiveFrom)}`); if (reason) await run(async () => { await post(`/payroll/policies/${p.id}/void`, { reason }); await load() }, { exclusive: true }) }
  const live = rows?.filter(p => !p.voidedAt) ?? []
  return <><ErrorBox error={error} />
    <div className="toolbar"><button className="primary" disabled={busy || !may} title={why} onClick={() => setAdding(true)}>Khai tham số mới</button><span className="muted">Tỷ lệ, mức trần do công ty khai theo văn bản và ngày hiệu lực. Bảng lương dùng tham số có hiệu lực tại ngày cuối kỳ lương.</span></div>
    <div className="scroll"><table className="grid"><thead><tr><th>Hiệu lực từ</th><th>Người lao động đóng</th><th>Doanh nghiệp đóng</th><th className="num">Trần BHXH, BHYT</th><th className="num">Trần BHTN</th><th>Làm thêm giờ</th><th>Miễn thuế làm thêm</th><th>Căn cứ</th><th /></tr></thead>
      <tbody>{rows?.map(p => { const n = (v: string) => formatMoney(v)
        return <tr key={p.id} className={p.voidedAt ? 'muted' : undefined}><td>{formatDate(p.effectiveFrom)}</td><td>BHXH {n(p.employeeSocialPercent)}%, BHYT {n(p.employeeHealthPercent)}%, BHTN {n(p.employeeUnemploymentPercent)}%</td><td>BHXH {n(p.employerSocialPercent)}%, BHYT {n(p.employerHealthPercent)}%, BHTN {n(p.employerUnemploymentPercent)}%, KPCĐ {n(p.employerUnionPercent)}%</td>
          <td className="num">{n(p.socialHealthCap)}</td><td className="num">{n(p.unemploymentCap)}</td><td>{n(p.overtimeWeekdayPercent)}% / {n(p.overtimeWeekendPercent)}% / {n(p.overtimeHolidayPercent)}%</td><td style={{ whiteSpace: 'normal' }}>{EXEMPTIONS[p.overtimeExemption]}<div className="muted">{p.overtimeBasis}</div></td><td style={{ whiteSpace: 'normal' }}>{p.legalBasis}</td>
          <td>{p.voidedAt ? `Đã hủy: ${p.voidReason}` : may && <button disabled={busy} onClick={() => drop(p)}>Hủy…</button>}</td></tr> })}
        {rows?.length === 0 && <tr><td colSpan={9} className="muted">Chưa có tham số nào. Phải khai trước khi tính lương.</td></tr>}</tbody></table></div>
    {each !== null && <section className="panel"><h3>Khấu trừ khác từ lương</h3><label><input type="checkbox" checked={each} disabled={busy || !may} title={why} onChange={e => { const perEmployee = e.target.checked; void run(async () => { await put('/payroll/deduction-setting', { perEmployee }); await load() }, { exclusive: true }) }} /> Ghi riêng từng người trên chứng từ lương</label>
      <p className="muted">Tài khoản theo dõi đối tượng (tạm ứng, phải thu người lao động) luôn ghi riêng từng người. Lựa chọn này chỉ dùng cho tài khoản không theo dõi đối tượng.</p></section>}
    {adding && <PolicyModal last={live[0]} onClose={saved => { setAdding(false); if (saved) void load() }} />}
  </>
}

function PolicyModal({ last, onClose }: { last?: Policy; onClose: (saved?: boolean) => void }) {
  const [d, setD] = useState(() => policyDraft(last)), { busy, error, run } = useAction(), checked = policyBody(d)
  const save = () => { if (checked.body) void run(async () => { await post('/payroll/policies', checked.body); onClose(true) }, { exclusive: true }) }
  return <Modal title="Khai tham số bảo hiểm, làm thêm giờ" busy={busy} onClose={() => onClose()} footer={<><ModalClose disabled={busy} /><button className="primary" disabled={busy || !checked.body} title={checked.error} onClick={save}>Lưu</button></>}>
    <ErrorBox error={error} />{last && <p className="muted">Số điền sẵn là số công ty đã khai từ {formatDate(last.effectiveFrom)}; sửa theo văn bản mới.</p>}
    <div className="form-grid"><label>Hiệu lực từ<input type="date" value={d.effectiveFrom} onChange={e => setD({ ...d, effectiveFrom: e.target.value })} /></label>
      <label>Căn cứ pháp lý của tỷ lệ, mức trần<input maxLength={500} value={d.legalBasis} onChange={e => setD({ ...d, legalBasis: e.target.value })} /></label>
      {POLICY_FIELDS.map(([key, label, kind]) => <label key={key}>{label}{kind === 'money' ? <MoneyInput value={d[key]} onChange={e => setD({ ...d, [key]: e.target.value })} /> : <QtyInput className="num" value={d[key]} onChange={e => setD({ ...d, [key]: e.target.value })} />}</label>)}
      <label>Tiền làm thêm giờ được miễn thuế TNCN<select value={d.overtimeExemption} onChange={e => setD({ ...d, overtimeExemption: e.target.value })}><option value="">— chọn —</option>{Object.entries(EXEMPTIONS).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select></label>
      <label>Căn cứ miễn thuế làm thêm giờ<input maxLength={500} value={d.overtimeBasis} onChange={e => setD({ ...d, overtimeBasis: e.target.value })} /></label></div>
    <p className="muted">{EXEMPTION_NOTE}</p>{checked.error && <p className="muted">{checked.error}</p>}
  </Modal>
}
