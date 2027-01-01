import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import { formatLots, type LotPick } from './lots'
import { get, post, put } from './api'
import { askText } from './ask'
import { AccountSelect, DoneMsg, ErrorBox, FlowStrip, Modal, ModalClose } from './common'
import type { Info } from './done'
import { FormButtons } from './FormPrint'
import { useAction } from './hooks'
import { addMoney, formatDate, formatMoney, parseMoney, subMoney, today } from './money'
import { MoneyInput } from './MoneyInput'
import { wantsNew } from './opentarget'
import { PasteLines } from './PasteLines'
import type { PasteColumn } from './pastetable'
import { loadFormPrint } from './printdata'
import { QtyInput } from './QtyInput'
import { useFilterState } from './filterstate'
import { matchesQuery } from './filter'
import { useFormShortcuts } from './shortcuts'
import { SmartFilter } from './SmartFilter'
import { applyCount, countLines, keepSurplus, surplusQty, surplusState, typeSurplus, type CountRow } from './stockcount'
import { confirmDiscard, useOpenGuard } from './unsaved'
import { stockCountForm } from './voucherform'
import { who } from './approval'

type Status = 'Draft' | 'Confirmed' | 'Adjusted' | 'Cancelled'
const STATUS: Record<Status, string> = { Draft: 'Nháp (chờ xác nhận)', Confirmed: 'Đã xác nhận', Adjusted: 'Đã lập phiếu điều chỉnh', Cancelled: 'Đã hủy' }
const DOC: Record<string, string> = { Draft: 'nháp', Posted: 'đã ghi sổ', Cancelled: 'đã hủy', Reversed: 'đã đảo' }
interface Member { name: string; title: string; role: string }
interface Row { id: string; number: string; warehouseId: string; warehouseCode: string; warehouseName: string; countDate: string; status: Status; lines: number; surplus: number; shortage: number; documents: { id: string; number: string; type: string; status: string }[]; note: string | null; cancelReason: string | null; createdByName: string | null; confirmedByName: string | null; rowVersion: number }
interface Line { lineNo: number; itemId: string; itemCode: string; itemName: string; unit: string; bookQuantity: string; bookValue: string | null; countedQuantity: string; difference: string; damagedQuantity: string; differenceValue: string | null; surplusValue: string | null; counterAccountId: string | null; cause: string | null; lots?: LotPick[] | null }
interface View { row: Row; members: { name: string; title: string | null; role: string | null }[]; lines: Line[]; uncounted: string[]; pendingDocuments: string[] }
interface Form { id: string | null; rowVersion: number; warehouseId: string; date: string; members: Member[]; note: string; rows: CountRow[] | null; loadedDate: string }
interface Props { warehouses: { id: string; code: string; name: string; isActive?: boolean }[]; items: { id: string; code: string; name: string; unit: string; isService?: boolean; tracksLot?: boolean; tracksSerial?: boolean }[]; accounts: Parameters<typeof AccountSelect>[0]['accounts']; past: (reload: unknown) => ReactNode }

const live = (r: Row) => r.documents.filter(d => d.status === 'Draft' || d.status === 'Posted')
const blankForm = (): Form => ({ id: null, rowVersion: 0, warehouseId: '', date: today(), members: [{ name: '', title: '', role: 'Trưởng ban' }, { name: '', title: '', role: 'Ủy viên' }, { name: '', title: '', role: 'Ủy viên' }], note: '', rows: null, loadedDate: '' })

