import { navStore } from './nav'
import { focusRowProps, useOpenTarget } from './opentarget'
import { UnitsPanel, type UnitRow } from './UnitsPanel'
import { choices } from './active'
import { askForm } from './ask'
import { useCallback, useEffect, useState, type ReactNode } from 'react'
import { get, post, put, type Account } from './api'
import { AccountSelect, ErrorBox, Modal } from './common'
import { useAction } from './hooks'
import { DrynessMethods } from './DrynessMethods'
import { ImportData } from './ImportData'
import { CompanyBanks } from './BankAccounts'
import { EntityGroupsButton } from './groupLib'
import { useGroups } from './groupdata'
import { formatDate, formatMoney, parseMoney, today } from './money'
import { QtyInput } from './QtyInput'
import { matchesQuery } from './filter'
import { SmartFilter } from './SmartFilter'
import { useFilterState } from './filterstate'
import { confirmSimilar } from './similar'
import { explainTags } from './reporttags'
import { useListFilter } from './serverlist'
import { ItemSelect } from './ItemSelect'
import { centerChoices, descendants, type CostCenter } from './taxbudget'
import { CostCenterSelect } from './CostCenterSelect'
import { useCostCenters } from './costcenters'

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
  const { busy, error, run } = useAction()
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
  const done = async (msg: string, expand?: string) => { setDialog(null); if (expand) setOpen(s => new Set(s).add(expand)); await load(); setInfo(msg) }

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
      {rows.length === 0 && !busy && !error && <p className="muted">{list.length ? 'Không có tài khoản phù hợp.' : 'Chưa có tài khoản. Nạp danh mục của chế độ kế toán ở Danh mục → Nhập từ Excel/CSV, hoặc bấm Thêm TK cấp 1.'}</p>}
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

interface Warehouse { id: string; code: string; name: string; isActive: boolean; costCenterId?: string | null; policies: { method: string; effectiveFrom: string; note: string }[] }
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

interface Item { id: string; code: string; name: string; unit: string; inventoryAccountId: string | null; isService?: boolean; isPassThroughFee?: boolean; liabilityAccountId?: string | null; revenueAccountId?: string | null; expenseAccountId?: string | null; isActive: boolean; tracksDryness: boolean; requiresQc?: boolean; issueDrynessBasis?: 'WarehouseAverage' | 'DailyRate'; altUnit?: string | null; altFactor?: string | null; salePrice?: string | null; defaultVatRate?: string | null; minStock?: string | null; reorderQty?: string | null; tracksLot?: boolean; tracksSerial?: boolean; costingMethod?: string | null }
const METHOD_VI: Record<string, string> = { Fifo: 'Nhập trước xuất trước', MovingAverage: 'Bình quân tức thời', MonthlyAverage: 'Bình quân cuối tháng' }

const TRACKING_VI = { none: 'Không theo dõi', lot: 'Theo lô, hạn dùng', serial: 'Theo số sê-ri' } as const

