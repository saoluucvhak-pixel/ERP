import { choices } from './active'
import { askForm } from './ask'
import { setDistinctApprover } from './approval'
import { useCallback, useEffect, useState } from 'react'
import { get, post, put, type Account } from './api'
import { AccountSelect, ErrorBox, Modal } from './common'
import { navStore } from './nav'
import { useAction } from './hooks'
import { AutoPosting } from './AutoPosting'
import { roleHints } from './rolehints'
import { ImportData } from './ImportData'
import { RegimeChangeView } from './RegimeChange'
import { CompanyBanks } from './BankAccounts'
import { NumberingView } from './Numbering'
import { PrintTemplates } from './PrintTemplates'
import { EntityGroupsButton } from './groupLib'
import { useGroups } from './groupdata'
import { formatDate, formatMoney, parseMoney } from './money'
import { QtyInput } from './QtyInput'
import { matchesQuery } from './filter'
import { SmartFilter } from './SmartFilter'
import { useFilterState } from './filterstate'
import { confirmSimilar } from './similar'
import { SetupStart } from './SetupStart'
import { explainTags } from './reporttags'
import { confirmLeave } from './unsaved'

const TABS = { start: 'Thiết lập ban đầu', accounts: 'Hệ thống tài khoản', auto: 'Hạch toán tự động', roles: 'Vai trò tài khoản', stock: 'Kho & vật tư', years: 'Năm tài chính', regime: 'Chế độ kế toán', approval: 'Quy trình duyệt', banks: 'Tài khoản ngân hàng', numbering: 'Bộ mã chứng từ', print: 'Mẫu in', import: 'Nhập từ Excel/CSV' } as const

/** Thiết lập công ty: catalogue the modules depend on. Codes are the company's own (legal chart [CẦN XÁC MINH TT99]). */
export function SetupView() {
  const [tab, show] = useState<keyof typeof TABS>(() => { const t = navStore.intent?.setupTab; return t && t in TABS ? t as keyof typeof TABS : 'accounts' })
  const setTab = async (k: string) => { if (k in TABS && k !== tab && await confirmLeave()) show(k as keyof typeof TABS) }
  return (
    <>
      <div className="toolbar"><h2>Thiết lập</h2>
        {Object.entries(TABS).map(([k, v]) => <button key={k} className={tab === k ? 'primary' : ''} onClick={() => setTab(k)}>{v}</button>)}
      </div>
      {tab === 'start' && <SetupStart go={setTab} />}
      {tab === 'accounts' && <Accounts />}
      {tab === 'roles' && <Roles />}
      {tab === 'stock' && <Stock />}
      {tab === 'years' && <Years />}
      {tab === 'regime' && <RegimeChangeView />}
      {tab === 'banks' && <CompanyBanks />}
      {tab === 'numbering' && <NumberingView />}
      {tab === 'print' && <PrintTemplates />}
      {tab === 'auto' && <AutoPosting go={setTab} />}
      {tab === 'approval' && <ApprovalPolicy />}
      {tab === 'import' && <ImportData />}
    </>
  )
}

const NATURE_VI: Record<string, string> = { None: '', Receivable: 'Phải thu', Payable: 'Phải trả' }
const CASH_VI: Record<string, string> = { None: '', Cash: 'Tiền mặt', Bank: 'Tiền gửi', InTransit: 'Tiền đang chuyển' }

const NEG_VI: Record<string, string> = { None: 'Cho phép', Warn: 'Cảnh báo', Block: 'Chặn' }
interface TagReview { regime: string; accounts: { accountId: string; options: string[]; forms: string[]; untagged: boolean }[] }
interface Attrs { requiresPartner: boolean; openItemNature: string; cashKind: string; negativeBalancePolicy: string }
type Dialog = { kind: 'new' } | { kind: 'child'; parent: Account } | { kind: 'edit'; account: Account } | null

/** Thuộc tính quản lý của TK chi tiết (dùng chung cho thêm / sửa). */
function AttrFields({ v, set, locked }: { v: Attrs; set: (f: (a: Attrs) => Attrs) => void; locked?: boolean }) {
  return <div className="form-row">
    <label className="check"><input type="checkbox" disabled={locked} checked={v.requiresPartner} onChange={e => set(a => ({ ...a, requiresPartner: e.target.checked }))} /> Bắt buộc đối tượng</label>
    <label>Công nợ theo chứng từ <select disabled={locked} value={v.openItemNature} onChange={e => set(a => ({ ...a, openItemNature: e.target.value, requiresPartner: e.target.value !== 'None' || a.requiresPartner }))}>
      <option value="None">Không</option><option value="Receivable">Phải thu</option><option value="Payable">Phải trả</option></select></label>
    <label>Loại tiền <select disabled={locked} value={v.cashKind} onChange={e => set(a => ({ ...a, cashKind: e.target.value }))}>
      <option value="None">Không</option><option value="Cash">Tiền mặt</option><option value="Bank">Tiền gửi</option><option value="InTransit">Tiền đang chuyển</option></select></label>
    <label>Số dư âm <select value={v.negativeBalancePolicy} onChange={e => set(a => ({ ...a, negativeBalancePolicy: e.target.value }))}>
      {Object.entries(NEG_VI).map(([k, t]) => <option key={k} value={k}>{t}</option>)}</select></label>
  </div>
}

const attrsOf = (a: Account): Attrs => ({ requiresPartner: a.requiresPartner, openItemNature: a.openItemNature, cashKind: a.cashKind, negativeBalancePolicy: a.negativeBalancePolicy ?? 'None' })