/** Kiểm kê kho theo biên bản: nhập số đếm (nháp), người khác xác nhận thì chốt số sổ, rồi lập phiếu nhập hàng thừa và phiếu xuất hàng thiếu. */
export function StockCounts({ warehouses, items, accounts, past }: Props) {
  const [rows, setRows] = useState<Row[]>([])
  const [f, pf, cf] = useFilterState('stockcounts')
  const [form, setForm] = useState<Form | null>(() => (wantsNew() ? blankForm() : null))
  const [view, setView] = useState<View | null>(null)
  const [info, setInfo] = useState<Info>(null)
  const [reloads, setReloads] = useState(0)
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => { setRows(await get<Row[]>(`/inventory-counts?from=${f.from}&to=${f.to}`)); setReloads(n => n + 1) }), [run, f.from, f.to])
  useEffect(() => { load() }, [load])
  const open = (id: string) => run(async () => setView(await get<View>(`/inventory-counts/${id}`)))
  const edit = (r: Row) => run(async () => {
    const v = await get<View>(`/inventory-counts/${r.id}`)
    setForm({ id: r.id, rowVersion: v.row.rowVersion, warehouseId: r.warehouseId, date: r.countDate, note: r.note ?? '', loadedDate: r.countDate, members: v.members.map(m => ({ name: m.name, title: m.title ?? '', role: m.role ?? '' })),
      rows: v.lines.map(l => ({ itemId: l.itemId, code: l.itemCode, name: l.itemName, unit: l.unit, bookQty: l.bookQuantity, actual: formatMoney(l.countedQuantity), surplusValue: formatMoney(l.surplusValue), surplusFor: l.surplusValue != null ? surplusQty({ actual: l.countedQuantity, bookQty: l.bookQuantity }) ?? undefined : undefined, damaged: l.damagedQuantity === '0' ? '' : formatMoney(l.damagedQuantity), cause: l.cause ?? '', ...(l.lots?.length ? { lots: formatLots(l.lots, !!items.find(i => i.id === l.itemId)?.tracksSerial), serial: !!items.find(i => i.id === l.itemId)?.tracksSerial } : {}) })) })
  })
  const act = (msg: string, fn: () => Promise<unknown>) => run(async () => { await fn(); setInfo(msg); setView(null); await load() })
  const shown = rows.filter(r => (!f.chip || (f.chip === 'open' ? r.status === 'Confirmed' && r.surplus + r.shortage > 0 : r.status === f.chip)) && matchesQuery(`${r.number} ${r.warehouseCode} ${r.warehouseName} ${r.note ?? ''} ${r.documents.map(d => d.number).join(' ')}`, null, f.q))
  const count = (fn: (r: Row) => boolean) => rows.filter(fn).length
  return (
    <>
      <div className="toolbar"><button onClick={load} disabled={busy}>Tải lại</button>{!form && <button className="primary" onClick={() => setForm(blankForm())}>Lập biên bản kiểm kê</button>}</div>
      <FlowStrip steps={[
        { label: 'Biên bản kiểm kê (số đếm, phẩm chất, ban kiểm kê)', journal: false, count: `${count(r => r.status === 'Draft')} chờ xác nhận` },
        { label: `Xác nhận, chốt số sổ (${who()})`, journal: false, count: `${count(r => r.status === 'Confirmed' && r.surplus + r.shortage > 0)} chờ lập phiếu` },
        { label: 'Phiếu nhập hàng thừa, phiếu xuất hàng thiếu', journal: true, count: `${count(r => live(r).some(d => d.status === 'Draft'))} chờ ghi sổ` },
      ]} />
      <ErrorBox error={error} />
      {!error && <DoneMsg done={info} />}
      {form && <CountForm key={form.id ?? 'new'} initial={form} warehouses={warehouses} items={items} onClose={() => setForm(null)} onSaved={async n => { setForm(null); setInfo(null); await load(); setInfo(`Đã lưu biên bản ${n} (nháp). Người xác nhận mở biên bản để chốt số sổ.`) }} />}
      <SmartFilter label="Biên bản kiểm kê kho" state={f} patch={pf} clear={cf} dateLabel="ngày kiểm kê" shown={shown.length} total={rows.length} placeholder="Tìm số biên bản, kho, số phiếu, ghi chú"
        chips={[{ key: 'Draft', label: 'Chờ xác nhận', count: count(r => r.status === 'Draft') }, { key: 'open', label: 'Chờ lập phiếu', count: count(r => r.status === 'Confirmed' && r.surplus + r.shortage > 0) }, { key: 'Adjusted', label: 'Đã lập phiếu', count: count(r => r.status === 'Adjusted') }]} />
      <div className="scroll"><table className="grid" aria-label="Biên bản kiểm kê kho">
        <thead><tr><th>Số</th><th>Ngày</th><th>Kho</th><th className="num">Mặt hàng</th><th>Chênh lệch</th><th>Trạng thái</th><th>Phiếu điều chỉnh</th><th /></tr></thead>
        <tbody>{shown.map(r => <tr key={r.id}><td>{r.number}</td><td>{formatDate(r.countDate)}</td><td>{r.warehouseCode} – {r.warehouseName}</td><td className="num">{r.lines}</td>
          <td>{r.status === 'Draft' ? '' : r.surplus + r.shortage === 0 ? 'Khớp' : `${r.surplus} thừa, ${r.shortage} thiếu`}</td><td>{STATUS[r.status]}{r.status === 'Adjusted' && live(r).length === 0 && ' (phiếu đã hủy, lập lại được)'}</td>
          <td>{r.documents.map(d => <div key={d.id}>{d.number} ({DOC[d.status] ?? d.status})</div>)}</td>
          <td style={{ whiteSpace: 'nowrap' }}><button disabled={busy} onClick={() => open(r.id)}>Xem / In</button>
            {r.status === 'Draft' && <button disabled={busy || !!form} onClick={() => edit(r)}>Sửa</button>}
            {r.status !== 'Cancelled' && live(r).length === 0 && <button className="danger" disabled={busy} onClick={async () => { const n = await askText('Lý do hủy biên bản:'); if (n?.trim()) act(`Đã hủy biên bản ${r.number}.`, () => post(`/inventory-counts/${r.id}/cancel?rowVersion=${r.rowVersion}`, { reason: n.trim() })) }}>Hủy</button>}</td></tr>)}
          {shown.length === 0 && !busy && !error && <tr><td colSpan={8} className="muted">Chưa có biên bản kiểm kê kho trong khoảng ngày.</td></tr>}</tbody>
      </table></div>
      {view && <CountDetail view={view} accounts={accounts} busy={busy} error={error} onClose={() => setView(null)} act={act} />}
      {past(reloads)}
    </>
  )
}

