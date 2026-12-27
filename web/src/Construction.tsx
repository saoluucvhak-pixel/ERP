import { useCallback, useEffect, useState } from 'react'
import { api, get, post, put } from './api'
import { askConfirm } from './ask'
import type { ConstructionProject } from './bookform'
import { DoneMsg, ErrorBox, Modal, ModalClose } from './common'
import { HandoverPanel } from './ConstructionHandover'
import { useFresh } from './fresh'
import { useAction } from './hooks'
import { addMoney, formatDate, formatMoney, parseMoney, subMoney } from './money'
import { MoneyInput } from './MoneyInput'
import { usePermission } from './perms'

type Kind = 'Building' | 'EquipmentToInstall' | 'EquipmentReady' | 'Tools' | 'Other' | 'Handover'
const KIND: Record<Kind, string> = { Building: 'Xây lắp', EquipmentToInstall: 'Thiết bị cần lắp', EquipmentReady: 'Thiết bị không cần lắp', Tools: 'Công cụ, dụng cụ', Other: 'Chi phí khác', Handover: 'Bàn giao, quyết toán' }
interface Part { projectId: string; kind: Kind; amount: string }
interface Line { journalLineId: string; voucherId: string; voucherNumber: string; postingDate: string; accountCode: string; counterAccounts: string; description: string | null; credit: boolean; amount: string; opening: boolean; follows: boolean; parts: Part[] }

/** Khai công trình và phân loại các dòng tài khoản 241 theo công trình, nội dung chi phí, để lập sổ S52. Không đổi bút toán. */
export function ConstructionSetup({ projects, from, to, onChanged }: { projects: ConstructionProject[]; from: string; to: string; onChanged: () => void }) {
  const [onlyOpen, setOnlyOpen] = useState(true), [editing, setEditing] = useState<ConstructionProject | 'new' | null>(null), [splitting, setSplitting] = useState<Line | null>(null), [info, setInfo] = useState<string | null>(null)
  const { value: lines, load } = useFresh<Line[]>(`${from}|${to}|${onlyOpen}`), { busy, error, run } = useAction()
  const canDraft = usePermission('voucher.create'), canConfig = usePermission('config.manage'), allowed = canDraft || canConfig, why = allowed ? undefined : 'Cần quyền lập chứng từ hoặc thiết lập hệ thống.'
  const valid = from >= '1900' && from <= to
  const reload = useCallback(() => { if (valid) void run(() => load(() => get<Line[]>(`/books/construction/lines?from=${from}&to=${to}&onlyOpen=${onlyOpen}`))) }, [run, load, from, to, onlyOpen, valid])
  useEffect(() => { reload() }, [reload])
  const done = (text?: string) => { setEditing(null); setSplitting(null); if (text) { setInfo(text); reload(); onChanged() } }
  const remove = (p: ConstructionProject) => run(async () => { if (!await askConfirm('Xóa công trình', `Xóa công trình ${p.code} – ${p.name}?`, 'Xóa', true)) return; await api('DELETE', `/books/construction/projects/${p.id}?rowVersion=${p.rowVersion}`); done(`Đã xóa công trình ${p.code}.`) }, { exclusive: true })
  const name = (id: string) => projects.find(p => p.id === id)?.code ?? '?'
  return <>
    <DoneMsg done={info} />
    <section className="panel" aria-label="Công trình">
      <div className="toolbar"><h3>Công trình</h3><button disabled={!allowed} title={why} onClick={() => setEditing('new')}>Thêm công trình</button></div>
      {projects.length > 0 && <div className="scroll"><table className="grid"><thead><tr><th>Mã</th><th>Dự án</th><th>Công trình (HMCT)</th><th>Khởi công</th><th>Hoàn thành</th><th className="num">Tổng dự toán</th><th className="num">Chi phí đã phân loại</th><th className="num">Đã bàn giao</th><th /></tr></thead>
        <tbody>{projects.map(p => <tr key={p.id}><td>{p.code}</td><td>{p.name}</td><td>{p.workItem}</td><td>{formatDate(p.startedOn)}</td><td>{formatDate(p.completedOn)}</td><td className="num">{formatMoney(p.budget)}</td><td className="num">{formatMoney(p.spent)}</td><td className="num">{formatMoney(p.handedOver)}</td>
          <td><button disabled={!allowed} title={why} onClick={() => setEditing(p)}>Sửa</button> <button disabled={!allowed || busy} title={why} onClick={() => remove(p)}>Xóa</button></td></tr>)}</tbody></table></div>}
    </section>
    <HandoverPanel projects={projects} onChanged={() => { reload(); onChanged() }} />
    <section className="panel" aria-label="Phân loại chi phí xây dựng">
      <div className="toolbar"><h3>Phân loại chi phí theo công trình</h3><label><input type="checkbox" checked={onlyOpen} onChange={e => setOnlyOpen(e.target.checked)} /> Chỉ dòng chưa phân loại</label></div>
      <p className="muted">Các dòng của tài khoản 241 trong khoảng ngày đang xem. Phân loại chỉ để lập sổ, không đổi bút toán.</p>
      <ErrorBox error={error} />
      {lines?.length === 0 && <p className="muted">{onlyOpen ? 'Không còn dòng nào chưa phân loại trong khoảng ngày này.' : 'Tài khoản 241 không có dòng nào trong khoảng ngày này.'}</p>}
      {!!lines?.length && <div className="scroll"><table className="grid"><thead><tr><th>Ngày ghi sổ</th><th>Chứng từ</th><th>Diễn giải</th><th>Tài khoản</th><th>Đối ứng</th><th className="num">Nợ</th><th className="num">Có</th><th>Phân loại</th><th /></tr></thead>
        <tbody>{lines.map(l => <tr key={l.journalLineId}><td>{formatDate(l.postingDate)}</td><td>{l.voucherNumber}</td><td>{l.description}{l.opening && ' (số dư đầu kỳ)'}</td><td>{l.accountCode}</td><td>{l.counterAccounts}</td><td className="num">{l.credit ? '' : formatMoney(l.amount)}</td><td className="num">{l.credit ? formatMoney(l.amount) : ''}</td>
          <td>{l.parts.map(p => <div key={p.projectId + p.kind}>{name(p.projectId)} · {KIND[p.kind]}: {formatMoney(p.amount)}</div>)}</td>
          <td>{l.follows ? <span className="muted">Theo chứng từ gốc</span> : <button disabled={!allowed || projects.length === 0} title={why ?? (projects.length === 0 ? 'Thêm công trình trước.' : undefined)} onClick={() => setSplitting(l)}>Phân loại</button>}</td></tr>)}</tbody></table></div>}
    </section>
    {editing && <ProjectEditor project={editing === 'new' ? null : editing} onClose={done} />}
    {splitting && <SplitEditor line={splitting} projects={projects} onClose={done} />}
  </>
}

