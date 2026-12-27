import { useCallback, useEffect, useMemo, useState } from 'react'
import { api, get, post, put, type Account } from './api'
import { askConfirm } from './ask'
import { AccountSelect, ErrorBox, ExportButton, Modal, ModalClose } from './common'
import { useAction, useCatalog } from './hooks'
import { formatDate, formatMoney, optionalDays, optionalRate, parseMoney, today } from './money'
import { MoneyInput } from './MoneyInput'
import { QtyInput } from './QtyInput'
import { useFresh } from './fresh'
import { matchesQuery } from './filter'
import { CARD_TAB, cardKindOf, type AllocationKind } from './allocation'
import { CATALOGS, METHOD_CODE, METHOD_NUM, useGroups, type GroupRow } from './groupdata'
import { branchOf, effectiveDefaults, visibleTree } from './grouptree'
import { confirmSimilar } from './similar'
import { useOpenGuard } from './unsaved'
import { intentTab } from './opentarget'

type Catalog = (typeof CATALOGS)[number]
interface Entity { id: string; code: string; name: string }
interface Member { entityId: string; code: string; name: string; otherGroupIds: string[] }
interface Summary { columns: { key: string; label: string }[]; rows: { groupId: string | null; code: string; name: string; level: number; count: number; values: Record<string, number> }[]; ungroupedValues: Record<string, number>; ungroupedCount: number }

/** Mục có thể xếp vào nhóm của loại danh mục đang xem; thẻ tài sản chỉ lấy đúng loại của tab. */
async function entitiesOf(c: Catalog): Promise<Entity[]> {
  if (c.domain === 'Partner') return get<Entity[]>('/partners')
  if (c.domain === 'Item') return get<Entity[]>('/items')
  if (c.domain === 'Warehouse') return get<Entity[]>('/warehouses')
  return (await get<(Entity & { class: 'FixedAsset' | 'Tool'; kind?: AllocationKind | null })[]>(`/assets?asOf=${today()}`)).filter(a => cardKindOf(a) === c.kind)
}

/** Nhóm danh mục nhiều cấp: cây nhóm, thành viên (một mục thuộc nhiều nhóm), báo cáo theo nhóm. */
export function GroupsView() {
  const [key, setKey] = useState('Partner')
  const [tab, setTab] = useState(() => intentTab(['tree', 'report'], 'tree'))
  const catalog = CATALOGS.find(c => c.key === key)!
  return (
    <>
      <div className="toolbar"><h2>Nhóm danh mục</h2>
        {CATALOGS.map(c => <button key={c.key} className={key === c.key ? 'primary' : ''} onClick={() => setKey(c.key)}>{c.label}</button>)}
      </div>
      <div className="toolbar">
        <button className={tab === 'tree' ? 'primary' : ''} onClick={() => setTab('tree')}>Cây nhóm, thành viên</button>
        <button className={tab === 'report' ? 'primary' : ''} onClick={() => setTab('report')}>Báo cáo theo nhóm</button></div>
      {tab === 'tree' ? <Tree key={key} catalog={catalog} /> : <Report key={key} catalog={catalog} />}
    </>
  )
}

const blankForm = (parentId: string, kind: string) => ({ id: null as string | null, code: '', name: '', parentId, note: '', active: true, limit: '', days: '', vat: '', kind, aAsset: '', aAccum: '', aExp: '', aLife: '', aMethod: '', unit: '', iStock: '', iRevenue: '', iExp: '' })
type GroupForm = ReturnType<typeof blankForm>
const formOf = (g: GroupRow): GroupForm => ({ id: g.id, code: g.code, name: g.name, parentId: g.parentId ?? '', note: g.note ?? '', active: g.isActive, limit: formatMoney(g.defaultCreditLimit), days: g.defaultPaymentTermsDays?.toString() ?? '', vat: formatMoney(g.defaultVatRate), kind: g.assetKind ?? '',
  aAsset: g.asset?.assetAccountId ?? '', aAccum: g.asset?.accumulatedAccountId ?? '', aExp: g.asset?.expenseAccountId ?? '', aLife: g.asset?.usefulLifeMonths?.toString() ?? '', aMethod: g.asset?.method ? METHOD_CODE[g.asset.method] : '',
  unit: g.item?.unit ?? '', iStock: g.item?.inventoryAccountId ?? '', iRevenue: g.item?.revenueAccountId ?? '', iExp: g.item?.expenseAccountId ?? '' })