/** Hệ thống tài khoản dạng cây cha – con; thêm TK cấp 1, thêm TK chi tiết và sửa TK trong cửa sổ modal. */
function Accounts() {
  const [list, setList] = useState<Account[]>([])
  const [open, setOpen] = useState<Set<string>>(new Set())
  const [fs, patchFs, clearFs] = useFilterState('accounts')
  const [dialog, setDialog] = useState<Dialog>(null)
  const [info, setInfo] = useState('')
  const { error, run } = useAction()
  const [review, setReview] = useState<TagReview | null>(null)
  const load = useCallback(() => run(async () => {
    const [accounts, tags] = await Promise.all([get<Account[]>('/accounts'), get<TagReview>('/report-library/account-tags')])
    setList(accounts); setReview(tags)
  }), [run])
  useEffect(() => { load() }, [load])

  const byId = Object.fromEntries(list.map(a => [a.id, a]))
  const tagsOf = Object.fromEntries((review?.accounts ?? []).map(r => [r.accountId, r])), reviewing = fs.chip === 'tagged' || fs.chip === 'untagged'
  const children: Record<string, Account[]> = {}
  for (const a of [...list].sort((x, y) => (x.code < y.code ? -1 : 1))) (children[a.parentId && byId[a.parentId] ? a.parentId : ''] ??= []).push(a)
  // With a search: matching accounts plus their ancestors, all expanded.
  const chipOf = (a: Account, k: string | null) => !k || (k === 'group' ? !a.isPostable : k === 'detail' ? a.isPostable : k === 'partner' ? a.requiresPartner : k === 'cash' ? a.cashKind !== 'None' : k === 'inactive' ? !a.isActive : k === 'tagged' ? !!tagsOf[a.id] : k === 'untagged' ? !!tagsOf[a.id]?.untagged : true)
  const q = fs.q.trim() || fs.chip || ''
  const visible = new Set<string>()
  if (q) for (const a of list) if (chipOf(a, fs.chip) && matchesQuery(`${a.code} ${a.name}`, null, fs.q)) for (let p: Account | undefined = a; p; p = p.parentId ? byId[p.parentId] : undefined) visible.add(p.id)
  const rows: { a: Account; depth: number }[] = []
  const walk = (parent: string, depth: number) => {
    for (const a of children[parent] ?? []) {
      if (q && !visible.has(a.id)) continue
      rows.push({ a, depth })
      if (q || open.has(a.id)) walk(a.id, depth + 1)
    }
  }
  walk('', 0)
  const toggle = (id: string) => setOpen(s => { const n = new Set(s); if (n.has(id)) n.delete(id); else n.add(id); return n })
  const done = async (msg: string, expand?: string) => { setDialog(null); setInfo(msg); if (expand) setOpen(s => new Set(s).add(expand)); await load() }

  return (
    <>
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok">{info}</div>}
      <div className="toolbar">
        <button className="primary" onClick={() => setDialog({ kind: 'new' })}>Thêm TK cấp 1</button>
        <button onClick={() => setOpen(new Set(list.filter(a => children[a.id]).map(a => a.id)))}>Mở hết</button>
        <button onClick={() => setOpen(new Set())}>Thu gọn</button>
        <span className="muted">{list.length} tài khoản · TK in đậm là TK tổng hợp</span>
      </div>
      <SmartFilter label="Tài khoản" state={fs} patch={patchFs} clear={clearFs} shown={rows.length} total={list.length} placeholder="Tìm mã hoặc tên tài khoản"
        chips={[{ key: 'group', label: 'Tổng hợp', count: list.filter(a => !a.isPostable).length }, { key: 'detail', label: 'Chi tiết', count: list.filter(a => a.isPostable).length },
          { key: 'partner', label: 'Theo đối tượng', count: list.filter(a => a.requiresPartner).length }, { key: 'cash', label: 'Tiền', count: list.filter(a => a.cashKind !== 'None').length },
          { key: 'inactive', label: 'Ngừng dùng', count: list.filter(a => !a.isActive).length },
          { key: 'tagged', label: 'Có xét nhãn BC', count: list.filter(a => tagsOf[a.id]).length }, { key: 'untagged', label: 'Chưa gắn nhãn BC', count: list.filter(a => tagsOf[a.id]?.untagged).length }]} />
      {reviewing && review && <p className="muted">Đây là các tài khoản chi tiết mà công thức mẫu báo cáo {review.regime} có phân loại theo nhãn. Chưa gắn không có nghĩa là sai: khoản ngắn hạn, khoản thuộc hoạt động kinh doanh thường để trống. Hãy xem tài khoản mới mở có thuộc nhóm nào trong cột "Nhãn BC" hay không.</p>}
      <div className="scroll"><table className="grid">
        <thead><tr><th>Mã</th><th>Tên</th><th>Loại</th><th title="Nhãn dùng trong công thức BCTC (DH, TDT, HCSD, LV, DT, KH…)">Nhãn BC</th><th>Đang dùng</th><th /></tr></thead>
        <tbody>{rows.map(({ a, depth }) => {
          const kids = children[a.id]?.length ?? 0
          return <tr key={a.id} style={{ fontWeight: a.isPostable ? undefined : 600, opacity: a.isActive ? undefined : 0.55 }}>
            <td style={{ paddingLeft: 4 + 18 * depth, whiteSpace: 'nowrap' }}>
              {kids > 0 ? <button className="tree-toggle" aria-label={`${open.has(a.id) || q ? 'Thu' : 'Mở'} ${a.code}`} onClick={() => toggle(a.id)}>{open.has(a.id) || q ? '▾' : '▸'}</button>
                : <span className="tree-toggle" style={{ display: 'inline-block' }} />}
              {a.code}</td>
            <td>{a.name}{kids > 0 && <span className="muted"> ({kids})</span>}</td>
            <td>{[a.isPostable ? '' : 'Tổng hợp', NATURE_VI[a.openItemNature], CASH_VI[a.cashKind], a.requiresPartner ? 'Theo đối tượng' : ''].filter(Boolean).join(' · ')}</td>
            <td style={{ whiteSpace: 'normal' }} title={tagsOf[a.id] ? explainTags(tagsOf[a.id].options) : undefined}>{a.reportTags}
              {reviewing && tagsOf[a.id] && <div className="muted">Mẫu xét: {tagsOf[a.id].options.join(', ')}</div>}</td>
            <td>{a.isActive ? '✓' : 'Ngừng'}</td>
            <td style={{ whiteSpace: 'nowrap' }}>
              <button onClick={() => setDialog({ kind: 'edit', account: a })} aria-label={`Sửa TK ${a.code}`}>Sửa</button>{' '}
              {a.isActive && <button onClick={() => setDialog({ kind: 'child', parent: a })} aria-label={`Thêm TK con của ${a.code}`} title={a.isPostable ? 'TK này sẽ chuyển thành TK tổng hợp (chỉ khi chưa phát sinh)' : ''}>+ TK con</button>}
            </td></tr>
        })}</tbody></table></div>
      {list.length > 0 && rows.length === 0 && <p className="muted">Không có tài khoản phù hợp.</p>}
      {dialog?.kind === 'new' && <NewAccountDialog list={list} onClose={() => setDialog(null)} onDone={(c, p) => done(`Đã thêm TK ${c}.`, p)} />}
      {dialog?.kind === 'child' && <ChildAccountDialog parent={dialog.parent} onClose={() => setDialog(null)} onDone={c => done(`Đã thêm TK ${c} dưới ${dialog.parent.code}.`, dialog.parent.id)} />}
      {dialog?.kind === 'edit' && <EditAccountDialog account={dialog.account} list={list} onClose={() => setDialog(null)} onDone={() => done(`Đã cập nhật TK ${dialog.account.code}.`)} />}
    </>
  )
}