/** Theo dõi lô hoặc số sê-ri và giá thực tế đích danh của một vật tư. Máy chủ chỉ cho đổi khi vật tư chưa có nghiệp vụ kho. */
function ItemTrackingCell({ item, busy, onSave }: { item: Item; busy: boolean; onSave: (body: { tracksLot: boolean; tracksSerial: boolean; specificIdentification: boolean }) => void }) {
  const mode: keyof typeof TRACKING_VI = item.tracksSerial ? 'serial' : item.tracksLot ? 'lot' : 'none'
  const specific = item.costingMethod === 'SpecificIdentification'
  const save = (m: keyof typeof TRACKING_VI, sp: boolean) => onSave({ tracksLot: m === 'lot', tracksSerial: m === 'serial', specificIdentification: m !== 'none' && sp })
  return <span style={{ display: 'flex', gap: 6, alignItems: 'center' }}>
    <select aria-label={`Theo dõi lô, số sê-ri ${item.code}`} value={mode} disabled={busy} onChange={e => save(e.target.value as keyof typeof TRACKING_VI, specific)}>
      {Object.entries(TRACKING_VI).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select>
    {mode !== 'none' && <label title="Xuất theo giá của đúng lô, số sê-ri đã chọn thay cho phương pháp của kho"><input type="checkbox" checked={specific} disabled={busy} onChange={e => save(mode, e.target.checked)} /> Giá đích danh</label>}
  </span>
}

const basics = (x: { name: string; unit?: string; isActive?: boolean }) => ({ name: x.name, unit: x.unit ?? null, isActive: x.isActive !== false })

const NO_GROUP = 'none'

function Stock() {
  const [units, setUnits] = useState<UnitRow[]>([])
  const [whs, setWhs] = useState<Warehouse[]>([])
  const [items, setItems] = useState<Item[]>([])
  const [accounts, setAccounts] = useState<Account[]>([])
  const [wh, setWh] = useState({ code: '', name: '' })
  const [policy, setPolicy] = useState({ warehouseId: '', method: 'MovingAverage', effectiveFrom: '', note: '' })
  const itemGroups = useGroups('Item')
  const warehouseGroups = useGroups('Warehouse')
  const centers = useCostCenters()
  const [item, setItem] = useState({ groupId: '', code: '', name: '', unit: '', inventoryAccountId: '', tracksDryness: false })
  const [svc, setSvc] = useState({ groupId: '', code: '', name: '', unit: '', revenueAccountId: '', expenseAccountId: '', fee: false, liabilityAccountId: '' })
  const [added, setAdded] = useState('')   // vật tư vừa thêm luôn hiện, kể cả khi đang lọc nhóm khác
  const lf = useListFilter('items', items, {
    text: i => `${i.code} ${i.name} ${i.unit} ${accounts.find(a => a.id === i.inventoryAccountId)?.code ?? ''}`, amount: i => i.salePrice || null,
    selects: { group: (i, v) => (v === NO_GROUP ? itemGroups.groupsOf(i.id).length === 0 : itemGroups.inGroup(i.id, v)), account: (i, v) => i.inventoryAccountId === v },
    chips: { goods: i => !i.isService, service: i => !!i.isService, dry: i => i.tracksDryness, inactive: i => !i.isActive },
  }, { keep: i => i.code === added, init: navStore.intent?.search ? { q: navStore.intent.search } : undefined })
  const openItem = useOpenTarget('item')
  const stockAccounts = accounts.filter(a => items.some(i => i.inventoryAccountId === a.id))
  const groupChoices = itemGroups.options.filter(o => itemGroups.byId[o.value]?.isActive)
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => {
    setWhs(await get<Warehouse[]>('/warehouses')); setItems(await get<Item[]>('/items')); setAccounts(await get<Account[]>('/accounts'))
  }), [run])
  useEffect(() => { load() }, [load])
  // fn trả false: người dùng chọn xem lại vì tên gần trùng, không lưu và không báo đã lưu.
  const act = (fn: () => Promise<unknown>, msg: string) => run(async () => { if (await fn() === false) return; await load(); setInfo(msg) })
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
        <div className="scroll"><table className="grid"><thead><tr><th>Mã</th><th>Tên</th><th>Phương pháp tính giá xuất kho (hiệu lực từ)</th>{centers.length > 0 && <th title="Phiếu xuất ở kho này để trống bộ phận thì giá vốn, chi phí ghi cho bộ phận này. Chỉ áp cho phiếu ghi sổ sau khi đặt.">Bộ phận xuất kho</th>}<th>Nhóm</th><th /></tr></thead>
          <tbody>{whs.map(w => <tr key={w.id}><td>{w.code}</td><td>{w.name}{!w.isActive && <span className="badge">Ngừng dùng</span>}</td><td>{w.policies.map(p => `${METHOD_VI[p.method] ?? p.method} (từ ${formatDate(p.effectiveFrom)})`).join('; ') || <span className="muted">chưa thiết lập — chưa nhập xuất được</span>}</td>{centers.length > 0 && <td><CostCenterSelect centers={centers} value={w.costCenterId ?? ''} disabled={busy} ariaLabel={`Bộ phận xuất kho ${w.code}`}
            onChange={id => act(() => put(`/warehouses/${w.id}/cost-center`, { costCenterId: id || null }), id ? `Đã đặt bộ phận cho kho ${w.code}.` : `Đã bỏ bộ phận của kho ${w.code}.`)} /></td>}<td><EntityGroupsButton g={warehouseGroups} domain="Warehouse" entityId={w.id} title={w.name} /></td><td>{basicButtons('warehouses', w)}</td></tr>)}
            {whs.length === 0 && !busy && !error && <tr><td colSpan={centers.length > 0 ? 6 : 5} className="muted">Chưa có kho. Nhập mã, tên ở dưới rồi bấm Thêm kho.</td></tr>}</tbody></table></div>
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
      <DrynessMethods needed={items.some(i => i.tracksDryness)} />
      <UnitsPanel onChange={setUnits} />
      <section className="panel">
        <h3>Vật tư, hàng hóa</h3>
        <SmartFilter label="Vật tư" {...lf.bar} placeholder="Tìm mã, tên, đơn vị tính, tài khoản kho"
          selects={[...(itemGroups.options.length ? [{ key: 'group', label: 'Nhóm', options: [{ value: NO_GROUP, label: '(chưa xếp nhóm)' }, ...itemGroups.options] }] : []), ...(stockAccounts.length > 1 ? [{ key: 'account', label: 'TK kho', options: stockAccounts.map(a => ({ value: a.id, label: `${a.code} – ${a.name}` })) }] : [])]}
          chips={[{ key: 'goods', label: 'Hàng hóa, vật tư', count: items.filter(i => !i.isService).length }, { key: 'service', label: 'Dịch vụ', count: items.filter(i => i.isService).length }, { key: 'dry', label: 'Đo độ khô', count: items.filter(i => i.tracksDryness).length }, { key: 'inactive', label: 'Ngừng dùng', count: items.filter(i => !i.isActive).length }]} />
        <div className="scroll"><table className="grid"><thead><tr><th>Mã</th><th>Tên</th><th>ĐVT</th><th>TK kho</th><th className="num">Giá bán</th><th className="num">Thuế GTGT %</th><th className="num" title="Tồn dưới mức này thì vật tư vào danh mục cần đặt hàng">Tồn tối thiểu</th><th className="num">SL đặt tối ưu</th><th /><th>Đơn vị quy đổi cố định</th><th>Đo độ khô (MT/BDMT)</th><th title="Cách tính BDMT tạm cho phiếu xuất chưa có chứng thư">BDMT phiếu xuất</th><th title="Phiếu nhập từ nhà cung cấp / khách trả lại chỉ ghi sổ khi có biên bản kiểm nghiệm đạt toàn bộ số lượng">Bắt buộc kiểm tra chất lượng</th><th title="Chỉ đổi được trước nghiệp vụ kho đầu tiên của vật tư">Theo dõi lô, số sê-ri</th><th>Nhóm</th><th /></tr></thead>
          <tbody>{lf.shown.map(i => <tr key={i.id} {...focusRowProps(i.id, openItem)}><td>{i.code}</td><td>{i.name}{!i.isActive && <span className="badge">Ngừng dùng</span>}</td><td>{i.unit}</td><td>{i.isPassThroughFee ? <span title={`Phí thu hộ: không vào doanh thu, không chịu thuế GTGT, ghi Có TK ${accounts.find(a => a.id === i.liabilityAccountId)?.code ?? 'theo vai trò PASSTHROUGH_FEE_PAYABLE'}`}>Phí thu hộ</span> : i.isService ? <span title={`Dịch vụ — không qua kho. TK doanh thu ${accounts.find(a => a.id === i.revenueAccountId)?.code ?? 'theo vai trò'}, TK chi phí ${accounts.find(a => a.id === i.expenseAccountId)?.code ?? '—'}`}>Dịch vụ</span> : accounts.find(a => a.id === i.inventoryAccountId)?.code}</td>
            <ItemCommercialCells item={i} busy={busy} onSave={(body) => act(() => put(`/items/${i.id}/commercial`, body), `Đã lưu thông tin thương mại ${i.code}.`)} />
            <ItemAltUnitCell key={`${i.id}-${i.altUnit}-${i.altFactor}`} item={i} busy={busy} onSave={(altUnit, altFactor) => act(() => put(`/items/${i.id}/alt-unit`, { altUnit, altFactor }), `Đã lưu đơn vị quy đổi ${i.code}.`)} />
            <td><input type="checkbox" aria-label={`Đo độ khô ${i.code}`} checked={i.tracksDryness} disabled={busy}
              onChange={e => act(() => post(`/items/${i.id}/tracks-dryness`, { tracks: e.target.checked }), 'Đã cập nhật theo dõi độ khô.')} /></td>
            <td>{i.tracksDryness && <select aria-label={`Cách tính BDMT xuất ${i.code}`} value={i.issueDrynessBasis ?? 'WarehouseAverage'} disabled={busy}
              onChange={e => act(() => post(`/items/${i.id}/issue-dryness-basis`, { basis: e.target.value }), 'Đã đổi cách tính BDMT phiếu xuất.')}>
              <option value="WarehouseAverage">Bình quân độ khô kho xuất</option><option value="DailyRate">Độ khô công bố theo ngày</option></select>}</td>
            <td><input type="checkbox" aria-label={`Bắt buộc kiểm tra chất lượng ${i.code}`} checked={!!i.requiresQc} disabled={busy}
              onChange={e => act(() => post(`/items/${i.id}/requires-qc`, { requires: e.target.checked }), 'Đã cập nhật yêu cầu kiểm tra chất lượng.')} /></td>
            <td>{!i.isService && <ItemTrackingCell item={i} busy={busy} onSave={body => act(() => put(`/items/${i.id}/tracking`, body), `Đã lưu cách theo dõi lô, số sê-ri của ${i.code}.`)} />}</td>
            <td><EntityGroupsButton g={itemGroups} domain="Item" entityId={i.id} title={i.name} /></td><td>{basicButtons('items', i)}</td></tr>)}
            {lf.shown.length === 0 && <tr><td colSpan={16} className="muted">{lf.empty ?? 'Chưa có vật tư. Thêm ở dưới hoặc nhập từ Excel.'}</td></tr>}</tbody></table></div>
        <div className="form-row" style={{ marginTop: 8 }}>
          {groupChoices.length > 0 && <label>Nhóm <select aria-label="Nhóm vật tư mới" value={item.groupId} onChange={e => { const id = e.target.value, d = id ? itemGroups.defaultsOf(id) : {}; setItem(x => ({ ...x, groupId: id, unit: d.unit ?? x.unit, inventoryAccountId: d.inventoryAccountId ?? x.inventoryAccountId })) }}><option value="">— không chọn —</option>{groupChoices.map(o => <option key={o.value} value={o.value}>{o.label}</option>)}</select></label>}
          <label>Mã <input value={item.code} onChange={e => setItem(x => ({ ...x, code: e.target.value.toUpperCase() }))} /></label>
          <label>Tên <input value={item.name} onChange={e => setItem(x => ({ ...x, name: e.target.value }))} /></label>
          <label>ĐVT <input list="unit-codes" aria-label="Đơn vị tính vật tư mới" value={item.unit} onChange={e => setItem(x => ({ ...x, unit: e.target.value }))} size={6} />
            <datalist id="unit-codes">{units.filter(u => u.isActive).map(u => <option key={u.id} value={u.code}>{u.name}</option>)}</datalist></label>
          <label>TK kho <AccountSelect accounts={accounts} value={item.inventoryAccountId} onChange={v => setItem(x => ({ ...x, inventoryAccountId: v }))}
            filter={a => a.cashKind === 'None' && a.openItemNature === 'None' && !a.requiresPartner} ariaLabel="TK kho" /></label>
          <label><input type="checkbox" checked={item.tracksDryness} onChange={e => setItem(x => ({ ...x, tracksDryness: e.target.checked }))} /> Đo độ khô</label>
          <button disabled={busy || !item.code || !item.name || !item.unit || !item.inventoryAccountId} onClick={() => act(async () => {
            if (!await confirmSimilar('Item', item.name)) return false
            await post('/items', { groupId: item.groupId || null, tracksDryness: item.tracksDryness, code: item.code, name: item.name, unit: item.unit, inventoryAccountCode: accounts.find(a => a.id === item.inventoryAccountId)?.code })
            setAdded(item.code); setItem({ groupId: item.groupId, code: '', name: '', unit: item.groupId ? item.unit : '', inventoryAccountId: item.groupId ? item.inventoryAccountId : '', tracksDryness: false })
            if (item.groupId) await itemGroups.reload()
          }, 'Đã thêm vật tư.')}>Thêm vật tư</button>
        </div>
        <div className="form-row" title="Dịch vụ (vận chuyển thuê, tư vấn…) không theo dõi kho: bán ghi doanh thu, mua ghi chi phí theo tài khoản khai ở đây">
          {groupChoices.length > 0 && <label>Nhóm <select aria-label="Nhóm dịch vụ mới" value={svc.groupId} onChange={e => { const id = e.target.value, d = id ? itemGroups.defaultsOf(id) : {}; setSvc(x => ({ ...x, groupId: id, unit: d.unit ?? x.unit, revenueAccountId: d.revenueAccountId ?? x.revenueAccountId, expenseAccountId: d.expenseAccountId ?? x.expenseAccountId })) }}><option value="">— không chọn —</option>{groupChoices.map(o => <option key={o.value} value={o.value}>{o.label}</option>)}</select></label>}
          <label>Dịch vụ — mã <input value={svc.code} onChange={e => setSvc(x => ({ ...x, code: e.target.value.toUpperCase() }))} /></label>
          <label>Tên <input value={svc.name} onChange={e => setSvc(x => ({ ...x, name: e.target.value }))} /></label>
          <label>ĐVT <input value={svc.unit} onChange={e => setSvc(x => ({ ...x, unit: e.target.value }))} size={6} /></label>
          <label>TK doanh thu <AccountSelect accounts={accounts} value={svc.revenueAccountId} onChange={v => setSvc(x => ({ ...x, revenueAccountId: v }))}
            filter={a => a.cashKind === 'None' && a.openItemNature === 'None' && !a.requiresPartner} ariaLabel="TK doanh thu dịch vụ" /></label>
          <label>TK chi phí <AccountSelect accounts={accounts} value={svc.expenseAccountId} onChange={v => setSvc(x => ({ ...x, expenseAccountId: v }))}
            filter={a => a.cashKind === 'None' && a.openItemNature === 'None' && !a.requiresPartner} ariaLabel="TK chi phí dịch vụ" /></label>
          <label title="Khoản thu hộ Nhà nước trên hóa đơn bán (phí bảo vệ môi trường nước thải, tiền dịch vụ môi trường rừng): không vào doanh thu, không chịu thuế GTGT"><input type="checkbox" checked={svc.fee} onChange={e => setSvc(x => ({ ...x, fee: e.target.checked }))} /> Phí thu hộ</label>
          {svc.fee && <label>TK phải trả thu hộ <AccountSelect accounts={accounts} value={svc.liabilityAccountId} onChange={v => setSvc(x => ({ ...x, liabilityAccountId: v }))}
            filter={a => a.cashKind === 'None' && a.openItemNature === 'None' && !a.requiresPartner} ariaLabel="TK phải trả thu hộ" /></label>}
          <button disabled={busy || !svc.code || !svc.name || !svc.unit} onClick={() => act(async () => {
            if (!await confirmSimilar('Item', svc.name)) return false
            await post('/items/service', { groupId: svc.groupId || null, code: svc.code, name: svc.name, unit: svc.unit, revenueAccountCode: accounts.find(a => a.id === svc.revenueAccountId)?.code ?? null, expenseAccountCode: accounts.find(a => a.id === svc.expenseAccountId)?.code ?? null, isPassThroughFee: svc.fee, liabilityAccountCode: svc.fee ? accounts.find(a => a.id === svc.liabilityAccountId)?.code ?? null : null })
            setAdded(svc.code); setSvc({ groupId: svc.groupId, code: '', name: '', unit: svc.groupId ? svc.unit : '', revenueAccountId: svc.groupId ? svc.revenueAccountId : '', expenseAccountId: svc.groupId ? svc.expenseAccountId : '', fee: false, liabilityAccountId: '' })
            if (svc.groupId) await itemGroups.reload()
          }, 'Đã thêm dịch vụ.')}>Thêm dịch vụ</button>
        </div>
      </section>
    </>
  )
}