const METHOD_VI: Record<string, string> = { StraightLine: 'Đường thẳng theo tháng', TimeBased: 'Theo thời gian (số ngày)', UnitsOfProduction: 'Theo sản lượng', DecliningBalance: 'Số dư giảm dần' }
const PICK_LIMIT = 300

/** Các mặc định đang có hiệu lực của nhóm, ghi rõ ô nào lấy từ nhóm cha. */
function EffectiveDefaults({ group, byId, accounts, catalog }: { group: GroupRow; byId: Record<string, GroupRow>; accounts: Account[]; catalog: Catalog }) {
  const { value: v, from } = effectiveDefaults(byId, group.id)
  const account = (id?: string | null) => (id ? accounts.find(a => a.id === id)?.code ?? '(không còn)' : null)
  const all: [string, string, string | null | undefined][] = catalog.domain === 'Partner' ? [['creditLimit', 'Hạn mức tín dụng', v.creditLimit && formatMoney(v.creditLimit)], ['termsDays', 'Hạn thanh toán', v.termsDays == null ? null : `${v.termsDays} ngày`]]
    : catalog.domain === 'Item' ? [['unit', 'ĐVT', v.unit], ['inventoryAccountId', 'TK kho', account(v.inventoryAccountId)], ['revenueAccountId', 'TK doanh thu', account(v.revenueAccountId)], ['expenseAccountId', 'TK chi phí', account(v.expenseAccountId)], ['vatRate', 'Thuế GTGT', v.vatRate && `${formatMoney(v.vatRate)}%`]]
      : catalog.domain === 'Asset' ? [['assetAccountId', catalog.kind === 'Prepaid' ? 'TK chi phí trả trước' : 'TK tài sản', account(v.assetAccountId)], ...(catalog.kind === 'FixedAsset' ? [['accumulatedAccountId', 'TK hao mòn', account(v.accumulatedAccountId)] as [string, string, string | null]] : []), ['expenseAccountId', 'TK chi phí', account(v.expenseAccountId)],
        ['usefulLifeMonths', 'Số tháng', v.usefulLifeMonths?.toString()], ['method', 'Phương pháp', v.method ? METHOD_VI[METHOD_CODE[v.method]] : null]] : []
  const set = all.filter(([, , x]) => x)
  if (all.length === 0) return null
  return <p className="muted">{set.length === 0 ? 'Chưa khai mặc định cho nhóm này và các nhóm cha.' : <>Mặc định đang dùng: {set.map(([k, label, x], i) => <span key={k}>{i > 0 && ' · '}{label} <b>{x}</b>{from[k] !== group.code && ` (theo ${from[k]})`}</span>)}</>}</p>
}

