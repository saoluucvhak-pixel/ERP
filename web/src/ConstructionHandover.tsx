import { useCallback, useEffect, useState } from 'react'
import { get, post } from './api'
import { Who } from './approval'
import { askText } from './ask'
import type { ConstructionProject } from './bookform'
import { AccountSelect, DoneMsg, ErrorBox, Modal, ModalClose } from './common'
import { voucherLink, type Info } from './done'
import { emptyAsset, handoverBody, HANDOVER_KINDS, leftAfter, type AssetDraft, type HandoverKind } from './handover'
import { useAction, useCatalog } from './hooks'
import { STATUS_VI } from './labels'
import { formatDate, formatMoney, optionalDays, parseMoney, today } from './money'
import { MoneyInput } from './MoneyInput'
import { usePermission } from './perms'

interface HandoverAsset { assetNo: number; name: string; assetAccountId: string; accountCode: string; amount: string; parts: { kind: HandoverKind; amount: string }[]; journalLineId: string | null; cardId: string | null; cardCode: string | null; cardStatus: string | null }
interface Handover { id: string; projectId: string; projectCode: string; projectName: string; number: string; date: string; workItem: string; note: string | null; voucherId: string; voucherNumber: string; voucherStatus: string; total: string; assets: HandoverAsset[] }
interface Preview { lines: { accountCode: string; accountName: string; side: 'D' | 'C'; amount: string; description: string }[]; total: string; problems: string[]; fingerprint: string }
const CARD_VI: Record<string, string> = { Draft: 'nháp', Active: 'đang dùng', Disposed: 'đã ghi giảm' }

/** Quyết toán, bàn giao công trình hoàn thành: biên bản sinh chứng từ nháp sang tài khoản tài sản, ghi sổ xong thì lập thẻ tài sản từ chính biên bản. */
export function HandoverPanel({ projects, onChanged }: { projects: ConstructionProject[]; onChanged: () => void }) {
  const [list, setList] = useState<Handover[]>([]), [making, setMaking] = useState<ConstructionProject | null>(null), [card, setCard] = useState<{ handover: Handover; asset: HandoverAsset } | null>(null), [info, setInfo] = useState<Info>(null)
  const { busy, error, run } = useAction(), manage = usePermission('asset.manage'), draft = usePermission('voucher.create'), may = manage && draft
  const why = may ? undefined : 'Cần quyền quản lý tài sản và lập chứng từ.'
  const load = useCallback(() => run(async () => setList(await get<Handover[]>('/books/construction/handovers'))), [run])
  useEffect(() => { void load() }, [load])
  const done = (text: Info) => { setMaking(null); setCard(null); if (text) { setInfo(text); void load(); onChanged() } }
  const undo = async (h: Handover) => {
    const posted = h.voucherStatus === 'Posted', reason = await askText(`Lý do hủy biên bản ${h.number}`, '', { note: posted ? `Chứng từ ${h.voucherNumber} đã ghi sổ sẽ được đảo đúng ngày của nó.` : `Chứng từ ${h.voucherNumber} chưa ghi sổ sẽ được hủy.` })
    if (reason) await run(async () => { await post(`/books/construction/handovers/${h.id}/undo`, { reason }); done(`Đã hủy biên bản ${h.number}.`) }, { exclusive: true })
  }
  const left = (p: ConstructionProject, k: typeof HANDOVER_KINDS[number]) => <td key={k.key} className="num">{formatMoney(p.remaining[k.sum])}</td>
  return <section className="panel" aria-label="Bàn giao công trình" data-section="handover">
    <h3>Quyết toán, bàn giao đưa vào sử dụng</h3><DoneMsg done={info} /><ErrorBox error={error} />
    <p className="muted">Chi phí đã phân loại cho công trình trừ phần đã bàn giao. Phần nằm trên biên bản chờ ghi sổ chưa bị trừ ở bảng này nhưng không lập trùng được.</p>
    {projects.length > 0 && <div className="scroll"><table className="grid"><thead><tr><th>Công trình</th>{HANDOVER_KINDS.map(k => <th key={k.key} className="num">{k.label}</th>)}<th className="num">Chưa bàn giao</th><th /></tr></thead>
      <tbody>{projects.map(p => <tr key={p.id}><td>{p.code} – {p.name}{p.handedOverUnsplit !== '0' && <div className="muted">Có {formatMoney(p.handedOverUnsplit)} bàn giao ghi tay, chưa chia theo nội dung chi phí</div>}</td>{HANDOVER_KINDS.map(k => left(p, k))}<td className="num"><b>{formatMoney(p.remaining.total)}</b></td>
        <td><button disabled={busy || !may || p.remaining.total === '0'} title={why ?? (p.remaining.total === '0' ? 'Không còn chi phí chưa bàn giao.' : undefined)} onClick={() => { setInfo(null); setMaking(p) }}>Lập biên bản bàn giao</button></td></tr>)}</tbody></table></div>}
    {list.length > 0 && <><h4>Biên bản đã lập</h4><div className="scroll"><table className="grid"><thead><tr><th>Số</th><th>Ngày</th><th>Công trình</th><th>Hạng mục</th><th>Tài sản hình thành</th><th className="num">Giá trị</th><th>Chứng từ</th><th /></tr></thead>
      <tbody>{list.map(h => { const dead = h.voucherStatus === 'Cancelled' || h.voucherStatus === 'Reversed'
        return <tr key={h.id} className={dead ? 'muted' : undefined}><td>{h.number}</td><td>{formatDate(h.date)}</td><td>{h.projectCode}</td><td style={{ whiteSpace: 'normal' }}>{h.workItem}</td>
          <td style={{ whiteSpace: 'normal' }}>{h.assets.map(a => <div key={a.assetNo}>{a.name} ({a.accountCode}): {formatMoney(a.amount)}{' '}
            {a.cardId ? `· thẻ ${a.cardCode} ${CARD_VI[a.cardStatus ?? ''] ?? ''}` : h.voucherStatus === 'Posted' && <button disabled={!manage} title={manage ? undefined : 'Cần quyền quản lý tài sản.'} onClick={() => { setInfo(null); setCard({ handover: h, asset: a }) }}>Tạo thẻ tài sản</button>}</div>)}</td>
          <td className="num">{formatMoney(h.total)}</td><td>{h.voucherNumber} ({STATUS_VI[h.voucherStatus] ?? h.voucherStatus})</td><td>{!dead && <button disabled={busy || !manage} onClick={() => undo(h)}>Hủy biên bản…</button>}</td></tr> })}</tbody></table></div></>}
    {making && <HandoverModal project={making} onClose={done} />}
    {card && <CardModal {...card} onClose={done} />}
  </section>
}

