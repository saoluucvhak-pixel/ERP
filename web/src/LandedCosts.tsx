import { ExportButton } from './common'
import { useCallback, useEffect, useState } from 'react'
import { get, post, put } from './api'
import { askConfirm, askReversal, askText } from './ask'
import { Who } from './approval'
import { AccountSelect, DoneMsg, ErrorBox, Modal, ModalClose } from './common'
import { voucherLink, type Done } from './done'
import { useAction, useCatalog } from './hooks'
import { addMoney, formatDate, formatMoney, monthStart, parseMoney, today } from './money'
import { MoneyInput } from './MoneyInput'
import { usePermission } from './perms'
import { useDraftGuard } from './unsaved'
import { SmartFilter } from './SmartFilter'
import { useListFilter } from './serverlist'

interface Doc { id: string; number: string; status: 'Draft' | 'Posted' | 'Reversed' | 'Cancelled'; postingDate: string; basis: 'Value' | 'Quantity'; description: string; voucherId: string | null; rowVersion: number; total: string; inventoryPart: string
  sources: { journalLineId: string; amount: string }[]; targets: { stockDocumentId: string; stockLineNo: number }[] }
interface Source { journalLineId: string; voucherNumber: string; postingDate: string; accountCode: string; partnerName: string | null; description: string; amount: string; allocated: string; remaining: string }
interface Receipt { stockDocumentId: string; number: string; postingDate: string; stockLineNo: number; itemCode: string; itemName: string; unit: string; warehouseCode: string; partnerName: string | null; quantity: string; value: string }
interface Preview { number: string; total: string; inventoryTotal: string; issuedTotal: string; fingerprint: string
  targets: { lineNo: number; number: string; stockLineNo: number; itemCode: string; itemName: string; unit: string; warehouseCode: string; quantity: string; value: string; amount: string; quantityInStock: string; inventoryPart: string
    stock: { warehouseCode: string; amount: string; moved: boolean }[]
    issued: { accountCode: string; amount: string; note: string | null }[] }[] }

const STATUS_VI = { Draft: 'Nháp', Posted: 'Đã ghi sổ', Reversed: 'Đã đảo', Cancelled: 'Đã hủy' }
const BASIS_VI = { Value: 'Theo giá trị', Quantity: 'Theo số lượng' }
const receiptKey = (r: { stockDocumentId: string; stockLineNo: number }) => `${r.stockDocumentId}#${r.stockLineNo}`

