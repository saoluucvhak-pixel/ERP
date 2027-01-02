import { ExportButton } from './common'
import { useCallback, useState } from 'react'
import { get, post, put, session } from './api'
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
import { useServerList, type ListPage } from './serverlist'
import { useFresh } from './fresh'
import { loadEveryPage, readVersion } from './versionedPages'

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
  const fetchPage = useCallback(({ search, ...rest }: Record<string, string>, skip: number, take: number) =>
    get<ListPage<Doc>>(`/landed-costs/page?${new URLSearchParams({ ...rest, text: search ?? '', skip: String(skip), take: String(take) })}`), [])
  const lf = useServerList<Doc>({ id: 'landed-costs', allDates: true, fetchPage })
  const load = lf.reload
  const scope = [lf.where.from && 'Từ ' + formatDate(lf.where.from), lf.where.to && 'Đến ' + formatDate(lf.where.to),
    STATUS_VI[lf.where.status as Doc['status']], lf.where.search && 'Tìm ' + lf.where.search].filter(Boolean).join(' · ')
  const exportRows = (rows: Doc[]) => rows.map(d => [d.number, d.postingDate, d.description, BASIS_VI[d.basis], STATUS_VI[d.status], d.total,
    d.status === 'Draft' || d.status === 'Cancelled' ? null : d.inventoryPart])
  const [editing, setEditing] = useState<Doc | 'new' | null>(null)
  const [viewing, setViewing] = useState<{ doc: Doc; preview: Preview } | null>(null)
  const [info, setInfo] = useState<Done | null>(null)
  const { busy, error, run } = useAction()
  const canEdit = usePermission('invoice.document'), canPost = usePermission('voucher.post'), canReverse = usePermission('voucher.reverse')
  const act = (fn: () => Promise<Done | null>) => run(async () => { const d = await fn(); if (d) { setInfo(d); setViewing(null); await load() } })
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
    <ErrorBox error={error ?? lf.error} />{info && <DoneMsg done={info} />}
    <ExportButton showCurrency fileName="Bang_chi_phi_mua" sheet="Chi phí mua" title="Bảng theo dõi chi phí mua hàng" subtitle={scope || 'Tất cả bảng đã lưu'}
      columns={[{ header: 'Số' }, { header: 'Ngày' }, { header: 'Diễn giải' }, { header: 'Cách chia' }, { header: 'Trạng thái' }, { header: 'Tổng tiền', numeric: true }, { header: 'Vào tồn', numeric: true }]}
      rows={exportRows(lf.list)} count={lf.total} disabled={busy || !lf.ready || lf.busy || lf.f.q.trim() !== (lf.where.search ?? '')}
      load={async () => {
        const rows = await loadEveryPage((skip, take) => fetchPage(lf.where, skip, take), d => d.id, { expected: lf.total, size: 500 })
        if (lf.list.some((d, i) => rows[i]?.id !== d.id || rows[i]?.rowVersion !== d.rowVersion))
          throw new Error('Bảng phân bổ trên màn hình đã thay đổi. Hãy tải lại trước khi xuất hoặc in.')
        return { rows: exportRows(rows) }
      }} />
    <SmartFilter label="Bảng phân bổ chi phí mua" dateLabel="ngày ghi sổ" allDates {...lf.bar} placeholder="Tìm số, diễn giải; ví dụ >50tr" selects={[{ key: 'status', label: 'Trạng thái', options: Object.entries(STATUS_VI).map(([value, label]) => ({ value, label })) }]} />
    <div className="scroll"><table className="grid"><thead><tr><th>Số</th><th>Ngày</th><th>Diễn giải</th><th>Cách chia</th><th className="num">Chi phí</th><th className="num">Vào tồn kho</th><th>Trạng thái</th><th /></tr></thead>
      <tbody>{lf.list.map(d => <tr key={d.id}><td>{d.number}</td><td>{formatDate(d.postingDate)}</td><td>{d.description}</td><td>{BASIS_VI[d.basis]}</td><td className="num">{formatMoney(d.total)}</td>
        <td className="num">{d.status === 'Draft' || d.status === 'Cancelled' ? '' : formatMoney(d.inventoryPart)}</td><td>{STATUS_VI[d.status]}</td>
        <td>{d.status === 'Draft' && <><button disabled={busy} onClick={() => run(async () => { setViewing({ doc: d, preview: await get<Preview>(`/landed-costs/${d.id}/preview`) }) })}>Xem bảng chia</button>
          {canEdit && <><button disabled={busy} onClick={() => setEditing(d)}>Sửa</button><button disabled={busy} onClick={() => cancel(d)}>Hủy nháp</button></>}</>}
          {d.status === 'Posted' && canReverse && <button disabled={busy} onClick={() => reverse(d)}>Đảo</button>}</td></tr>)}
        {lf.loaded && lf.list.length === 0 && <tr><td colSpan={8} className="muted">Không có bảng phân bổ phù hợp.</td></tr>}</tbody></table></div>
    {lf.hasMore && <button disabled={lf.busy} onClick={lf.more}>Tải thêm ({lf.list.length}/{lf.total})</button>}
    {editing && <Editor doc={editing === 'new' ? null : editing} onDone={text => { setEditing(null); if (text) { setInfo({ text }); load() } }} />}
    {viewing && <Modal title={`Bảng chia chi phí ${viewing.doc.number}`} busy={busy} onClose={() => setViewing(null)}
      footer={<><button onClick={() => setViewing(null)}>Đóng</button>{canPost && <button className="primary" disabled={busy} onClick={confirm}>Ghi sổ</button>}</>}>
      <ErrorBox error={error} />
      <ExportButton showCurrency fileName={'Cuoc_' + viewing.doc.number} sheet="Phân bổ chi phí mua" title="Bảng phân bổ chi phí mua hàng"
        subtitle={viewing.doc.number + ' · ' + viewing.doc.postingDate + ' · ' + (viewing.doc.basis === 'Value' ? 'Theo giá trị' : 'Theo số lượng') + ' · Xem trước'}
        columns={[{ header: 'Phiếu nhập' }, { header: 'Dòng' }, { header: 'Kho' }, { header: 'Mã hàng' }, { header: 'ĐVT' }, { header: 'Số lượng', numeric: true }, { header: 'Trị giá', numeric: true }, { header: 'Phân bổ', numeric: true }, { header: 'Lượng tồn', numeric: true }, { header: 'Vào tồn', numeric: true }]}
        rows={viewing.preview.targets.map(t => [t.number, String(t.stockLineNo), t.warehouseCode, t.itemCode, t.unit, t.quantity, t.value, t.amount, t.quantityInStock, t.inventoryPart])}
        totals={[['Cộng', '', '', '', '', null, null, viewing.preview.total, null, viewing.preview.inventoryTotal]]}
        sections={[{ name: 'Chi tiết theo kho', columns: [{ header: 'Phiếu nhập' }, { header: 'Dòng' }, { header: 'Mã hàng' }, { header: 'Kho nhận' }, { header: 'Số tiền', numeric: true }],
          rows: viewing.preview.targets.flatMap(t => t.stock.map(x => [t.number, String(t.stockLineNo), t.itemCode, x.warehouseCode, x.amount])), totals: [['Cộng', '', '', '', viewing.preview.inventoryTotal]] },
        { name: 'Hàng đã xuất', columns: [{ header: 'Phiếu nhập' }, { header: 'Dòng' }, { header: 'Mã hàng' }, { header: 'Tài khoản' }, { header: 'Diễn giải' }, { header: 'Số tiền', numeric: true }],
          rows: viewing.preview.targets.flatMap(t => t.issued.map(i => [t.number, String(t.stockLineNo), t.itemCode, i.accountCode, i.note, i.amount])), totals: [['Cộng', '', '', '', '', viewing.preview.issuedTotal]] }]} />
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
  const { value: options, load: loadOptions } = useFresh<{ sources: Source[]; receipts: Receipt[]; version: string; more: boolean }>(JSON.stringify([session.companyId, session.userId, range, head.postingDate]))
  const sources = options?.sources ?? [], receipts = options?.receipts ?? []
  // Khóa và số tiền đã chọn giữ riêng khỏi danh sách đang hiện: đổi khoảng ngày để tìm thêm không làm mất lựa chọn.
  const [amounts, setAmounts] = useState<Record<string, string>>(() => Object.fromEntries((doc?.sources ?? []).map(s => [s.journalLineId, formatMoney(s.amount)])))
  const [dates, setDates] = useState<Record<string, string>>({})
  const [names, setNames] = useState<Record<string, string>>({})
  const [picked, setPicked] = useState<string[]>(() => (doc?.targets ?? []).map(receiptKey))
  const [dirty] = useDraftGuard([head, amounts, picked])
  const find = (append = false) => run(async () => {
    const q = `from=${range.from}&to=${range.to}`
    const page = await loadOptions(async () => {
      const version = append && options ? options.version : await readVersion()
      const oldS = append ? sources : [], oldR = append ? receipts : []
      const [s, r] = await Promise.all([
        range.accountId ? get<Source[]>(`/landed-costs/sources?accountId=${range.accountId}&${q}&asOf=${head.postingDate}&skip=${oldS.length}`) : Promise.resolve([]),
        get<Receipt[]>(`/landed-costs/receipts?${q}&asOf=${head.postingDate}&skip=${oldR.length}`),
      ])
      if (!version || version !== await readVersion()) throw new Error('Nguồn chi phí hoặc phiếu nhập có thể đã đổi. Hãy tìm lại.')
      return { version, sources: [...oldS, ...s], receipts: [...oldR, ...r], more: s.length === 500 || r.length === 500 }
    })
    if (!page) return
    const { sources: s, receipts: r } = page
    setDates(d => ({ ...d, ...Object.fromEntries(s.map(x => [x.journalLineId, x.postingDate])),
      ...Object.fromEntries(r.map(x => [receiptKey(x), x.postingDate])) }))
    setNames(n => ({ ...n, ...Object.fromEntries(s.map(x => [x.journalLineId, `${x.voucherNumber} · ${x.accountCode}`])), ...Object.fromEntries(r.map(x => [receiptKey(x), `${x.number} · ${x.itemCode}`])) }))
  })
  const chosen = Object.keys(amounts)
  const late = [...chosen, ...picked].filter(k => dates[k] > head.postingDate)
  const values = chosen.map(k => parseMoney(amounts[k]))
  const total = values.some(v => v == null) ? null : addMoney(values as string[])
  const drop = (key: string) => setAmounts(a => Object.fromEntries(Object.entries(a).filter(([k]) => k !== key)))
  const toggle = (key: string) => setPicked(p => p.includes(key) ? p.filter(k => k !== key) : [...p, key])
  const save = () => run(async () => {
    if (late.length) throw new Error('Ngày hạch toán phải từ ngày chứng từ đã chọn trở đi.')
    if (total == null) throw new Error('Có số tiền phân bổ không hợp lệ hoặc có hai cách hiểu. Sửa ô đó rồi lưu.')
    const body = { ...head, sources: chosen.map((k, i) => ({ journalLineId: k, amount: values[i] })), targets: picked.map(k => ({ stockDocumentId: k.split('#')[0], stockLineNo: Number(k.split('#')[1]) })) }
    const saved = doc ? await put<Doc>(`/landed-costs/${doc.id}?rowVersion=${doc.rowVersion}`, body) : await post<Doc>('/landed-costs', body)
    onDone(`Đã lưu bảng phân bổ ${saved.number} (Nháp). Bấm "Xem bảng chia" để kiểm tra rồi ghi sổ.`)
  })
  return <Modal title={doc ? `Sửa bảng phân bổ ${doc.number}` : 'Lập bảng phân bổ chi phí mua'} busy={busy} dirty={dirty} onClose={() => onDone()}
    footer={<><span className="muted">Đã chọn {chosen.length} khoản chi phí, tổng {total == null ? 'chưa đọc được' : formatMoney(total)}; {picked.length} dòng phiếu nhập.</span><ModalClose disabled={busy} /><button className="primary" disabled={busy || !head.postingDate || late.length > 0 || !chosen.length || !picked.length} onClick={save}>Lưu nháp</button></>}>
    <ErrorBox error={error} />
    <div className="form-row">
      {late.length > 0 && <p role="alert">Sau ngày hạch toán: {late.map(k => names[k] + ' (' + formatDate(dates[k]) + ')').join(', ')}. Hãy đổi ngày hoặc bỏ chọn.</p>}
      <label>Ngày hạch toán<input type="date" value={head.postingDate} onChange={e => { setHead(h => ({ ...h, postingDate: e.target.value })) }} /></label>
      <label>Cách chia<select value={head.basis} onChange={e => setHead(h => ({ ...h, basis: e.target.value as Doc['basis'] }))}><option value="Value">Theo giá trị hàng</option><option value="Quantity">Theo số lượng (cùng đơn vị tính)</option></select></label>
      <label style={{ flex: 1, minWidth: 220 }}>Diễn giải<input value={head.description} onChange={e => setHead(h => ({ ...h, description: e.target.value }))} /></label>
    </div>
    <div className="form-row">
      <label>Tài khoản đang giữ chi phí<AccountSelect accounts={postable} value={range.accountId} onChange={id => setRange(r => ({ ...r, accountId: id }))} ariaLabel="Tài khoản đang giữ chi phí" /></label>
      <label>Từ ngày<input type="date" value={range.from} onChange={e => setRange(r => ({ ...r, from: e.target.value }))} /></label>
      <label>Đến ngày<input type="date" value={range.to} onChange={e => setRange(r => ({ ...r, to: e.target.value }))} /></label>
      <button disabled={busy} onClick={() => find()}>Tìm chi phí và phiếu nhập</button>
      {options?.more && <button disabled={busy} onClick={() => find(true)}>Tải thêm nguồn và phiếu nhập</button>}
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