/** Danh mục bộ phận (trung tâm chi phí): nhà máy, trạm bơm, chi nhánh. Không xóa: ngừng dùng thì dữ liệu cũ vẫn giữ bộ phận đã gắn. */
function CostCenters() {
  const [list, setList] = useState<CostCenter[]>([])
  const [f, setF] = useState({ code: '', name: '', parentId: '' })
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => setList(await get<CostCenter[]>('/cost-centers'))), [run])
  useEffect(() => { load() }, [load])
  const act = (fn: () => Promise<unknown>, msg: string) => run(async () => { await fn(); await load(); setInfo(msg) }, { exclusive: true })
  const body = (c: CostCenter, next: Partial<{ name: string; parentId: string | null; isActive: boolean }>) => ({ code: c.code, name: c.name, parentId: c.parentId, isActive: c.isActive, ...next, rowVersion: c.rowVersion })
  const edit = async (c: CostCenter) => {
    const r = await askForm({ title: `Sửa bộ phận ${c.code}`, ok: 'Lưu', note: 'Mã giữ nguyên. Số liệu đã gắn bộ phận không đổi.', fields: [{ key: 'name', label: 'Tên', initial: c.name }] })
    if (r) act(() => put(`/cost-centers/${c.id}`, body(c, { name: r.name })), `Đã sửa ${c.code}.`)
  }
  // Đổi cấp trên có ngày hiệu lực: báo cáo kỳ trước ngày đó vẫn cộng vào cấp trên cũ.
  const move = async (c: CostCenter, parentId: string) => {
    const r = await askForm({ title: `Đổi bộ phận cấp trên của ${c.code}`, ok: 'Đổi', note: 'Số liệu trước ngày hiệu lực vẫn cộng vào bộ phận cấp trên cũ trong báo cáo theo cơ cấu lúc phát sinh.', fields: [{ key: 'from', label: 'Có hiệu lực từ ngày', type: 'date', initial: today() }] })
    if (r) act(() => put(`/cost-centers/${c.id}`, { ...body(c, { parentId: parentId || null }), parentFrom: r.from || null }), `Đã đổi bộ phận cấp trên của ${c.code} từ ngày ${formatDate(r.from)}.`)
  }
  return <>
    <ErrorBox error={error} />
    {info && !error && <div className="msg ok">{info}</div>}
    <section className="panel">
      <p className="muted">Bộ phận dùng để xem kết quả, lập ngân sách theo nhà máy, trạm bơm, chi nhánh. Gắn bộ phận trên dòng chứng từ, phiếu thu chi, dòng hóa đơn (không bắt buộc); báo cáo của bộ phận cấp trên gồm cả bộ phận cấp dưới vào ngày phát sinh (đổi cấp trên thì kỳ cũ vẫn thuộc cấp trên cũ).</p>
      <div className="scroll"><table className="grid"><thead><tr><th>Mã</th><th>Tên</th><th>Thuộc bộ phận</th><th /></tr></thead>
        <tbody>{list.map(c => <tr key={c.id}><td>{'· '.repeat(c.level)}{c.code}</td><td>{c.name}{!c.isActive && <span className="badge">Ngừng dùng</span>}</td>
          <td><ItemSelect ariaLabel={`Bộ phận cấp trên của ${c.code}`} empty="— cấp cao nhất —" disabled={busy} value={c.parentId ?? ''} onChange={v => move(c, v)} items={centerChoices(list, c.parentId).filter(x => !descendants(list, c.id).has(x.id))} /></td>
          <td><span style={{ display: 'flex', gap: 4 }}><button disabled={busy} aria-label={`Sửa ${c.code}`} onClick={() => edit(c)}>Sửa</button>
            <button disabled={busy} aria-label={`${c.isActive ? 'Ngừng dùng' : 'Dùng lại'} ${c.code}`} onClick={() => act(() => put(`/cost-centers/${c.id}`, body(c, { isActive: !c.isActive })), c.isActive ? `Đã ngừng dùng ${c.code}.` : `Đã dùng lại ${c.code}.`)}>{c.isActive ? 'Ngừng dùng' : 'Dùng lại'}</button></span></td></tr>)}
          {list.length === 0 && !busy && !error && <tr><td colSpan={4} className="muted">Chưa có bộ phận. Nhập mã, tên ở dưới rồi bấm Thêm bộ phận.</td></tr>}</tbody></table></div>
      <div className="form-row" style={{ marginTop: 8 }}>
        <label>Mã bộ phận <input value={f.code} maxLength={30} onChange={e => setF(x => ({ ...x, code: e.target.value.toUpperCase() }))} /></label>
        <label>Tên bộ phận <input value={f.name} maxLength={250} onChange={e => setF(x => ({ ...x, name: e.target.value }))} /></label>
        <label>Thuộc bộ phận <ItemSelect ariaLabel="Bộ phận cấp trên" empty="— cấp cao nhất —" value={f.parentId} onChange={v => setF(x => ({ ...x, parentId: v }))} items={centerChoices(list, f.parentId)} /></label>
        <button disabled={busy || !f.code.trim() || !f.name.trim()} onClick={() => act(async () => { await post('/cost-centers', { code: f.code.trim(), name: f.name.trim(), parentId: f.parentId || null }); setF({ code: '', name: '', parentId: f.parentId }) }, 'Đã thêm bộ phận.')}>Thêm bộ phận</button>
      </div>
    </section>
  </>
}

/** Các màn danh mục dùng chung một khung: tiêu đề rồi tới nội dung. */
const page = (title: string, body: ReactNode) => <><div className="toolbar"><h2>{title}</h2></div>{body}</>
export const AccountsView = () => page('Hệ thống tài khoản', <Accounts />)
export const ItemsView = () => page('Kho, vật tư', <Stock />)
export const CompanyBanksView = () => page('Tài khoản ngân hàng của công ty', <CompanyBanks />)
export const ImportView = () => page('Nhập từ Excel/CSV', <ImportData />)
export const CostCentersView = () => page('Bộ phận', <CostCenters />)