function NewAccountDialog({ list, onClose, onDone }: { list: Account[]; onClose: () => void; onDone: (code: string, parentId?: string) => void }) {
  const [v, setV] = useState({ code: '', name: '', parentCode: '', isPostable: true })
  const [attrs, setAttrs] = useState<Attrs>({ requiresPartner: false, openItemNature: 'None', cashKind: 'None', negativeBalancePolicy: 'None' })
  const { busy, error, run } = useAction()
  const save = () => run(async () => {
    await post('/accounts', { ...v, ...attrs, parentCode: v.parentCode || null, balanceDisplay: attrs.openItemNature === 'None' ? 'Net' : 'GrossByPartner' })
    onDone(v.code, list.find(a => a.code === v.parentCode)?.id)
  })
  return <Modal title="Thêm tài khoản" onClose={onClose} busy={busy} onSubmit={v.code && v.name ? save : undefined}
    footer={<><button onClick={onClose} disabled={busy}>Hủy</button><button className="primary" disabled={busy || !v.code || !v.name} onClick={save}>Thêm</button></>}>
    <ErrorBox error={error} />
    <div className="form-row">
      <label>Mã <input value={v.code} onChange={e => setV(x => ({ ...x, code: e.target.value.toUpperCase() }))} /></label>
      <label style={{ flex: 1 }}>Tên <input value={v.name} onChange={e => setV(x => ({ ...x, name: e.target.value }))} /></label>
    </div>
    <div className="form-row">
      <label>TK cấp trên <select value={v.parentCode} onChange={e => setV(x => ({ ...x, parentCode: e.target.value }))}><option value="">— (cấp 1)</option>
        {list.filter(a => !a.isPostable && a.isActive).map(a => <option key={a.id} value={a.code}>{a.code} – {a.name}</option>)}</select></label>
      <label className="check"><input type="checkbox" checked={v.isPostable} onChange={e => setV(x => ({ ...x, isPostable: e.target.checked }))} /> Hạch toán trực tiếp (TK chi tiết)</label>
    </div>
    {v.isPostable && <AttrFields v={attrs} set={setAttrs} />}
  </Modal>
}

function ChildAccountDialog({ parent, onClose, onDone }: { parent: Account; onClose: () => void; onDone: (code: string) => void }) {
  const [code, setCode] = useState(parent.code)
  const [name, setName] = useState('')
  const [inherit, setInherit] = useState(true)
  const [attrs, setAttrs] = useState<Attrs>(attrsOf(parent))
  const [tags, setTags] = useState(parent.reportTags ?? '')
  const { busy, error, run } = useAction()
  const save = () => run(async () => {
    await post(`/accounts/${parent.id}/children`, { code, name, ...(inherit ? {} : { ...attrs, reportTags: tags }) })
    onDone(code)
  })
  return <Modal title={`Thêm TK chi tiết của ${parent.code} – ${parent.name}`} onClose={onClose} busy={busy} onSubmit={code.length > parent.code.length && name ? save : undefined}
    footer={<><button onClick={onClose} disabled={busy}>Hủy</button><button className="primary" disabled={busy || code.length <= parent.code.length || !name} onClick={save}>Thêm</button></>}>
    <ErrorBox error={error} />
    {parent.isPostable && <div className="msg">TK {parent.code} đang là TK chi tiết: khi thêm TK con, {parent.code} chuyển thành <b>TK tổng hợp</b> và không hạch toán trực tiếp nữa.
      Chỉ làm được khi {parent.code} chưa có bút toán, chứng từ, ánh xạ vai trò hay liên kết phân hệ.</div>}
    <div className="form-row">
      <label>Mã (bắt đầu bằng {parent.code}) <input value={code} onChange={e => setCode(e.target.value.toUpperCase())} /></label>
      <label style={{ flex: 1 }}>Tên <input value={name} onChange={e => setName(e.target.value)} /></label>
    </div>
    <label className="check"><input type="checkbox" checked={inherit} onChange={e => setInherit(e.target.checked)} />
      Kế thừa thuộc tính và nhãn BC của {parent.code}{parent.reportTags ? ` (${parent.reportTags})` : ''}</label>
    {!inherit && <>
      <AttrFields v={attrs} set={setAttrs} />
      <label>Nhãn BC <input value={tags} onChange={e => setTags(e.target.value)} placeholder="vd DH, TDT" /></label>
    </>}
  </Modal>
}