function ProjectEditor({ project, onClose }: { project: ConstructionProject | null; onClose: (saved?: string) => void }) {
  const [start] = useState(() => ({ code: project?.code ?? '', name: project?.name ?? '', workItem: project?.workItem ?? '', startedOn: project?.startedOn ?? '', completedOn: project?.completedOn ?? '', budget: project?.budget ? formatMoney(project.budget) : '' }))
  const [draft, setDraft] = useState(start), { busy, error, run } = useAction(), dirty = JSON.stringify(draft) !== JSON.stringify(start)
  const set = (patch: Partial<typeof start>) => setDraft(d => ({ ...d, ...patch }))
  const save = () => run(async () => {
    const budget = draft.budget.trim() ? parseMoney(draft.budget) : null
    if (draft.budget.trim() && budget === null) throw new Error('Tổng dự toán không hợp lệ.')
    const body = { code: draft.code, name: draft.name, workItem: draft.workItem || null, startedOn: draft.startedOn || null, completedOn: draft.completedOn || null, budget, rowVersion: project?.rowVersion ?? 0 }
    await (project ? put(`/books/construction/projects/${project.id}`, body) : post('/books/construction/projects', body))
    onClose(`Đã lưu công trình ${draft.code}.`)
  }, { exclusive: true })
  const ok = !!draft.code.trim() && !!draft.name.trim() && dirty
  return <Modal title={project ? `Sửa công trình ${project.code}` : 'Thêm công trình'} onClose={() => onClose()} busy={busy} dirty={dirty} onSubmit={ok ? save : undefined} footer={<><button className="primary" disabled={busy || !ok} onClick={save}>Lưu</button><ModalClose disabled={busy} /></>}>
    <ErrorBox error={error} />
    <div className="form-grid">
      <label>Mã công trình<input value={draft.code} onChange={e => set({ code: e.target.value })} /></label><label>Tên dự án<input value={draft.name} onChange={e => set({ name: e.target.value })} /></label>
      <label>Công trình, hạng mục<input value={draft.workItem} onChange={e => set({ workItem: e.target.value })} /></label><label>Tổng dự toán<MoneyInput value={draft.budget} onChange={e => set({ budget: e.target.value })} /></label>
      <label>Ngày khởi công<input type="date" value={draft.startedOn} onChange={e => set({ startedOn: e.target.value })} /></label><label>Ngày hoàn thành<input type="date" value={draft.completedOn} onChange={e => set({ completedOn: e.target.value })} /></label>
    </div>
  </Modal>
}