function Tree({ catalog }: { catalog: Catalog }) {
  const { domain, kind } = catalog
  const g = useGroups(domain, kind)
  const [selId, setSel] = useState<string | null>(null)
  const [closed, setClosed] = useState<Set<string>>(new Set())
  const [find, setFind] = useState('')
  const [members, setMembers] = useState<Member[]>([])
  const [mq, setMq] = useState('')
  const [picked, setPicked] = useState<Set<string>>(new Set())
  const [entities, setEntities] = useState<Entity[]>([])
  const [form, setForm] = useState<GroupForm | null>(null)
  const [add, setAdd] = useState<Set<string> | null>(null)
  const [q, setQ] = useState('')
  const [loose, setLoose] = useState(true)   // khi thêm thành viên: chỉ hiện mục chưa thuộc nhóm nào
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  const { accounts } = useCatalog()
  useEffect(() => { entitiesOf(catalog).then(setEntities).catch(() => setEntities([])) }, [catalog])
  const loadMembers = useCallback(async (id: string | null) => setMembers(id ? await get<Member[]>(`/groups/by-id/${id}/members?includeDescendants=true`) : []), [])
  useEffect(() => { run(() => loadMembers(selId)) }, [selId, g.links, loadMembers, run])
  const choose = (id: string | null) => { setSel(id); setPicked(new Set()); setMq('') }
  const act = (msg: string, fn: () => Promise<unknown>) => run(async () => { await fn(); setInfo(msg); setPicked(new Set()); await g.reload() })
  const current = selId ? g.byId[selId] ?? null : null
  const shared = current?.domain === 'Asset' && !current.assetKind
  const direct = useMemo(() => new Set(g.links.filter(l => l.groupId === selId).map(l => l.entityId)), [g.links, selId])
  const grouped = useMemo(() => new Set(g.links.map(l => l.entityId)), [g.links])
  const inside = useMemo(() => new Set(members.map(m => m.entityId)), [members])
  const rows = visibleTree(g.tree, closed, find)
  const ungrouped = entities.filter(e => !grouped.has(e.id)).length
  const shownMembers = members.filter(m => matchesQuery(`${m.code} ${m.name}`, null, mq))
  const removable = shownMembers.filter(m => direct.has(m.entityId))
  const candidates = add ? entities.filter(e => !inside.has(e.id) && (!loose || !grouped.has(e.id)) && matchesQuery(`${e.code} ${e.name}`, null, q)) : []
  const dirty = useOpenGuard(form, form ? form.id ?? 'new' : null)
  const parentKind = form?.parentId ? g.byId[form.parentId]?.assetKind : null
  const names = (ids: string[]) => ids.map(i => g.byId[i]?.code).filter(Boolean).join(', ')

  const save = () => run(async () => {
    if (!form) return
    const limit = form.limit.trim() ? parseMoney(form.limit) : null
    const days = optionalDays(form.days, 'Hạn thanh toán mặc định'), life = optionalDays(form.aLife, 'Thời gian sử dụng mặc định')
    if (form.limit.trim() && limit == null) throw new Error('Hạn mức tín dụng không hợp lệ.')
    const vat = optionalRate(form.vat, 'Thuế suất GTGT mặc định')
    if ((!form.id || form.name.trim() !== g.byId[form.id]?.name) && !await confirmSimilar(`${domain}Group`, form.name, { excludeId: form.id || undefined })) return
    const body = { name: form.name, parentId: form.parentId || null, note: form.note || null, defaultCreditLimit: limit, defaultPaymentTermsDays: days, defaultVatRate: vat, assetKind: domain === 'Asset' ? parentKind || form.kind || null : null,
      asset: domain === 'Asset' ? { assetAccountId: form.aAsset || null, accumulatedAccountId: form.aAccum || null, expenseAccountId: form.aExp || null, usefulLifeMonths: life, method: form.aMethod ? METHOD_NUM[form.aMethod] : null } : null,
      item: domain === 'Item' ? { unit: form.unit.trim() || null, inventoryAccountId: form.iStock || null, revenueAccountId: form.iRevenue || null, expenseAccountId: form.iExp || null } : null }
    let id = form.id
    if (id) await put(`/groups/by-id/${id}`, { ...body, isActive: form.active })
    else id = (await post<{ id: string }>('/groups', { ...body, domain, code: form.code })).id
    setForm(null); setInfo(`Đã lưu nhóm ${form.code}.`); await g.reload(); choose(id)
    if (form.parentId) setClosed(s => { const n = new Set(s); n.delete(form.parentId); return n })
  })
  const plain = (a: { cashKind: string; openItemNature: string; requiresPartner: boolean }) => a.cashKind === 'None' && a.openItemNature === 'None' && !a.requiresPartner
  const parents = form ? g.options.filter(o => !(form.id && branchOf(g.tree, form.id).has(o.value))) : []
  return (
    <>
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok">{info}</div>}
      <div className="toolbar"><button className="primary" onClick={() => setForm(blankForm('', kind ?? ''))}>Tạo nhóm mới</button>
        {current && <button onClick={() => setForm(blankForm(current.id, current.assetKind ?? ''))}>Thêm nhóm con của {current.code}</button>}
        {current && <button onClick={() => setForm(formOf(current))}>Sửa nhóm {current.code}</button>}
        {current && <button disabled={busy || current.children > 0 || current.directMembers > 0} title="Chỉ xóa được nhóm không có nhóm con và thành viên" onClick={async () => { if (await askConfirm(`Xóa nhóm ${current.code}?`, `Nhóm ${current.code} – ${current.name} sẽ bị xóa khỏi danh mục.`, 'Xóa nhóm', true)) act('Đã xóa nhóm.', async () => { await api('DELETE', `/groups/by-id/${current.id}`); choose(null) }) }}>Xóa</button>}
        {current && <button onClick={() => choose(null)}>Bỏ chọn</button>}
        <span className="muted">{g.tree.length} nhóm · {entities.length} mục, {ungrouped} mục chưa thuộc nhóm nào</span></div>
      <div className="form-row" style={{ alignItems: 'flex-start' }}>
        <div className="panel" style={{ flex: '1 1 320px' }}>
          <div className="toolbar"><strong>Cây nhóm {catalog.label.toLowerCase()}</strong>
            {g.tree.some(x => x.parentId) && <button onClick={() => setClosed(closed.size ? new Set() : new Set(g.tree.filter(x => x.children > 0).map(x => x.id)))}>{closed.size ? 'Mở hết' : 'Thu gọn hết'}</button>}</div>
          {g.tree.length > 0 && <input type="search" aria-label="Tìm nhóm" placeholder="Tìm mã, tên nhóm (không cần dấu)" value={find} onChange={e => setFind(e.target.value)} style={{ width: '100%', marginBottom: 6 }} />}
          {g.tree.length === 0 && <p className="muted">Chưa có nhóm. Bấm “Tạo nhóm mới”, hoặc dựng cả cây từ Excel ở Danh mục → Nhập từ Excel/CSV.</p>}
          {g.tree.length > 0 && rows.length === 0 && <p className="muted">Không có nhóm khớp.</p>}
          {rows.map(x => { const kids = x.children > 0 && !find.trim(); return <div key={x.id} style={{ display: 'flex', marginLeft: 18 * x.level, marginBottom: 2 }}>
            <button type="button" className="link" style={{ width: 22, visibility: kids ? undefined : 'hidden' }} aria-expanded={!closed.has(x.id)} aria-label={`${closed.has(x.id) ? 'Mở' : 'Thu gọn'} nhóm ${x.code}`} onClick={() => setClosed(s => { const n = new Set(s); if (!n.delete(x.id)) n.add(x.id); return n })}>{closed.has(x.id) ? '▸' : '▾'}</button>
            <button type="button" className={current?.id === x.id ? 'primary' : ''} style={{ opacity: x.isActive ? 1 : 0.6, textAlign: 'left' }} onClick={() => choose(x.id)}>
              {x.code} – {x.name} <span className={current?.id === x.id ? undefined : 'muted'}>({x.allMembers}){x.domain === 'Asset' && !x.assetKind ? ' dùng chung' : ''}{x.isActive ? '' : ' ngừng'}</span></button></div> })}
        </div>
        <div className="panel" style={{ flex: '2 1 420px' }}>
          {!current && <p className="muted">Chọn một nhóm để xem thành viên (gồm cả nhóm con).</p>}
          {current && <>
            <strong>{current.code} – {current.name}</strong> <span className="muted">{current.isActive ? '' : '(ngừng dùng) '}· {current.allMembers} thành viên (trực tiếp {current.directMembers})</span>
            {current.note && <p className="muted">{current.note}</p>}
            <EffectiveDefaults group={current} byId={g.byId} accounts={accounts} catalog={catalog} />
            {shared && <p className="muted">Nhóm dùng chung cho tài sản cố định, công cụ dụng cụ và chi phí trả trước nên hiện ở cả ba loại. Bấm “Sửa nhóm” để chọn riêng một loại.</p>}
            <div className="toolbar"><button className="primary" disabled={!current.isActive} onClick={() => { setAdd(new Set()); setQ(''); setLoose(ungrouped > 0) }}>Thêm thành viên</button>
              {members.length > 0 && <input type="search" aria-label="Tìm thành viên" placeholder="Tìm thành viên" value={mq} onChange={e => { setMq(e.target.value); setPicked(new Set()) }} />}
              {picked.size > 0 && <button disabled={busy} onClick={() => act(`Đã bỏ ${picked.size} mục khỏi nhóm ${current.code}.`, () => post(`/groups/by-id/${current.id}/members/remove`, { entityIds: [...picked] }))}>Bỏ {picked.size} mục đã chọn khỏi nhóm</button>}
              <ExportButton fileName={`Nhom_${current.code}`} sheet={current.code} title={`Thành viên nhóm ${current.code} – ${current.name}`} subtitle={`${shownMembers.length} thành viên`} disabled={shownMembers.length === 0} columns={[{ header: 'Mã', width: 16 }, { header: 'Tên', width: 36 }, { header: 'Thuộc thêm nhóm', width: 30 }]}
                rows={shownMembers.map(m => [m.code, m.name, names(m.otherGroupIds)])} /></div>
            <div className="scroll" style={{ maxHeight: 520 }}><table className="grid">
              <thead><tr><th><input type="checkbox" aria-label="Chọn mọi thành viên trực tiếp đang hiện" disabled={removable.length === 0} checked={removable.length > 0 && removable.every(m => picked.has(m.entityId))} onChange={e => setPicked(new Set(e.target.checked ? removable.map(m => m.entityId) : []))} /></th><th>Mã</th><th>Tên</th><th>Thuộc thêm nhóm</th><th /></tr></thead>
              <tbody>{shownMembers.map(m => <tr key={m.entityId}><td>{direct.has(m.entityId) && <input type="checkbox" aria-label={`Chọn ${m.code}`} checked={picked.has(m.entityId)} onChange={e => setPicked(s => { const n = new Set(s); if (e.target.checked) n.add(m.entityId); else n.delete(m.entityId); return n })} />}</td>
                <td>{m.code}</td><td>{m.name}</td><td>{names(m.otherGroupIds)}</td>
                <td>{direct.has(m.entityId) ? <button disabled={busy} onClick={() => act('Đã bỏ khỏi nhóm.', () => post(`/groups/by-id/${current.id}/members/remove`, { entityIds: [m.entityId] }))}>Bỏ khỏi nhóm</button> : <span className="muted">qua nhóm con</span>}</td></tr>)}
                {shownMembers.length === 0 && <tr><td colSpan={5} className="muted">{members.length ? 'Không có thành viên khớp.' : 'Chưa có thành viên.'}</td></tr>}</tbody>
            </table></div>
          </>}
        </div>
      </div>

      {form && <Modal title={form.id ? `Sửa nhóm ${form.code}` : `Thêm nhóm ${catalog.label.toLowerCase()}`} onClose={() => setForm(null)} busy={busy} dirty={dirty}
        footer={<><ModalClose /><button className="primary" disabled={busy || !form.name.trim() || (!form.id && !form.code.trim())} onClick={save}>Lưu</button></>}>
        <ErrorBox error={error} />
        <div className="form-row">
          <label>Mã nhóm<input value={form.code} disabled={!!form.id} maxLength={20} onChange={e => setForm({ ...form, code: e.target.value.toUpperCase() })} placeholder="KV-DN, GO-KEO…" /></label>
          <label style={{ flex: 1 }}>Tên nhóm<input value={form.name} onChange={e => setForm({ ...form, name: e.target.value })} /></label>
          <label>Nhóm cha<select value={form.parentId} onChange={e => setForm({ ...form, parentId: e.target.value })}><option value="">— nhóm gốc —</option>{parents.map(o => <option key={o.value} value={o.value}>{o.label}</option>)}</select></label>
          {domain === 'Asset' && kind && <label>Dùng cho<select value={parentKind || form.kind} disabled={!!parentKind} title={parentKind ? 'Nhóm con theo loại của nhóm cha' : undefined} onChange={e => setForm({ ...form, kind: e.target.value })}><option value={kind}>{CARD_TAB[kind]}</option><option value="">Cả ba loại tài sản</option></select></label>}
        </div>
        <label style={{ display: 'block' }}>Ghi chú<input style={{ width: '100%' }} value={form.note} onChange={e => setForm({ ...form, note: e.target.value })} /></label>
        {domain === 'Partner' && <>
          <div className="form-row">
            <label>Hạn mức tín dụng mặc định (VND)<MoneyInput value={form.limit} onChange={e => setForm({ ...form, limit: e.target.value })} /></label>
            <label>Hạn thanh toán mặc định (ngày)<input inputMode="numeric" value={form.days} onChange={e => setForm({ ...form, days: e.target.value })} /></label>
          </div>
          <p className="muted">Chỉ dùng khi chính khách hàng chưa khai báo. Lấy từ nhóm chính của khách (chưa chọn nhóm chính thì nhóm sâu nhất, cùng cấp lấy giá trị chặt nhất); nhóm chưa khai thì kế thừa nhóm cha.</p>
        </>}
        {domain === 'Asset' && <>
          <div className="form-row">
            <label>{kind === 'Prepaid' ? 'TK chi phí trả trước mặc định' : 'TK tài sản mặc định'}<AccountSelect accounts={accounts} value={form.aAsset} onChange={v => setForm({ ...form, aAsset: v })} filter={plain} ariaLabel="TK tài sản mặc định" /></label>
            {kind === 'FixedAsset' && <label>TK hao mòn mặc định<AccountSelect accounts={accounts} value={form.aAccum} onChange={v => setForm({ ...form, aAccum: v })} ariaLabel="TK hao mòn mặc định" /></label>}
            <label>TK chi phí mặc định<AccountSelect accounts={accounts} value={form.aExp} onChange={v => setForm({ ...form, aExp: v })} ariaLabel="TK chi phí mặc định" /></label>
          </div>
          <div className="form-row">
            <label>{kind === 'Prepaid' ? 'Số tháng phân bổ mặc định' : 'Thời gian sử dụng mặc định (tháng)'}<input inputMode="numeric" value={form.aLife} onChange={e => setForm({ ...form, aLife: e.target.value })} /></label>
            <label>Phương pháp mặc định<select value={form.aMethod} onChange={e => setForm({ ...form, aMethod: e.target.value })}><option value="">— không —</option>{Object.entries(METHOD_VI).filter(([m]) => kind === 'FixedAsset' || m !== 'DecliningBalance' || form.aMethod === m).map(([m, label]) => <option key={m} value={m}>{label}</option>)}</select></label>
          </div>
          <p className="muted">Điền sẵn khi lập thẻ mới có chọn nhóm này (ô để trống thì lấy của nhóm cha). Thẻ lưu giá trị riêng và vẫn sửa được; đổi mặc định không đổi thẻ đã lập.</p>
        </>}
        {domain === 'Item' && <>
          <div className="form-row">
            <label>Đơn vị tính mặc định<input value={form.unit} size={8} onChange={e => setForm({ ...form, unit: e.target.value })} /></label>
            <label>TK kho mặc định<AccountSelect accounts={accounts} value={form.iStock} onChange={v => setForm({ ...form, iStock: v })} filter={plain} ariaLabel="TK kho mặc định" /></label>
            <label>Thuế suất GTGT mặc định (%)<QtyInput inputMode="decimal" value={form.vat} onChange={e => setForm({ ...form, vat: e.target.value })} /></label>
          </div>
          <div className="form-row">
            <label>TK doanh thu mặc định (dịch vụ)<AccountSelect accounts={accounts} value={form.iRevenue} onChange={v => setForm({ ...form, iRevenue: v })} filter={plain} ariaLabel="TK doanh thu mặc định" /></label>
            <label>TK chi phí mặc định (dịch vụ)<AccountSelect accounts={accounts} value={form.iExp} onChange={v => setForm({ ...form, iExp: v })} filter={plain} ariaLabel="TK chi phí mặc định" /></label>
          </div>
          <p className="muted">Đơn vị tính và tài khoản điền sẵn khi thêm vật tư, dịch vụ mới có chọn nhóm này (ô để trống thì lấy của nhóm cha); vật tư đã có không đổi. Thuế suất dùng khi chính vật tư chưa khai.</p>
        </>}
        {form.id && <label className="check"><input type="checkbox" checked={form.active} onChange={e => setForm({ ...form, active: e.target.checked })} /> Đang dùng</label>}
        <p className="muted">Mã gồm chữ hoa, số, dấu -; không đổi sau khi tạo. Nhóm chỉ để phân loại và báo cáo, không đổi số liệu đã ghi sổ.</p>
      </Modal>}

      {add && current && <Modal title={`Thêm thành viên vào ${current.code}`} onClose={() => setAdd(null)} busy={busy} dirty={add.size > 0}
        footer={<><ModalClose /><button className="primary" disabled={busy || add.size === 0} onClick={() => run(async () => {
          const r = await post<{ added: number }>(`/groups/by-id/${current.id}/members`, { entityIds: [...add] }); setAdd(null); setInfo(`Đã thêm ${r.added} thành viên.`); await g.reload()
        })}>Thêm {add.size || ''}</button></>}>
        <ErrorBox error={error} />
        <input type="search" aria-label="Tìm mục để thêm" placeholder="Tìm mã hoặc tên (nhiều từ, không cần dấu)" value={q} onChange={e => setQ(e.target.value)} style={{ width: '100%' }} />
        <div className="toolbar">
          <label className="check"><input type="checkbox" checked={loose} onChange={e => setLoose(e.target.checked)} /> Chỉ mục chưa thuộc nhóm nào</label>
          <button disabled={candidates.length === 0} onClick={() => setAdd(new Set([...add, ...candidates.map(e => e.id)]))}>Chọn cả {candidates.length} mục đang lọc</button>
          {add.size > 0 && <button onClick={() => setAdd(new Set())}>Bỏ chọn {add.size} mục</button>}</div>
        <div style={{ maxHeight: 320, overflow: 'auto' }}>{candidates.slice(0, PICK_LIMIT).map(e => <label key={e.id} className="check" style={{ display: 'block' }}>
          <input type="checkbox" checked={add.has(e.id)} onChange={ev => { const n = new Set(add); if (ev.target.checked) n.add(e.id); else n.delete(e.id); setAdd(n) }} /> {e.code} – {e.name}{grouped.has(e.id) && <span className="muted"> · {names(g.links.filter(l => l.entityId === e.id).map(l => l.groupId))}</span>}</label>)}
          {candidates.length > PICK_LIMIT && <p className="muted">Đang hiện {PICK_LIMIT} trong {candidates.length} mục. Gõ thêm chữ để thu hẹp, hoặc bấm “Chọn cả {candidates.length} mục đang lọc”.</p>}
          {candidates.length === 0 && <p className="muted">Không có mục nào khớp.</p>}</div>
      </Modal>}
    </>
  )
}