function EditAccountDialog({ account: a, list, onClose, onDone }: { account: Account; list: Account[]; onClose: () => void; onDone: () => void }) {
  const byId = Object.fromEntries(list.map(x => [x.id, x]))
  const [name, setName] = useState(a.name)
  const [active, setActive] = useState(a.isActive)
  const [tags, setTags] = useState(a.reportTags ?? '')
  const [tagsFrom, setTagsFrom] = useState('')
  const [history, setHistory] = useState<{ validTo: string; tags: string | null }[]>([])
  useEffect(() => { get<{ validTo: string; tags: string | null }[]>(`/accounts/${a.id}/tag-history`).then(setHistory).catch(() => setHistory([])) }, [a.id])
  const [parent, setParent] = useState(a.parentId ? byId[a.parentId]?.code ?? '' : '')
  const [attrs, setAttrs] = useState<Attrs>(attrsOf(a))
  const { busy, error, run } = useAction()
  // A summary account cannot sit under itself or its own descendants.
  const descendants = new Set<string>([a.id])
  for (let grew = true; grew;) { grew = false; for (const x of list) if (x.parentId && descendants.has(x.parentId) && !descendants.has(x.id)) { descendants.add(x.id); grew = true } }
  const tagsChanged = tags.trim() !== (a.reportTags ?? '')
  const save = () => run(async () => {
    // Một lệnh duy nhất: phần nào không hợp lệ thì không phần nào được lưu; tài khoản đã đổi ở máy khác thì báo để tải lại.
    await put(`/accounts/${a.id}/full`, { rowVersion: a.rowVersion, name, isActive: active, reportTags: tags.trim() || null, parentCode: parent || null, attributes: a.isPostable ? attrs : null, tagsFrom: tagsChanged && tagsFrom ? tagsFrom : null })
    onDone()
  })
  return <Modal title={`Sửa tài khoản ${a.code}`} onClose={onClose} busy={busy} onSubmit={name.trim() ? save : undefined}
    footer={<><button onClick={onClose} disabled={busy}>Hủy</button><button className="primary" disabled={busy || !name.trim()} onClick={save}>Lưu</button></>}>
    <ErrorBox error={error} />
    <div className="form-row">
      <label>Mã <input value={a.code} disabled /></label>
      <label style={{ flex: 1 }}>Tên <input value={name} onChange={e => setName(e.target.value)} /></label>
    </div>
    <div className="form-row">
      <label>TK cấp trên <select value={parent} onChange={e => setParent(e.target.value)}><option value="">— (cấp 1)</option>
        {list.filter(x => !x.isPostable && x.isActive && !descendants.has(x.id)).map(x => <option key={x.id} value={x.code}>{x.code} – {x.name}</option>)}</select></label>
      <label>Nhãn BC <input value={tags} onChange={e => setTags(e.target.value)} placeholder="vd DH, TDT" /></label>
      <label className="check"><input type="checkbox" checked={active} onChange={e => setActive(e.target.checked)} /> Đang dùng</label>
    </div>
    {tagsChanged && <div className="form-row"><label>Nhãn mới áp dụng từ ngày <input type="date" value={tagsFrom} onChange={e => setTagsFrom(e.target.value)} /></label>
      <span className="muted">Báo cáo của kỳ kết thúc trước ngày này vẫn dùng nhãn cũ. Để trống nếu nhãn cũ đặt sai và cần sửa cho cả các kỳ trước.</span></div>}
    {history.length > 0 && <p className="muted">Nhãn trước đây: {history.map(h => `đến ${formatDate(h.validTo)}: ${h.tags ?? 'không có'}`).join('; ')}.</p>}
    {a.isPostable
      ? <><AttrFields v={attrs} set={setAttrs} /><p className="muted">Đổi cấp trên chỉ đổi cách cộng dồn báo cáo, không đổi bút toán. Đối tượng, công nợ, loại tiền chỉ đổi được khi TK chưa có chứng từ.</p></>
      : <p className="muted">TK tổng hợp: thuộc tính hạch toán đặt ở các TK chi tiết.</p>}
  </Modal>
}

interface RoleRow { code: string; module: string; description: string; optional: boolean; account: string | null }