function CountForm({ initial, warehouses, items, onClose, onSaved }: { initial: Form; warehouses: Props['warehouses']; items: Props['items']; onClose: () => void; onSaved: (number: string) => void }) {
  const [form, setForm] = useState(initial)
  const [loads, setLoads] = useState(0)   // mỗi lần lấy lại tồn thì bỏ nút hoàn tác dán cũ, vì bảng trước đó mang tồn của lần trước
  const undo = useRef<CountRow[]>([])
  const { busy, error, run } = useAction()
  const dirty = useOpenGuard([form.warehouseId, form.date, form.members, form.note, form.rows?.filter(r => r.actual)], form.id ?? 'new')
  const patch = (p: Partial<Form>) => setForm(s => ({ ...s, ...p }))
  const { rows } = form, stale = rows != null && form.loadedDate !== form.date
  const goods = useMemo(() => items.filter(i => !i.isService), [items])
  const tracked = useMemo(() => new Map(items.filter(i => i.tracksLot || i.tracksSerial).map(i => [i.id, !!i.tracksSerial])), [items])
  const take = () => run(async () => {
    const s = await get<{ itemId: string; itemCode: string; itemName: string; unit: string; closingQty: string }[]>(`/stock/quantities?asOf=${form.date}&warehouseId=${form.warehouseId}`)
    // Lấy lại tồn thì giữ số đếm đã nhập, kể cả mặt hàng không còn trên sổ ở ngày mới.
    const typed = new Map((rows ?? []).map(r => [r.itemId, r])), book = new Set(s.map(r => r.itemId))
    const next = s.map(r => ({ itemId: r.itemId, code: r.itemCode, name: r.itemName, unit: r.unit, actual: '', surplusValue: '', damaged: '', cause: '', ...typed.get(r.itemId), bookQty: r.closingQty }))
    patch({ rows: [...next, ...(rows ?? []).filter(r => !book.has(r.itemId) && r.actual.trim()).map(r => ({ ...r, bookQty: '0' }))], loadedDate: form.date }); setLoads(n => n + 1)
  })
  const columns = useMemo<PasteColumn[]>(() => [
    { key: 'item', label: 'Mã vật tư', aliases: ['ma hang', 'vat tu', 'ma'], kind: 'code', codes: goods.map(({ id, code, name }) => ({ id, code, name })), unique: true }, { key: 'actual', label: 'Thực tế', aliases: ['so luong', 'so luong thuc te', 'sl thuc te', 'kiem ke', 'sl'], kind: 'quantity' },
    { key: 'value', label: 'Giá trị nhập (nếu thừa)', aliases: ['gia tri', 'thanh tien'], kind: 'money', optional: true }, { key: 'damaged', label: 'Kém phẩm chất', aliases: ['kem pham chat', 'hong', 'hu hong'], kind: 'quantity', optional: true }, { key: 'cause', label: 'Nguyên nhân', aliases: ['nguyen nhan', 'ghi chu'], kind: 'text', optional: true }], [goods])
  const upd = (i: number, p: Partial<CountRow>) => patch({ rows: rows!.map((r, j) => (j === i ? { ...r, ...p } : r)) })
  const member = (i: number, p: Partial<Member>) => patch({ members: form.members.map((m, j) => (j === i ? { ...m, ...p } : m)) })
  const diff = (r: CountRow) => { const a = parseMoney(r.actual); return a == null ? null : subMoney(a, r.bookQty) }
  const counted = (rows ?? []).filter(r => r.actual.trim()).length
  const save = () => run(async () => {
    if (busy || stale || !rows) return
    const body = { warehouseId: form.warehouseId, countDate: form.date, note: form.note || null, members: form.members.filter(m => m.name.trim()), lines: countLines(rows) }
    const saved = form.id ? await put<{ number: string }>(`/inventory-counts/${form.id}?rowVersion=${form.rowVersion}`, body) : await post<{ number: string }>('/inventory-counts', body)
    onSaved(saved.number)
  })
  const close = async () => { if (await confirmDiscard(dirty)) onClose() }
  useFormShortcuts({ save, close, busy })
  return (
    <div className="panel" role="group" aria-label="Nhập biên bản kiểm kê kho">
      <div className="toolbar">
        <label>Kho<select value={form.warehouseId} disabled={busy} onChange={e => patch({ warehouseId: e.target.value, rows: null })}><option value="">— chọn —</option>{warehouses.map(w => <option key={w.id} value={w.id}>{w.code} – {w.name}</option>)}</select></label>
        <label>Ngày kiểm kê<input type="date" value={form.date} disabled={busy} onChange={e => patch({ date: e.target.value })} /></label>
        <button disabled={busy || !form.warehouseId} onClick={take}>Lấy tồn sổ sách</button>
      </div>
      <ErrorBox error={error} />
      {stale && <div className="msg error">Tồn sổ sách đang hiện là của ngày {formatDate(form.loadedDate)}. Bấm "Lấy tồn sổ sách" để lấy tồn ngày {formatDate(form.date)}; số thực tế đã nhập được giữ lại.</div>}
      {rows && <>
        <div className="scroll"><table className="grid">
          <thead><tr><th>Vật tư</th><th>ĐVT</th><th className="num">Tồn sổ sách</th><th className="num">Thực tế</th><th className="num">Chênh lệch</th><th className="num">Kém phẩm chất</th><th>Nguyên nhân</th><th className="num">Giá trị nhập (nếu thừa)</th>{tracked.size > 0 && <th title="Số đếm từng lô: mã: số lượng (lô mới thêm ngày sản xuất, hạn dùng). Số sê-ri: các số đếm thấy, cách nhau dấu phẩy.">Đếm theo lô, số sê-ri</th>}</tr></thead>
          <tbody>{rows.map((r, i) => { const d = diff(r); return (
            <tr key={r.itemId}><td>{r.code} – {r.name}</td><td>{r.unit}</td><td className="num">{formatMoney(r.bookQty)}</td>
              <td><QtyInput className="num" size={10} aria-label={`Thực tế ${r.code}`} value={r.actual} onChange={e => upd(i, { actual: e.target.value })} /></td>
              <td className="num" style={{ color: d && d !== '0' ? 'var(--danger)' : undefined }}>{d == null ? '' : formatMoney(d)}</td>
              <td><QtyInput className="num" size={8} aria-label={`Kém phẩm chất ${r.code}`} value={r.damaged} onChange={e => upd(i, { damaged: e.target.value })} /></td>
              <td><input aria-label={`Nguyên nhân ${r.code}`} value={r.cause} onChange={e => upd(i, { cause: e.target.value })} /></td>
              <td>{surplusState(r) !== 'none' && <MoneyInput aria-label={`Giá trị ${r.code}`} value={r.surplusValue} placeholder="theo đơn giá sổ" aria-invalid={surplusState(r) === 'changed' || undefined}
                onChange={e => patch({ rows: rows.map((x, j) => (j === i ? typeSurplus(x, e.target.value) : x)) })} />}
                {surplusState(r) === 'changed' && <div className="muted" role="status" style={{ color: 'var(--danger)' }}>Nhập cho lượng thừa {r.surplusFor ? formatMoney(r.surplusFor) : 'trước'}, nay thừa {formatMoney(surplusQty(r)!)}.{' '}
                  <button className="link" onClick={() => patch({ rows: rows.map((x, j) => (j === i ? keepSurplus(x) : x)) })}>Giữ giá trị</button></div>}</td>
              {tracked.size > 0 && <td>{tracked.has(r.itemId) && <input aria-label={`Đếm theo lô ${r.code}`} size={24} value={r.lots ?? ''} placeholder={tracked.get(r.itemId) ? 'S001, S002' : 'L01: 25; L02: 22'}
                onChange={e => upd(i, { lots: e.target.value, serial: tracked.get(r.itemId) })} />}</td>}</tr>) })}
            {rows.length === 0 && <tr><td colSpan={tracked.size > 0 ? 9 : 8} className="muted">Kho chưa có vật tư phát sinh đến ngày này. Dán bảng đếm ở dưới để thêm mặt hàng.</td></tr>}</tbody>
        </table></div>
        <PasteLines key={loads} columns={columns} disabled={busy || stale} onUndo={() => patch({ rows: undo.current })} onAdd={pasted => { undo.current = rows; patch({ rows: applyCount(rows, pasted, goods) }) }} />
        {counted < rows.length && <p className="muted">Còn {rows.length - counted} mặt hàng chưa nhập số thực tế: các dòng đó không vào biên bản. Đếm được 0 thì nhập 0.</p>}
        <table className="grid"><thead><tr><th>Ban kiểm kê: họ tên</th><th>Chức vụ</th><th>Vai trò</th><th /></tr></thead>
          <tbody>{form.members.map((m, i) => <tr key={i}><td><input aria-label={`Thành viên ${i + 1}`} value={m.name} onChange={e => member(i, { name: e.target.value })} /></td><td><input aria-label={`Chức vụ ${i + 1}`} value={m.title} onChange={e => member(i, { title: e.target.value })} /></td>
            <td><input aria-label={`Vai trò ${i + 1}`} value={m.role} onChange={e => member(i, { role: e.target.value })} /></td><td><button onClick={() => patch({ members: form.members.filter((_, j) => j !== i) })}>Bỏ</button></td></tr>)}</tbody></table>
        <button onClick={() => patch({ members: [...form.members, { name: '', title: '', role: 'Ủy viên' }] })}>Thêm thành viên</button>
        <label style={{ display: 'block', marginTop: 8 }}>Ghi chú<input style={{ width: '100%' }} value={form.note} onChange={e => patch({ note: e.target.value })} /></label>
      </>}
      <div className="toolbar" style={{ marginTop: 8 }}><button className="primary" disabled={busy || stale || counted === 0} onClick={save}>Lưu biên bản</button><button disabled={busy} onClick={close}>Đóng</button></div>
    </div>
  )
}