/** Phân bổ chi phí mua (cước, bốc xếp) đã ghi sổ vào các dòng phiếu nhập kho. */
export function LandedCosts() {
  const [docs, setDocs] = useState<Doc[] | null>(null)
  const [editing, setEditing] = useState<Doc | 'new' | null>(null)
  const [viewing, setViewing] = useState<{ doc: Doc; preview: Preview } | null>(null)
  const [info, setInfo] = useState<Done | null>(null)
  const { busy, error, run } = useAction()
  const canEdit = usePermission('invoice.document'), canPost = usePermission('voucher.post'), canReverse = usePermission('voucher.reverse')
  const lf = useListFilter('landed-costs', docs ?? [], { text: d => `${d.number} ${d.description}`, amount: d => d.total, date: d => d.postingDate, selects: { status: (d, v) => d.status === v } })
  const load = useCallback(() => run(async () => { setDocs(await get<Doc[]>('/landed-costs')) }), [run])
  useEffect(() => { load() }, [load])
  const act = (fn: () => Promise<Done | null>) => run(async () => { const d = await fn(); if (d) { setInfo(d); setViewing(null); setDocs(await get<Doc[]>('/landed-costs')) } })
  const cancel = (d: Doc) => act(async () => {
    const reason = await askText(`Lý do hủy ${d.number}`)
    if (!reason) return null
    await post(`/landed-costs/${d.id}/cancel?rowVersion=${d.rowVersion}`, { reason })
    return { text: `Đã hủy bảng phân bổ nháp ${d.number}.` }
  })
  const reverse = (d: Doc) => act(async () => {
    const r = await askReversal(`bảng phân bổ ${d.number}`, d.postingDate)
    if (!r) return null
    await post(`/landed-costs/${d.id}/reverse?rowVersion=${d.rowVersion}`, { reason: r.reason, reversalDate: r.date })
    return { text: `Đã đảo ${d.number}. Phần chi phí này phân bổ lại được.` }
  })
  const confirm = () => act(async () => {
    if (!viewing) return null
    const { doc, preview } = viewing
    if (!await askConfirm(`Ghi sổ ${doc.number}?`, `${formatMoney(preview.inventoryTotal)} tăng giá trị tồn kho, ${formatMoney(preview.issuedTotal)} vào tài khoản đã nhận hàng xuất. Sau khi ghi sổ chỉ sửa được bằng cách đảo.`, 'Ghi sổ')) return null
    const done = await post<Doc>(`/landed-costs/${doc.id}/post?rowVersion=${doc.rowVersion}`, { fingerprint: preview.fingerprint })
    return { text: `Đã ghi sổ ${doc.number}.`, links: done.voucherId ? [voucherLink(done.voucherId, 'Mở chứng từ')] : [] }
  })
  return <div className="panel">
    <div className="toolbar"><h3>Phân bổ chi phí mua</h3>{canEdit && <button className="primary" onClick={() => setEditing('new')}>Lập bảng phân bổ</button>}<button onClick={load} disabled={busy}>Tải lại</button></div>
    <p className="muted">Lấy cước vận chuyển, bốc xếp, chi phí mua khác đã ghi sổ rồi chia vào giá các lô hàng đã nhập. Phần hàng còn trong kho tăng giá tồn, phần đã xuất vào tài khoản đã nhận hàng.</p>
    <ErrorBox error={error} />{info && <DoneMsg done={info} />}
    <ExportButton showCurrency fileName="Bang_chi_phi_mua" sheet="Chi phí mua" title="Bảng theo dõi chi phí mua hàng" subtitle="Theo bộ lọc · Số liệu đã lưu"
      columns={[{ header: 'Số' }, { header: 'Ngày' }, { header: 'Diễn giải' }, { header: 'Trạng thái' }, { header: 'Tổng tiền', numeric: true }, { header: 'Vào tồn', numeric: true }]}
      rows={lf.shown.map(d => [d.number, d.postingDate, d.description, ({ Draft: 'Nháp', Posted: 'Đã ghi', Reversed: 'Đã đảo', Cancelled: 'Đã hủy' })[d.status], d.total, d.status === 'Draft' ? null : d.inventoryPart])} />
    <SmartFilter label="Bảng phân bổ chi phí mua" dateLabel="ngày ghi sổ" allDates {...lf.bar} placeholder="Tìm số, diễn giải; ví dụ >50tr" selects={[{ key: 'status', label: 'Trạng thái', options: Object.entries(STATUS_VI).map(([value, label]) => ({ value, label })) }]} />
    <div className="scroll"><table className="grid"><thead><tr><th>Số</th><th>Ngày</th><th>Diễn giải</th><th>Cách chia</th><th className="num">Chi phí</th><th className="num">Vào tồn kho</th><th>Trạng thái</th><th /></tr></thead>
      <tbody>{lf.shown.map(d => <tr key={d.id}><td>{d.number}</td><td>{formatDate(d.postingDate)}</td><td>{d.description}</td><td>{BASIS_VI[d.basis]}</td><td className="num">{formatMoney(d.total)}</td>
        <td className="num">{d.status === 'Draft' || d.status === 'Cancelled' ? '' : formatMoney(d.inventoryPart)}</td><td>{STATUS_VI[d.status]}</td>
        <td>{d.status === 'Draft' && <><button disabled={busy} onClick={() => run(async () => { setViewing({ doc: d, preview: await get<Preview>(`/landed-costs/${d.id}/preview`) }) })}>Xem bảng chia</button>
          {canEdit && <><button disabled={busy} onClick={() => setEditing(d)}>Sửa</button><button disabled={busy} onClick={() => cancel(d)}>Hủy nháp</button></>}</>}
          {d.status === 'Posted' && canReverse && <button disabled={busy} onClick={() => reverse(d)}>Đảo</button>}</td></tr>)}
        {docs && lf.shown.length === 0 && <tr><td colSpan={8} className="muted">{lf.empty ?? 'Chưa có bảng phân bổ nào.'}</td></tr>}</tbody></table></div>
    {editing && <Editor doc={editing === 'new' ? null : editing} onDone={text => { setEditing(null); if (text) { setInfo({ text }); load() } }} />}
    {viewing && <Modal title={`Bảng chia chi phí ${viewing.doc.number}`} busy={busy} onClose={() => setViewing(null)}
      footer={<><button onClick={() => setViewing(null)}>Đóng</button>{canPost && <button className="primary" disabled={busy} onClick={confirm}>Ghi sổ</button>}</>}>
      <ErrorBox error={error} />
      <ExportButton showCurrency fileName={'Cuoc_' + viewing.doc.number} sheet="Phân bổ chi phí mua" title="Bảng phân bổ chi phí mua hàng"
        subtitle={viewing.doc.number + ' · ' + viewing.doc.postingDate + ' · ' + (viewing.doc.basis === 'Value' ? 'Theo giá trị' : 'Theo số lượng') + ' · Xem trước'}
        columns={[{ header: 'Phiếu nhập' }, { header: 'Kho' }, { header: 'Mã hàng' }, { header: 'ĐVT' }, { header: 'Số lượng', numeric: true }, { header: 'Trị giá', numeric: true }, { header: 'Phân bổ', numeric: true }, { header: 'Vào tồn', numeric: true }]}
        rows={viewing.preview.targets.map(t => [t.number, t.warehouseCode, t.itemCode, t.unit, t.quantity, t.value, t.amount, t.inventoryPart])}
        totals={[['Cộng', '', '', '', null, null, viewing.preview.total, viewing.preview.inventoryTotal]]}
        sections={[{ name: 'Hàng đã xuất', columns: [{ header: 'Phiếu nhập' }, { header: 'Mã hàng' }, { header: 'Tài khoản' }, { header: 'Diễn giải' }, { header: 'Số tiền', numeric: true }],
          rows: viewing.preview.targets.flatMap(t => t.issued.map(i => [t.number, t.itemCode, i.accountCode, i.note, i.amount])), totals: [['Cộng', '', '', '', viewing.preview.issuedTotal]] }]} />
      <p>Tổng {formatMoney(viewing.preview.total)}: vào tồn kho <b>{formatMoney(viewing.preview.inventoryTotal)}</b>, theo hàng đã xuất <b>{formatMoney(viewing.preview.issuedTotal)}</b>. <Who /> ghi sổ.</p>
      <div className="scroll"><table className="grid"><thead><tr><th>Phiếu nhập</th><th>Kho</th><th>Mặt hàng</th><th className="num">Số lượng</th><th className="num">Giá trị hàng</th><th className="num">Chi phí nhận</th><th className="num">Còn tồn</th><th className="num">Vào tồn kho</th><th>Phần đã xuất</th></tr></thead>
        <tbody>{viewing.preview.targets.map(t => <tr key={t.lineNo}><td>{t.number}</td><td>{t.warehouseCode}</td><td>{t.itemCode} – {t.itemName}</td><td className="num">{formatMoney(t.quantity)} {t.unit}</td><td className="num">{formatMoney(t.value)}</td>
          <td className="num">{formatMoney(t.amount)}</td><td className="num">{formatMoney(t.quantityInStock)}</td><td className="num">{formatMoney(t.inventoryPart)}{t.stock.some(x => x.moved) && t.stock.map(x => <div key={x.warehouseCode} className="muted">{x.warehouseCode}: {formatMoney(x.amount)}</div>)}</td>
          <td>{t.issued.map(x => <div key={x.accountCode + (x.note ?? '')}>{x.accountCode}: {formatMoney(x.amount)}{x.note && <span className="muted"> ({x.note})</span>}</div>)}</td></tr>)}</tbody></table></div>
    </Modal>}
  </div>
}