/** Tài khoản công ty đã chọn làm mặc định cho thẻ tài sản (Thiết lập → Hạch toán tự động); chỉ điền sẵn. */
function useDefaultAccounts() {
  const { accounts } = useCatalog(), [roles, setRoles] = useState<Record<string, string>>({})
  useEffect(() => { get<{ code: string; account: string | null }[]>('/rules/account-roles').then(rs => setRoles(Object.fromEntries(rs.filter(r => r.account).map(r => [r.code, r.account!.split(' – ')[0]])))).catch(() => undefined) }, [])
  return { accounts, defaultOf: (role: string) => accounts.find(a => a.code === roles[role])?.id ?? '' }
}

function HandoverModal({ project, onClose }: { project: ConstructionProject; onClose: (done: Info) => void }) {
  const { accounts, defaultOf } = useDefaultAccounts(), { busy, error, run } = useAction()
  const [head, setHead] = useState({ date: today(), workItem: project.workItem ?? '', note: '' }), [assets, setAssets] = useState<AssetDraft[]>([emptyAsset(project.name)]), [seen, setSeen] = useState<{ of: string; preview: Preview } | null>(null)
  const filled = assets.map(a => ({ ...a, assetAccountId: a.assetAccountId || defaultOf('ASSET_COST_DEFAULT') })), { body, error: problem } = handoverBody(head, filled), key = JSON.stringify(body ?? null), preview = seen?.of === key ? seen.preview : null
  const set = (i: number, patch: Partial<AssetDraft>) => setAssets(x => x.map((a, n) => n === i ? { ...a, ...patch } : a)), left = leftAfter(project.remaining, assets)
  // Lấy phần chưa chia cho tài sản nào, cộng với phần dòng này đang giữ.
  const takeAll = (i: number) => { const rest = leftAfter(project.remaining, assets.filter((_, n) => n !== i)); set(i, { parts: Object.fromEntries(HANDOVER_KINDS.map(k => [k.key, rest[k.key] === '0' || rest[k.key].startsWith('-') ? '' : formatMoney(rest[k.key])])) as AssetDraft['parts'] }) }
  const look = () => run(async () => setSeen({ of: key, preview: await post<Preview>(`/books/construction/projects/${project.id}/handover-preview`, body) }))
  const save = () => run(async () => {
    const r = await post<{ number: string; voucherId: string }>(`/books/construction/projects/${project.id}/handovers`, { ...body, fingerprint: preview!.fingerprint })
    onClose({ text: `Đã lập biên bản ${r.number} và chứng từ nháp. ${Who()} duyệt, ghi sổ; ghi sổ xong thì tạo thẻ tài sản ở bảng Biên bản đã lập.`, links: [voucherLink(r.voucherId)] })
  }, { exclusive: true })
  return <Modal title={`Biên bản nghiệm thu bàn giao: ${project.code} – ${project.name}`} busy={busy} onClose={() => onClose(null)} dirty={assets.some(a => Object.values(a.parts).some(Boolean))} footer={<><ModalClose disabled={busy} /><button disabled={busy || !body} title={problem} onClick={look}>Xem trước bút toán</button><button className="primary" disabled={busy || !preview || preview.problems.length > 0} title={preview ? undefined : 'Xem trước bút toán rồi mới lập'} onClick={save}>Lập biên bản, chứng từ nháp</button></>}>
    <ErrorBox error={error} /><div className="form-grid"><label>Ngày bàn giao<input type="date" value={head.date} onChange={e => setHead({ ...head, date: e.target.value })} /></label><label>Hạng mục bàn giao<input maxLength={200} value={head.workItem} onChange={e => setHead({ ...head, workItem: e.target.value })} /></label>
      <label>Ghi chú<input maxLength={500} value={head.note} onChange={e => setHead({ ...head, note: e.target.value })} /></label></div>
    {filled.map((a, i) => <fieldset key={i} className="plain"><legend>Tài sản {i + 1}</legend><div className="form-grid">
      <label>Tên tài sản<input aria-label={`Tên tài sản ${i + 1}`} maxLength={200} value={a.name} onChange={e => set(i, { name: e.target.value })} /></label>
      <label>Tài khoản nguyên giá<AccountSelect accounts={accounts} value={a.assetAccountId} onChange={assetAccountId => set(i, { assetAccountId })} ariaLabel={`Tài khoản nguyên giá ${i + 1}`} /></label>
      {HANDOVER_KINDS.map(k => <label key={k.key}>{k.label}<MoneyInput aria-label={`${k.label} ${i + 1}`} value={a.parts[k.key]} onChange={e => set(i, { parts: { ...a.parts, [k.key]: e.target.value } })} /></label>)}</div>
      <button onClick={() => takeAll(i)}>Lấy toàn bộ còn lại</button> {assets.length > 1 && <button onClick={() => setAssets(x => x.filter((_, n) => n !== i))}>Bỏ tài sản này</button>}</fieldset>)}
    <div className="toolbar"><button onClick={() => setAssets(x => [...x, emptyAsset('')])}>Thêm tài sản</button><span className="muted">Còn lại sau biên bản: {HANDOVER_KINDS.map(k => `${k.label} ${formatMoney(left[k.key])}`).join('; ')}</span></div>
    {problem && <p className="muted">{problem}</p>}
    {preview?.problems.map(p => <div key={p} className="msg error">{p}</div>)}
    {preview && <table className="grid"><thead><tr><th>Tài khoản</th><th>Diễn giải</th><th className="num">Nợ</th><th className="num">Có</th></tr></thead><tbody>{preview.lines.map((l, i) => <tr key={i}><td>{l.accountCode} – {l.accountName}</td><td style={{ whiteSpace: 'normal' }}>{l.description}</td><td className="num">{l.side === 'D' ? formatMoney(l.amount) : ''}</td><td className="num">{l.side === 'C' ? formatMoney(l.amount) : ''}</td></tr>)}</tbody></table>}
  </Modal>
}