function Roles() {
  const [roles, setRoles] = useState<RoleRow[]>([])
  const [accounts, setAccounts] = useState<Account[]>([])
  const [pick, setPick] = useState<Record<string, string>>({})
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => { setRoles(await get<RoleRow[]>('/rules/account-roles')); setAccounts(await get<Account[]>('/accounts')) }), [run])
  useEffect(() => { load() }, [load])
  const missing = roles.filter(r => !r.account && !r.optional).length
  const chosen = Object.entries(pick).filter(([, id]) => id)
  const suggest = () => {
    const found = roleHints(roles.filter(r => !r.account && !pick[r.code]).map(r => r.code), accounts), n = Object.keys(found).length
    setPick(p => ({ ...found, ...p })); setInfo(n ? `Đã điền gợi ý cho ${n} vai trò, chưa lưu. Xem lại từng tài khoản rồi bấm Lưu.` : 'Không có gợi ý nào chắc chắn. Chọn tay từng vai trò.')
  }
  const saveAll = () => run(async () => {
    try { for (const [roleCode, id] of chosen) { await post('/rules/role-mappings', { roleCode, accountCode: accounts.find(a => a.id === id)?.code }); setPick(p => { const n = { ...p }; delete n[roleCode]; return n }) } }
    finally { setRoles(await get<RoleRow[]>('/rules/account-roles')) }
    setInfo(`Đã lưu ${chosen.length} vai trò.`)
  })
  return (
    <>
      <p className="muted">Các phân hệ hạch toán qua <strong>vai trò</strong>, không gán cứng số hiệu tài khoản. Kế toán trưởng ánh xạ mỗi vai trò tới một TK chi tiết của công ty theo chế độ kế toán áp dụng. Thiếu ánh xạ thì phân hệ đó từ chối ghi sổ (RULE_ROLE_UNMAPPED).</p>
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok">{info}</div>}
      {missing > 0 && <div className="msg error">{missing} vai trò bắt buộc chưa ánh xạ — chỉ cần ánh xạ vai trò của các phân hệ công ty sử dụng.</div>}
      <div className="toolbar"><button disabled={busy || roles.length === 0} onClick={suggest}>Gợi ý theo số hiệu tài khoản</button>
        {chosen.length > 0 && <button className="primary" disabled={busy} onClick={saveAll}>Lưu {chosen.length} vai trò đã chọn</button>}</div>
      <div className="scroll"><table className="grid"><thead><tr><th>Phân hệ</th><th>Vai trò</th><th>Ý nghĩa</th><th>Đang ánh xạ</th><th>Đổi thành</th><th /></tr></thead>
        <tbody>{roles.map(r => <tr key={r.code}><td>{r.module}</td><td>{r.code}</td><td style={{ whiteSpace: 'normal' }}>{r.description}</td>
          <td>{r.account ?? <span className="muted">{r.optional ? 'tùy chọn (dùng vai trò chung)' : 'chưa ánh xạ'}</span>}</td>
          <td><AccountSelect accounts={accounts} value={pick[r.code] ?? ''} onChange={v => setPick(p => ({ ...p, [r.code]: v }))} ariaLabel={`TK cho ${r.code}`} /></td>
          <td>{pick[r.code] && <button disabled={busy} onClick={() => run(async () => {
            const code = accounts.find(a => a.id === pick[r.code])?.code
            await post('/rules/role-mappings', { roleCode: r.code, accountCode: code }); setInfo(`Đã ánh xạ ${r.code} → ${code}.`)
            setPick(p => { const n = { ...p }; delete n[r.code]; return n }); await load()
          })}>Lưu</button>}</td></tr>)}</tbody></table></div>
    </>
  )
}

interface Warehouse { id: string; code: string; name: string; isActive: boolean; policies: { method: string; effectiveFrom: string; note: string }[] }
/** Giá bán, thuế suất, tồn tối thiểu, số lượng đặt tối ưu của một vật tư (danh mục hàng hóa theo tệp phân tích ERP). */
function ItemCommercialCells({ item, busy, onSave }: { item: Item; busy: boolean; onSave: (body: Record<string, string | null>) => void }) {
  const init = { salePrice: item.salePrice ? formatMoney(item.salePrice) : '', vat: item.defaultVatRate ? formatMoney(item.defaultVatRate) : '', min: item.minStock ? formatMoney(item.minStock) : '', reorder: item.reorderQty ? formatMoney(item.reorderQty) : '' }
  const [v, setV] = useState(init)
  const [err, setErr] = useState('')
  const dirty = (Object.keys(init) as (keyof typeof init)[]).some(k => v[k] !== init[k])
  const p = (t: string) => (t.trim() ? parseMoney(t) : null)
  const field = (k: keyof typeof init, label: string) => <td><QtyInput className="num" aria-label={`${label} ${item.code}`} ask={k !== 'salePrice'} value={v[k]} size={9} onChange={e => setV(x => ({ ...x, [k]: e.target.value }))} /></td>
  return <>
    {field('salePrice', 'Giá bán')}{field('vat', 'Thuế GTGT')}{field('min', 'Tồn tối thiểu')}{field('reorder', 'SL đặt tối ưu')}
    <td>{dirty && <button className="primary" disabled={busy} title={err} onClick={() => {
      const q = { salePrice: p(v.salePrice), defaultVatRate: p(v.vat), minStock: p(v.min), reorderQty: p(v.reorder) }
      if ((Object.entries({ salePrice: v.salePrice, vat: v.vat, min: v.min, reorder: v.reorder })).some(([, t]) => t.trim() && parseMoney(t) == null)) { setErr('Có ô không hợp lệ'); return }
      setErr(''); onSave(q)
    }}>Lưu</button>}{err && <span className="muted"> {err}</span>}</td>
  </>
}

/** Đơn vị quy đổi cố định: 1 <ĐVT phụ> = <hệ số> ĐVT chính. Vật tư đo độ khô dùng BDMT (quy đổi theo thời điểm) nên không đặt ở đây. */
function ItemAltUnitCell({ item, busy, onSave }: { item: Item; busy: boolean; onSave: (altUnit: string | null, altFactor: string | null) => void }) {
  const [u, setU] = useState(item.altUnit ?? '')
  const [f, setF] = useState(item.altFactor ? formatMoney(item.altFactor) : '')
  if (item.tracksDryness) return <td className="muted" title="Hệ số quy đổi theo độ khô tại từng thời điểm đo">BDMT – theo độ khô thời điểm</td>
  const dirty = u !== (item.altUnit ?? '') || f !== (item.altFactor ? formatMoney(item.altFactor) : '')
  return <td>1 <input aria-label={`ĐVT phụ ${item.code}`} value={u} size={5} onChange={e => setU(e.target.value)} /> = <QtyInput className="num" aria-label={`Hệ số quy đổi ${item.code}`} value={f} size={7} onChange={e => setF(e.target.value)} /> {item.unit}
    {dirty && <button className="primary" disabled={busy || (!!f.trim() && parseMoney(f) == null)} onClick={() => onSave(u.trim() || null, f.trim() ? parseMoney(f) : null)}>Lưu</button>}</td>
}