function Report({ catalog }: { catalog: Catalog }) {
  const { key, domain, kind, label } = catalog
  const [asOf, setAsOf] = useState(today())
  const { value: data, ready, load: fetchData } = useFresh<Summary>(`${key}|${asOf}`)
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(() => fetchData(() => get<Summary>(`/groups/${domain}/summary?${new URLSearchParams({ asOf, ...(kind ? { kind } : {}) })}`))), [run, fetchData, domain, kind, asOf])
  useEffect(() => { load() }, [load])
  const cols = data?.columns ?? []
  const rows = data?.rows ?? []
  return (
    <>
      <div className="toolbar"><label>Tính đến ngày<input type="date" value={asOf} onChange={e => setAsOf(e.target.value)} /></label><button onClick={() => load()} disabled={busy}>Xem</button>
        <ExportButton fileName={`Theo_nhom_${key}_${asOf}`} sheet="Theo nhóm" title={`Số liệu theo nhóm: ${label.toLowerCase()}`} subtitle={`Tính đến ngày ${formatDate(asOf)}`} warnings={['Một mục có thể thuộc nhiều nhóm nên không cộng các nhóm với nhau.']} disabled={!ready || rows.length === 0} columns={[{ header: 'Mã nhóm', width: 16 }, { header: 'Tên nhóm', width: 34 }, { header: 'Số mục', numeric: true, width: 10 }, ...cols.map(c => ({ header: c.label, numeric: true, width: 18 }))]}
          rows={[...rows.map(r => [r.code, `${'  '.repeat(r.level)}${r.name}`, String(r.count), ...cols.map(c => String(r.values[c.key] ?? 0))]), ['—', 'Chưa thuộc nhóm nào', String(data?.ungroupedCount ?? 0), ...cols.map(c => String(data?.ungroupedValues[c.key] ?? 0))]]} /></div>
      <ErrorBox error={error} />
      <div className="scroll"><table className="grid">
        <thead><tr><th>Nhóm</th><th className="num">Số mục</th>{cols.map(c => <th key={c.key} className="num">{c.label}</th>)}</tr></thead>
        <tbody>{rows.map(r => <tr key={r.groupId}><td style={{ paddingLeft: 8 + 18 * r.level }}>{r.code} – {r.name}</td><td className="num">{r.count}</td>{cols.map(c => <td key={c.key} className="num">{formatMoney(String(r.values[c.key] ?? 0))}</td>)}</tr>)}
          {rows.length === 0 && <tr><td colSpan={cols.length + 2} className="muted">Chưa có nhóm nào.</td></tr>}
          {data && <tr style={{ fontStyle: 'italic' }}><td>Chưa thuộc nhóm nào</td><td className="num">{data.ungroupedCount}</td>{cols.map(c => <td key={c.key} className="num">{formatMoney(String(data.ungroupedValues[c.key] ?? 0))}</td>)}</tr>}</tbody>
      </table></div>
      <p className="muted">Một mục thuộc nhiều nhóm được tính vào từng nhóm, nhóm cha gồm cả nhóm con — nên các dòng không cộng lại thành tổng. Số liệu theo đối tượng: phải thu / phải trả còn mở; vật tư, kho: giá trị tồn; tài sản: nguyên giá, hao mòn, giá trị còn lại (tài sản đang dùng).</p>
    </>
  )
}