function CardModal({ handover, asset, onClose }: { handover: Handover; asset: HandoverAsset; onClose: (done: Info) => void }) {
  const { accounts, defaultOf } = useDefaultAccounts(), { busy, error, run } = useAction()
  const [d, setD] = useState({ code: '', name: asset.name, tool: asset.parts.every(p => p.kind === 'Tools'), accumulated: '', expense: '', months: '', residual: '0', start: handover.date, byDay: false })
  const set = (patch: Partial<typeof d>) => setD(x => ({ ...x, ...patch })), accumulated = d.accumulated || defaultOf('ASSET_ACCUMULATED_DEFAULT'), expense = d.expense || defaultOf(d.tool ? 'TOOL_EXPENSE_DEFAULT' : 'ASSET_EXPENSE_DEFAULT')
  const residual = parseMoney(d.residual || '0'), ready = !!d.code.trim() && !!d.name.trim() && !!d.months.trim() && !!expense && (d.tool || !!accumulated) && residual !== null && !!d.start
  const save = () => { if (ready) void run(async () => {
    const r = await post<{ code: string }>(`/books/construction/handovers/${handover.id}/assets/${asset.assetNo}/card`, { code: d.code.trim(), name: d.name.trim(), class: d.tool ? 'Tool' : 'FixedAsset', assetAccountId: asset.assetAccountId, accumulatedAccountId: d.tool ? null : accumulated, expenseAccountId: expense,
      proration: d.byDay ? 'Daily' : 'FullMonth', residualValue: residual, usefulLifeMonths: optionalDays(d.months, 'Thời gian sử dụng') ?? 0, inServiceDate: d.start, costSources: [] })
    onClose({ text: `Đã lập thẻ nháp ${r.code} từ biên bản ${handover.number}. ${Who()} bấm Ghi tăng ở màn ${d.tool ? 'Công cụ dụng cụ' : 'Tài sản cố định'}.`, links: [{ label: `Mở thẻ ${r.code}`, screen: d.tool ? 'tools' : 'assets', intent: { tab: 'cards' } }] })
  }, { exclusive: true }) }
  return <Modal title={`Tạo thẻ tài sản từ biên bản ${handover.number}`} busy={busy} onClose={() => onClose(null)} onSubmit={ready ? save : undefined} footer={<><ModalClose disabled={busy} /><button className="primary" disabled={!ready || busy} onClick={save}>Lập thẻ</button></>}>
    <ErrorBox error={error} /><p>Nguyên giá <b>{formatMoney(asset.amount)}</b> lấy đúng dòng Nợ {asset.accountCode} của chứng từ {handover.voucherNumber}.</p><div className="form-grid">
      <label>Mã thẻ<input value={d.code} onChange={e => set({ code: e.target.value })} /></label><label>Tên tài sản<input maxLength={200} value={d.name} onChange={e => set({ name: e.target.value })} /></label>
      <label>Loại thẻ<select value={d.tool ? 'Tool' : 'FixedAsset'} onChange={e => set({ tool: e.target.value === 'Tool', expense: '' })}><option value="FixedAsset">Tài sản cố định</option><option value="Tool">Công cụ dụng cụ</option></select></label>
      {!d.tool && <label>Tài khoản hao mòn<AccountSelect accounts={accounts} value={accumulated} onChange={accumulated => set({ accumulated })} ariaLabel="Tài khoản hao mòn" /></label>}
      <label>Tài khoản chi phí<AccountSelect accounts={accounts} value={expense} onChange={expense => set({ expense })} ariaLabel="Tài khoản chi phí" /></label>
      <label>Thời gian sử dụng (tháng)<input inputMode="numeric" className="num" value={d.months} onChange={e => set({ months: e.target.value })} /></label><label>Giá trị thu hồi<MoneyInput value={d.residual} onChange={e => set({ residual: e.target.value })} /></label>
      <label>Ngày đưa vào sử dụng<input type="date" value={d.start} onChange={e => set({ start: e.target.value })} /></label>
      <label>Tháng đầu và tháng cuối<select value={d.byDay ? 'day' : 'month'} onChange={e => set({ byDay: e.target.value === 'day' })}><option value="month">Tính tròn tháng</option><option value="day">Tính theo ngày</option></select></label></div>
    <p className="muted">Thẻ dùng phương pháp đường thẳng, ghi sổ hằng tháng. Cần phương pháp khác thì lập thẻ ở màn Tài sản cố định và chọn cùng bút toán này làm nguồn nguyên giá.</p>
  </Modal>
}