function SplitEditor({ line, projects, onClose }: { line: Line; projects: ConstructionProject[]; onClose: (saved?: string) => void }) {
  const [start] = useState<Part[]>(() => line.parts.length ? line.parts.map(p => ({ ...p, amount: formatMoney(p.amount) })) : [{ projectId: projects.length === 1 ? projects[0].id : '', kind: line.credit ? 'Handover' : 'Building', amount: formatMoney(line.amount) }])
  const [parts, setParts] = useState(start), { busy, error, run } = useAction(), dirty = JSON.stringify(parts) !== JSON.stringify(start)
  const left = subMoney(line.amount, addMoney(parts.map(p => parseMoney(p.amount) ?? '0'))), set = (i: number, patch: Partial<Part>) => setParts(x => x.map((p, k) => (k === i ? { ...p, ...patch } : p)))
  const send = (list: Part[], text: string) => run(async () => {
    const body = list.map(p => { const amount = parseMoney(p.amount); if (!p.projectId) throw new Error('Chọn công trình cho từng phần.'); if (amount === null) throw new Error('Số tiền từng phần không hợp lệ.'); return { ...p, amount } })
    await put(`/books/construction/lines/${line.journalLineId}`, { parts: body }); onClose(text)
  }, { exclusive: true })
  return <Modal title={`Phân loại ${line.voucherNumber}: ${line.credit ? 'ghi Có' : 'ghi Nợ'} ${line.accountCode} ${formatMoney(line.amount)}`} onClose={() => onClose()} busy={busy} dirty={dirty} footer={<>
    <button className="primary" disabled={busy || left !== '0' || parts.length === 0} onClick={() => send(parts, `Đã phân loại chứng từ ${line.voucherNumber}.`)}>Lưu</button>
    {line.parts.length > 0 && <button disabled={busy} onClick={() => send([], `Đã bỏ phân loại chứng từ ${line.voucherNumber}.`)}>Bỏ phân loại</button>}<ModalClose disabled={busy} /></>}>
    <ErrorBox error={error} />
    <table className="grid"><thead><tr><th>Công trình</th><th>Nội dung chi phí</th><th className="num">Số tiền</th><th /></tr></thead><tbody>{parts.map((p, i) => <tr key={i}>
      <td><select aria-label={`Công trình ${i + 1}`} value={p.projectId} onChange={e => set(i, { projectId: e.target.value })}><option value="">— chọn —</option>{projects.map(x => <option key={x.id} value={x.id}>{x.code} – {x.name}</option>)}</select></td>
      <td><select aria-label={`Nội dung ${i + 1}`} value={p.kind} onChange={e => set(i, { kind: e.target.value as Kind })}>{(Object.keys(KIND) as Kind[]).filter(k => line.credit || k !== 'Handover').map(k => <option key={k} value={k}>{KIND[k]}</option>)}</select></td>
      <td><MoneyInput aria-label={`Số tiền ${i + 1}`} value={p.amount} onChange={e => set(i, { amount: e.target.value })} /></td><td><button disabled={parts.length === 1} onClick={() => setParts(x => x.filter((_, k) => k !== i))}>Bớt</button></td></tr>)}</tbody></table>
    <div className="toolbar"><button onClick={() => setParts(x => [...x, { projectId: x.at(-1)?.projectId ?? '', kind: 'Other', amount: left.startsWith('-') || left === '0' ? '' : formatMoney(left) }])}>Thêm phần</button><span className={left === '0' ? 'muted' : ''}>Còn lại: {formatMoney(left)}</span></div>
    {line.credit && <p className="muted">Chọn Bàn giao, quyết toán khi kết chuyển giá trị công trình hoàn thành. Chọn nội dung chi phí khi giảm chi phí đã ghi.</p>}
  </Modal>
}