function Editor({ doc, onDone }: { doc: Doc | null; onDone: (text?: string) => void }) {
  const { postable } = useCatalog()
  const { busy, error, run } = useAction()
  const [head, setHead] = useState({ postingDate: doc?.postingDate ?? today(), basis: doc?.basis ?? 'Value' as Doc['basis'], description: doc?.description ?? 'Phân bổ chi phí mua hàng' })
  const [range, setRange] = useState({ accountId: '', from: monthStart(), to: today() })
  const [sources, setSources] = useState<Source[]>([])
  const [receipts, setReceipts] = useState<Receipt[]>([])
  // Khóa và số tiền đã chọn giữ riêng khỏi danh sách đang hiện: đổi khoảng ngày để tìm thêm không làm mất lựa chọn.
  const [amounts, setAmounts] = useState<Record<string, string>>(() => Object.fromEntries((doc?.sources ?? []).map(s => [s.journalLineId, formatMoney(s.amount)])))
  const [names, setNames] = useState<Record<string, string>>({})
  const [picked, setPicked] = useState<string[]>(() => (doc?.targets ?? []).map(receiptKey))
  const [dirty] = useDraftGuard([head, amounts, picked])
  const find = () => run(async () => {
    const q = `from=${range.from}&to=${range.to}`
    const [s, r] = await Promise.all([range.accountId ? get<Source[]>(`/landed-costs/sources?accountId=${range.accountId}&${q}`) : Promise.resolve([]), get<Receipt[]>(`/landed-costs/receipts?${q}&asOf=${head.postingDate}`)])
    setSources(s); setReceipts(r)
    setNames(n => ({ ...n, ...Object.fromEntries(s.map(x => [x.journalLineId, `${x.voucherNumber} · ${x.accountCode}`])), ...Object.fromEntries(r.map(x => [receiptKey(x), `${x.number} · ${x.itemCode}`])) }))
  })
  const chosen = Object.keys(amounts)
  const values = chosen.map(k => parseMoney(amounts[k]))
  const total = values.some(v => v == null) ? null : addMoney(values as string[])
  const drop = (key: string) => setAmounts(a => Object.fromEntries(Object.entries(a).filter(([k]) => k !== key)))
  const toggle = (key: string) => setPicked(p => p.includes(key) ? p.filter(k => k !== key) : [...p, key])
  const save = () => run(async () => {
    if (total == null) throw new Error('Có số tiền phân bổ không hợp lệ hoặc có hai cách hiểu. Sửa ô đó rồi lưu.')
    const body = { ...head, sources: chosen.map((k, i) => ({ journalLineId: k, amount: values[i] })), targets: picked.map(k => ({ stockDocumentId: k.split('#')[0], stockLineNo: Number(k.split('#')[1]) })) }
    const saved = doc ? await put<Doc>(`/landed-costs/${doc.id}?rowVersion=${doc.rowVersion}`, body) : await post<Doc>('/landed-costs', body)
    onDone(`Đã lưu bảng phân bổ ${saved.number} (Nháp). Bấm "Xem bảng chia" để kiểm tra rồi ghi sổ.`)
  })
  return <Modal title={doc ? `Sửa bảng phân bổ ${doc.number}` : 'Lập bảng phân bổ chi phí mua'} busy={busy} dirty={dirty} onClose={() => onDone()}
    footer={<><span className="muted">Đã chọn {chosen.length} khoản chi phí, tổng {total == null ? 'chưa đọc được' : formatMoney(total)}; {picked.length} dòng phiếu nhập.</span><ModalClose disabled={busy} /><button className="primary" disabled={busy || !chosen.length || !picked.length} onClick={save}>Lưu nháp</button></>}>
    <ErrorBox error={error} />
    <div className="form-row">
      <label>Ngày hạch toán<input type="date" value={head.postingDate} onChange={e => { setReceipts([]); setHead(h => ({ ...h, postingDate: e.target.value })) }} /></label>
      <label>Cách chia<select value={head.basis} onChange={e => setHead(h => ({ ...h, basis: e.target.value as Doc['basis'] }))}><option value="Value">Theo giá trị hàng</option><option value="Quantity">Theo số lượng (cùng đơn vị tính)</option></select></label>
      <label style={{ flex: 1, minWidth: 220 }}>Diễn giải<input value={head.description} onChange={e => setHead(h => ({ ...h, description: e.target.value }))} /></label>
    </div>
    <div className="form-row">
      <label>Tài khoản đang giữ chi phí<AccountSelect accounts={postable} value={range.accountId} onChange={id => setRange(r => ({ ...r, accountId: id }))} ariaLabel="Tài khoản đang giữ chi phí" /></label>
      <label>Từ ngày<input type="date" value={range.from} onChange={e => setRange(r => ({ ...r, from: e.target.value }))} /></label>
      <label>Đến ngày<input type="date" value={range.to} onChange={e => setRange(r => ({ ...r, to: e.target.value }))} /></label>
      <button disabled={busy} onClick={find}>Tìm chi phí và phiếu nhập</button>
    </div>
    <h4>Chi phí đem phân bổ</h4>
    <div className="scroll"><table className="grid"><thead><tr><th /><th>Chứng từ</th><th>Ngày</th><th>Đối tượng, diễn giải</th><th className="num">Còn lại</th><th className="num">Phân bổ</th></tr></thead>
      <tbody>{sources.map(s => <tr key={s.journalLineId}>
        <td><input type="checkbox" aria-label={`Chọn chi phí ${s.voucherNumber}`} checked={s.journalLineId in amounts} onChange={e => e.target.checked ? setAmounts(a => ({ ...a, [s.journalLineId]: formatMoney(s.remaining) })) : drop(s.journalLineId)} /></td>
        <td>{s.voucherNumber} · {s.accountCode}</td><td>{formatDate(s.postingDate)}</td><td>{[s.partnerName, s.description].filter(Boolean).join(' · ')}</td><td className="num">{formatMoney(s.remaining)}</td>
        <td>{s.journalLineId in amounts && <MoneyInput aria-label={`Số phân bổ ${s.voucherNumber}`} value={amounts[s.journalLineId]} onChange={e => setAmounts(a => ({ ...a, [s.journalLineId]: e.target.value }))} />}</td></tr>)}
        {chosen.filter(k => !sources.some(s => s.journalLineId === k)).map(k => <tr key={k}><td><input type="checkbox" checked aria-label="Bỏ khoản đã chọn" onChange={() => drop(k)} /></td><td colSpan={4}>{names[k] ?? 'Khoản đã chọn trong nháp'} <span className="muted">(ngoài danh sách đang tìm)</span></td>
          <td><MoneyInput aria-label="Số phân bổ khoản đã chọn" value={amounts[k]} onChange={e => setAmounts(a => ({ ...a, [k]: e.target.value }))} /></td></tr>)}
        {!sources.length && !chosen.length && <tr><td colSpan={6} className="muted">Chọn tài khoản rồi bấm Tìm.</td></tr>}</tbody></table></div>
    <h4>Dòng phiếu nhập nhận chi phí</h4>
    <div className="scroll"><table className="grid"><thead><tr><th /><th>Phiếu nhập</th><th>Ngày</th><th>Nhà cung cấp</th><th>Mặt hàng</th><th>Kho</th><th className="num">Số lượng</th><th className="num">Giá trị</th></tr></thead>
      <tbody>{receipts.map(r => { const k = receiptKey(r); return <tr key={k}><td><input type="checkbox" aria-label={`Chọn ${r.number} dòng ${r.stockLineNo}`} checked={picked.includes(k)} onChange={() => toggle(k)} /></td><td>{r.number}</td><td>{formatDate(r.postingDate)}</td><td>{r.partnerName}</td>
        <td>{r.itemCode} – {r.itemName}</td><td>{r.warehouseCode}</td><td className="num">{formatMoney(r.quantity)} {r.unit}</td><td className="num">{formatMoney(r.value)}</td></tr> })}
        {picked.filter(k => !receipts.some(r => receiptKey(r) === k)).map(k => <tr key={k}><td><input type="checkbox" checked aria-label="Bỏ dòng đã chọn" onChange={() => toggle(k)} /></td><td colSpan={7}>{names[k] ?? 'Dòng đã chọn trong nháp'} <span className="muted">(ngoài danh sách đang tìm)</span></td></tr>)}
        {!receipts.length && !picked.length && <tr><td colSpan={8} className="muted">Bấm Tìm để hiện phiếu nhập mua đã ghi sổ trong khoảng ngày.</td></tr>}</tbody></table></div>
  </Modal>
}