interface Item { id: string; code: string; name: string; unit: string; inventoryAccountId: string | null; isService?: boolean; revenueAccountId?: string | null; expenseAccountId?: string | null; isActive: boolean; tracksDryness: boolean; requiresQc?: boolean; issueDrynessBasis?: 'WarehouseAverage' | 'DailyRate'; altUnit?: string | null; altFactor?: string | null; salePrice?: string | null; defaultVatRate?: string | null; minStock?: string | null; reorderQty?: string | null }
const METHOD_VI: Record<string, string> = { Fifo: 'Nhập trước xuất trước', MovingAverage: 'Bình quân tức thời', MonthlyAverage: 'Bình quân cuối tháng' }

const basics = (x: { name: string; unit?: string; isActive?: boolean }) => ({ name: x.name, unit: x.unit ?? null, isActive: x.isActive !== false })

function Stock() {
  const [whs, setWhs] = useState<Warehouse[]>([])
  const [items, setItems] = useState<Item[]>([])
  const [accounts, setAccounts] = useState<Account[]>([])
  const [wh, setWh] = useState({ code: '', name: '' })
  const [policy, setPolicy] = useState({ warehouseId: '', method: 'MovingAverage', effectiveFrom: '', note: '' })
  const itemGroups = useGroups('Item')
  const [item, setItem] = useState({ code: '', name: '', unit: '', inventoryAccountId: '', tracksDryness: false })
  const [svc, setSvc] = useState({ code: '', name: '', unit: '', revenueAccountId: '', expenseAccountId: '' })
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => {
    setWhs(await get<Warehouse[]>('/warehouses')); setItems(await get<Item[]>('/items')); setAccounts(await get<Account[]>('/accounts'))
  }), [run])
  useEffect(() => { load() }, [load])
  // fn trả false: người dùng chọn xem lại vì tên gần trùng, không lưu và không báo đã lưu.
  const act = (fn: () => Promise<unknown>, msg: string) => run(async () => { if (await fn() === false) return; setInfo(msg); await load() })
  /** Đổi tên (vật tư: cả đơn vị khi chưa phát sinh), ngừng dùng, dùng lại. Gửi kèm số liệu đang thấy: người khác vừa sửa thì máy chủ từ chối. */
  const rename = async (kind: 'items' | 'warehouses', x: { id: string; code: string; name: string; unit?: string; isActive?: boolean }) => {
    const r = await askForm({ title: `Sửa ${x.code}`, ok: 'Lưu', note: 'Mã giữ nguyên. Chứng từ đã lập hiện theo tên mới.', fields: [{ key: 'name', label: 'Tên', initial: x.name }, ...(kind === 'items' ? [{ key: 'unit', label: 'Đơn vị tính', initial: x.unit }] : [])] })
    if (r) act(() => put(`/${kind}/${x.id}`, { seen: basics(x), next: { ...basics(x), name: r.name, unit: r.unit ?? null } }), `Đã sửa ${x.code}.`)
  }
  const toggle = (kind: 'items' | 'warehouses', x: { id: string; code: string; name: string; unit?: string; isActive?: boolean }) =>
    act(() => put(`/${kind}/${x.id}`, { seen: basics(x), next: { ...basics(x), isActive: x.isActive === false } }), x.isActive === false ? `Đã dùng lại ${x.code}.` : `Đã ngừng dùng ${x.code}. Lịch sử giữ nguyên, chứng từ mới không chọn được nữa.`)
  const basicButtons = (kind: 'items' | 'warehouses', x: Item | Warehouse) => <span style={{ display: 'flex', gap: 4 }}>
    <button disabled={busy} aria-label={`Sửa ${x.code}`} onClick={() => rename(kind, x)}>Sửa</button>
    <button disabled={busy} aria-label={`${x.isActive === false ? 'Dùng lại' : 'Ngừng dùng'} ${x.code}`} onClick={() => toggle(kind, x)}>{x.isActive === false ? 'Dùng lại' : 'Ngừng dùng'}</button></span>
  return (
    <>
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok">{info}</div>}
      <section className="panel">
        <h3>Kho</h3>
        <table className="grid"><thead><tr><th>Mã</th><th>Tên</th><th>Phương pháp tính giá xuất kho (hiệu lực từ)</th><th /></tr></thead>
          <tbody>{whs.map(w => <tr key={w.id}><td>{w.code}</td><td>{w.name}{!w.isActive && <span className="badge">Ngừng dùng</span>}</td><td>{w.policies.map(p => `${METHOD_VI[p.method] ?? p.method} (từ ${p.effectiveFrom})`).join('; ') || <span className="muted">chưa thiết lập — chưa nhập xuất được</span>}</td><td>{basicButtons('warehouses', w)}</td></tr>)}</tbody></table>
        <div className="form-row" style={{ marginTop: 8 }}>
          <label>Mã kho <input value={wh.code} onChange={e => setWh(x => ({ ...x, code: e.target.value.toUpperCase() }))} /></label>
          <label>Tên kho <input value={wh.name} onChange={e => setWh(x => ({ ...x, name: e.target.value }))} /></label>
          <button disabled={busy || !wh.code || !wh.name} onClick={() => act(async () => { if (!await confirmSimilar('Warehouse', wh.name)) return false; await post('/warehouses', wh); setWh({ code: '', name: '' }) }, 'Đã thêm kho.')}>Thêm kho</button>
        </div>
        <div className="form-row">
          <label>Kho <select value={policy.warehouseId} onChange={e => setPolicy(p => ({ ...p, warehouseId: e.target.value }))}><option value="">—</option>{choices(whs, policy.warehouseId).map(w => <option key={w.id} value={w.id}>{w.code}</option>)}</select></label>
          <label>Phương pháp <select value={policy.method} onChange={e => setPolicy(p => ({ ...p, method: e.target.value }))}>{Object.entries(METHOD_VI).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select></label>
          <label>Hiệu lực từ (ngày đầu năm tài chính) <input type="date" value={policy.effectiveFrom} onChange={e => setPolicy(p => ({ ...p, effectiveFrom: e.target.value }))} /></label>
          <label>Căn cứ / quyết định <input value={policy.note} onChange={e => setPolicy(p => ({ ...p, note: e.target.value }))} /></label>
          <button disabled={busy || !policy.warehouseId || !policy.effectiveFrom || !policy.note} onClick={() => act(() => post('/warehouses/costing-policy', policy), 'Đã đặt phương pháp tính giá.')}>Đặt phương pháp</button>
        </div>
      </section>
      <section className="panel">
        <h3>Vật tư, hàng hóa</h3>
        <div className="scroll"><table className="grid"><thead><tr><th>Mã</th><th>Tên</th><th>ĐVT</th><th>TK kho</th><th className="num">Giá bán</th><th className="num">Thuế GTGT %</th><th className="num" title="Tồn dưới mức này thì vật tư vào danh mục cần đặt hàng">Tồn tối thiểu</th><th className="num">SL đặt tối ưu</th><th /><th>Đơn vị quy đổi cố định</th><th>Đo độ khô (MT/BDMT)</th><th title="Cách tính BDMT tạm cho phiếu xuất chưa có chứng thư">BDMT phiếu xuất</th><th title="Phiếu nhập từ nhà cung cấp / khách trả lại chỉ ghi sổ khi có biên bản kiểm nghiệm đạt toàn bộ số lượng">Bắt buộc kiểm tra chất lượng</th><th>Nhóm</th><th /></tr></thead>
          <tbody>{items.map(i => <tr key={i.id}><td>{i.code}</td><td>{i.name}{!i.isActive && <span className="badge">Ngừng dùng</span>}</td><td>{i.unit}</td><td>{i.isService ? <span title={`Dịch vụ — không qua kho. TK doanh thu ${accounts.find(a => a.id === i.revenueAccountId)?.code ?? 'theo vai trò'}, TK chi phí ${accounts.find(a => a.id === i.expenseAccountId)?.code ?? '—'}`}>Dịch vụ</span> : accounts.find(a => a.id === i.inventoryAccountId)?.code}</td>
            <ItemCommercialCells item={i} busy={busy} onSave={(body) => act(() => put(`/items/${i.id}/commercial`, body), `Đã lưu thông tin thương mại ${i.code}.`)} />
            <ItemAltUnitCell key={`${i.id}-${i.altUnit}-${i.altFactor}`} item={i} busy={busy} onSave={(altUnit, altFactor) => act(() => put(`/items/${i.id}/alt-unit`, { altUnit, altFactor }), `Đã lưu đơn vị quy đổi ${i.code}.`)} />
            <td><input type="checkbox" aria-label={`Đo độ khô ${i.code}`} checked={i.tracksDryness} disabled={busy}
              onChange={e => act(() => post(`/items/${i.id}/tracks-dryness`, { tracks: e.target.checked }), 'Đã cập nhật theo dõi độ khô.')} /></td>
            <td>{i.tracksDryness && <select aria-label={`Cách tính BDMT xuất ${i.code}`} value={i.issueDrynessBasis ?? 'WarehouseAverage'} disabled={busy}
              onChange={e => act(() => post(`/items/${i.id}/issue-dryness-basis`, { basis: e.target.value }), 'Đã đổi cách tính BDMT phiếu xuất.')}>
              <option value="WarehouseAverage">Bình quân độ khô kho xuất</option><option value="DailyRate">Độ khô công bố theo ngày</option></select>}</td>
            <td><input type="checkbox" aria-label={`Bắt buộc kiểm tra chất lượng ${i.code}`} checked={!!i.requiresQc} disabled={busy}
              onChange={e => act(() => post(`/items/${i.id}/requires-qc`, { requires: e.target.checked }), 'Đã cập nhật yêu cầu kiểm tra chất lượng.')} /></td>
            <td><EntityGroupsButton g={itemGroups} domain="Item" entityId={i.id} title={i.name} /></td><td>{basicButtons('items', i)}</td></tr>)}</tbody></table></div>
        <div className="form-row" style={{ marginTop: 8 }}>
          <label>Mã <input value={item.code} onChange={e => setItem(x => ({ ...x, code: e.target.value.toUpperCase() }))} /></label>
          <label>Tên <input value={item.name} onChange={e => setItem(x => ({ ...x, name: e.target.value }))} /></label>
          <label>ĐVT <input value={item.unit} onChange={e => setItem(x => ({ ...x, unit: e.target.value }))} size={6} /></label>
          <label>TK kho <AccountSelect accounts={accounts} value={item.inventoryAccountId} onChange={v => setItem(x => ({ ...x, inventoryAccountId: v }))}
            filter={a => a.cashKind === 'None' && a.openItemNature === 'None' && !a.requiresPartner} ariaLabel="TK kho" /></label>
          <label><input type="checkbox" checked={item.tracksDryness} onChange={e => setItem(x => ({ ...x, tracksDryness: e.target.checked }))} /> Đo độ khô</label>
          <button disabled={busy || !item.code || !item.name || !item.unit || !item.inventoryAccountId} onClick={() => act(async () => {
            if (!await confirmSimilar('Item', item.name)) return false
            await post('/items', { tracksDryness: item.tracksDryness, code: item.code, name: item.name, unit: item.unit, inventoryAccountCode: accounts.find(a => a.id === item.inventoryAccountId)?.code })
            setItem({ code: '', name: '', unit: '', inventoryAccountId: '', tracksDryness: false })
          }, 'Đã thêm vật tư.')}>Thêm vật tư</button>
        </div>
        <div className="form-row" title="Dịch vụ (vận chuyển thuê, tư vấn…) không theo dõi kho: bán ghi doanh thu, mua ghi chi phí theo tài khoản khai ở đây">
          <label>Dịch vụ — mã <input value={svc.code} onChange={e => setSvc(x => ({ ...x, code: e.target.value.toUpperCase() }))} /></label>
          <label>Tên <input value={svc.name} onChange={e => setSvc(x => ({ ...x, name: e.target.value }))} /></label>
          <label>ĐVT <input value={svc.unit} onChange={e => setSvc(x => ({ ...x, unit: e.target.value }))} size={6} /></label>
          <label>TK doanh thu <AccountSelect accounts={accounts} value={svc.revenueAccountId} onChange={v => setSvc(x => ({ ...x, revenueAccountId: v }))}
            filter={a => a.cashKind === 'None' && a.openItemNature === 'None' && !a.requiresPartner} ariaLabel="TK doanh thu dịch vụ" /></label>
          <label>TK chi phí <AccountSelect accounts={accounts} value={svc.expenseAccountId} onChange={v => setSvc(x => ({ ...x, expenseAccountId: v }))}
            filter={a => a.cashKind === 'None' && a.openItemNature === 'None' && !a.requiresPartner} ariaLabel="TK chi phí dịch vụ" /></label>
          <button disabled={busy || !svc.code || !svc.name || !svc.unit} onClick={() => act(async () => {
            if (!await confirmSimilar('Item', svc.name)) return false
            await post('/items/service', { code: svc.code, name: svc.name, unit: svc.unit, revenueAccountCode: accounts.find(a => a.id === svc.revenueAccountId)?.code ?? null, expenseAccountCode: accounts.find(a => a.id === svc.expenseAccountId)?.code ?? null })
            setSvc({ code: '', name: '', unit: '', revenueAccountId: '', expenseAccountId: '' })
          }, 'Đã thêm dịch vụ.')}>Thêm dịch vụ</button>
        </div>
      </section>
    </>
  )
}