function CountDetail({ view, accounts, busy, error, onClose, act }: { view: View; accounts: Props['accounts']; busy: boolean; error: unknown; onClose: () => void; act: (msg: string, fn: () => Promise<unknown>) => void }) {
  const r = view.row, off = view.lines.filter(l => l.difference !== '0'), over = off.filter(l => !l.difference.startsWith('-')), short = off.length - over.length
  const [plan, setPlan] = useState({ date: r.countDate, surplus: '', shortage: '', values: {} as Record<string, string> })
  const [problem, setProblem] = useState<unknown>(null)
  const dirty = useOpenGuard(plan, r.id), canAdjust = (r.status === 'Confirmed' || r.status === 'Adjusted') && off.length > 0 && live(r).length === 0
  const adjust = () => {
    const wrong = over.find(l => plan.values[l.itemId]?.trim() && parseMoney(plan.values[l.itemId]) == null)
    if (wrong) { setProblem(new Error(`Giá trị hàng thừa của ${wrong.itemCode} không hợp lệ.`)); return }
    setProblem(null)
    act(`Đã lập phiếu điều chỉnh (nháp) theo biên bản ${r.number}. Ghi sổ ở tab Phiếu kho (${who()} ghi sổ).`, () => post(`/inventory-counts/${r.id}/adjust?rowVersion=${r.rowVersion}`, { date: plan.date, surplusAccountId: plan.surplus || null, shortageAccountId: plan.shortage || null,
      lines: over.filter(l => plan.values[l.itemId]?.trim()).map(l => ({ itemId: l.itemId, surplusValue: parseMoney(plan.values[l.itemId]) })) }))
  }
  const print = async () => {
    const data = await loadFormPrint('05-VT', r.countDate)
    return { data, form: stockCountForm({ warehouse: `${r.warehouseCode} – ${r.warehouseName}`, date: r.countDate, number: r.number, members: view.members, stamp: r.status === 'Draft' ? 'BẢN NHÁP, CHƯA XÁC NHẬN' : r.status === 'Cancelled' ? 'ĐÃ HỦY' : undefined,
      rows: view.lines.map(l => ({ code: l.itemCode, name: l.itemName, unit: l.unit, bookQty: l.bookQuantity, bookValue: l.bookValue, actual: l.countedQuantity, surplusValue: l.surplusValue, damaged: l.damagedQuantity })) }, data) }
  }
  const worth = off.map(l => l.differenceValue)
  return (
    <Modal title={`Biên bản kiểm kê ${r.number}`} onClose={onClose} busy={busy} dirty={dirty} footer={<>
      {r.status === 'Draft' && <button className="primary" disabled={busy} onClick={() => act(`Đã xác nhận biên bản ${r.number}; số sổ đã chốt.`, () => post(`/inventory-counts/${r.id}/confirm?rowVersion=${r.rowVersion}`))}>Xác nhận</button>}
      {canAdjust && <button className="primary" disabled={busy} onClick={adjust}>Lập phiếu điều chỉnh ({over.length} thừa, {short} thiếu)</button>}
      <FormButtons printLabel="In biên bản" label={`Biên bản kiểm kê ${r.number}`} fileName={r.number} load={print} /><ModalClose disabled={busy} /></>}>
      <ErrorBox error={problem ?? error} />
      <p>Kho <b>{r.warehouseCode} – {r.warehouseName}</b>, ngày {formatDate(r.countDate)} · <b>{STATUS[r.status]}</b>{r.cancelReason && ` · Lý do hủy: ${r.cancelReason}`}{r.createdByName && ` · Người lập: ${r.createdByName}`}{r.confirmedByName && ` · Người xác nhận: ${r.confirmedByName}`}</p>
      {r.status === 'Draft' && <p className="muted">Số sổ đang hiện là số hiện thời; khi xác nhận, số sổ được chốt và không sửa được nữa.</p>}
      {view.pendingDocuments.length > 0 && <div className="msg error">Kho còn phiếu nháp đến ngày kiểm kê, chưa vào số sổ: {view.pendingDocuments.join(', ')}. Nên ghi sổ hoặc hủy trước khi xác nhận.</div>}
      {view.uncounted.length > 0 && <div className="msg error">Còn tồn trên sổ nhưng chưa đếm: {view.uncounted.join('; ')}.</div>}
      <div className="scroll"><table className="grid">
        <thead><tr><th>Vật tư</th><th>ĐVT</th><th className="num">Sổ sách</th><th className="num">Thực tế</th><th className="num">Chênh lệch</th><th className="num">Giá trị chênh lệch</th><th className="num">Kém phẩm chất</th><th>Nguyên nhân</th></tr></thead>
        <tbody>{view.lines.map(l => <tr key={l.itemId}><td>{l.itemCode} – {l.itemName}</td><td>{l.unit}</td><td className="num">{formatMoney(l.bookQuantity)}</td><td className="num">{formatMoney(l.countedQuantity)}</td>
          <td className="num" style={{ color: l.difference !== '0' ? 'var(--danger)' : undefined }}>{l.difference === '0' ? 'Khớp' : formatMoney(l.difference)}</td>
          <td className="num">{canAdjust && !l.difference.startsWith('-') && l.difference !== '0' ? <MoneyInput size={12} aria-label={`Giá trị thừa ${l.itemCode}`} placeholder={l.differenceValue ? formatMoney(l.differenceValue) : 'nhập giá trị'} value={plan.values[l.itemId] ?? ''} onChange={e => setPlan({ ...plan, values: { ...plan.values, [l.itemId]: e.target.value } })} /> : l.difference === '0' ? '' : formatMoney(l.differenceValue)}</td>
          <td className="num">{l.damagedQuantity === '0' ? '' : formatMoney(l.damagedQuantity)}</td><td>{l.cause}</td></tr>)}</tbody>
        {off.length > 0 && !canAdjust && worth.every(v => v !== null) && <tfoot><tr><td colSpan={5}>Cộng giá trị chênh lệch</td><td className="num">{formatMoney(addMoney(worth as string[]))}</td><td colSpan={2} /></tr></tfoot>}
      </table></div>
      {view.members.length > 0 ? <p>Ban kiểm kê: {view.members.map(m => [m.name, m.title, m.role].filter(Boolean).join(', ')).join('; ')}.</p> : r.status === 'Draft' && <div className="msg error">Chưa có thành viên ban kiểm kê: bổ sung trước khi xác nhận.</div>}
      {r.documents.length > 0 && <p>Phiếu điều chỉnh: {r.documents.map(d => `${d.number} (${DOC[d.status] ?? d.status})`).join(', ')}.</p>}
      {canAdjust && <><div className="form-row">
        <label>Ngày ghi phiếu<input type="date" value={plan.date} onChange={e => setPlan({ ...plan, date: e.target.value })} /></label>
        {over.length > 0 && <label>TK đối ứng hàng thừa<AccountSelect accounts={accounts} value={plan.surplus} onChange={surplus => setPlan(p => ({ ...p, surplus }))} ariaLabel="TK hàng thừa" /></label>}
        {short > 0 && <label>TK đối ứng hàng thiếu<AccountSelect accounts={accounts} value={plan.shortage} onChange={shortage => setPlan(p => ({ ...p, shortage }))} ariaLabel="TK hàng thiếu" /></label>}
      </div><p className="muted">Để trống tài khoản thì lấy theo vai trò "Hàng thừa chờ xử lý", "Hàng thiếu chờ xử lý" đã khai ở Thiết lập. Hàng thừa không nhập giá trị thì tính theo đơn giá trên sổ lúc chốt; hàng thiếu do phần mềm tính giá khi ghi sổ.</p></>}
    </Modal>
  )
}