function Years() {
  const [y, setY] = useState({ code: '', startDate: '', endDate: '' })
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  return (
    <section className="panel">
      <h3>Mở năm tài chính mới</h3>
      <p className="muted">Kỳ kế toán theo tháng được tạo tự động; khóa / mở kỳ ở màn hình Kỳ kế toán.</p>
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok">{info}</div>}
      <div className="form-row">
        <label>Mã năm <input value={y.code} onChange={e => setY(x => ({ ...x, code: e.target.value }))} placeholder="2027" /></label>
        <label>Từ ngày <input type="date" value={y.startDate} onChange={e => setY(x => ({ ...x, startDate: e.target.value }))} /></label>
        <label>Đến ngày <input type="date" value={y.endDate} onChange={e => setY(x => ({ ...x, endDate: e.target.value }))} /></label>
        <button disabled={busy || !y.code || !y.startDate || !y.endDate} onClick={() => run(async () => { await post('/fiscal-years', y); setInfo(`Đã mở năm tài chính ${y.code}.`); setY({ code: '', startDate: '', endDate: '' }) })}>Mở năm</button>
      </div>
    </section>
  )
}

/** Một người được lập và duyệt, hay bắt buộc hai người khác nhau. Áp dụng cho mọi bước duyệt của công ty. */
function ApprovalPolicy() {
  const [distinct, setDistinct] = useState<boolean | null>(null)
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => setDistinct((await get<{ requireDistinctApprover: boolean }>('/settings/approval')).requireDistinctApprover)), [run])
  useEffect(() => { load() }, [load])
  const choose = (v: boolean) => run(async () => { await put('/settings/approval', { requireDistinctApprover: v }); setDistinct(v); setDistinctApprover(v); setInfo('Đã lưu. Áp dụng ngay cho các thao tác duyệt tiếp theo.') })
  return (
    <section className="panel">
      <h3>Quy trình lập và duyệt</h3>
      <p className="muted">Chọn cách làm của công ty. Cả hai cách đều được ghi nhật ký kiểm toán và chỉ người có quyền Thiết lập hệ thống mới đổi được.</p>
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok">{info}</div>}
      {distinct !== null && (
        <div className="form-row" style={{ flexDirection: 'column' }}>
          <label className="check"><input type="radio" name="approval" disabled={busy} checked={!distinct} onChange={() => choose(false)} />
            <span><b>Một người lập và duyệt được</b> — phù hợp doanh nghiệp nhỏ, ít nhân sự.</span></label>
          <label className="check"><input type="radio" name="approval" disabled={busy} checked={distinct} onChange={() => choose(true)} />
            <span><b>Lập và duyệt do hai người khác nhau</b> — kiểm soát chéo, áp dụng cho chứng từ, hóa đơn, phiếu kho, thẻ tài sản, khế ước vay, đơn hàng, lệnh chi và xác minh mẫu báo cáo.</span></label>
        </div>
      )}
    </section>
  )
}
