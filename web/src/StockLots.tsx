import { useCallback, useEffect, useState } from 'react'
import { get } from './api'
import { ErrorBox, ExportButton } from './common'
import { useAction } from './hooks'
import { useFresh } from './fresh'
import { formatDate, formatMoney, today } from './money'
import { ItemSelect } from './ItemSelect'
import { catalogError, catalogItems, catalogOf, noLotItems, type LotCatalog } from './lotcatalog'

interface Warehouse { id: string; code: string; name: string }
interface Item { id: string; code: string; name: string; tracksLot?: boolean; tracksSerial?: boolean }
interface LotRow { lotId: string; warehouseCode: string; itemCode: string; itemName: string; unit: string; lotCode: string; isSerial: boolean; manufacturedDate: string | null; expiryDate: string | null
  quantity: string; value: string | null; daysToExpiry: number | null; expired: boolean; nearExpiry: boolean }
interface SerialRow { lotId: string; itemCode: string; itemName: string; serialNumber: string; status: 'InStock' | 'Issued' | 'Returned'; warehouseCode: string | null; lastDate: string; lastDocument: string }
interface HistoryRow { date: string; documentNumber: string; type: 'Receipt' | 'Issue' | 'Transfer'; warehouseCode: string; quantity: string; partnerName: string | null; reversal: boolean }

const SERIAL_VI = { InStock: 'Còn trong kho', Issued: 'Đã xuất, lắp đặt', Returned: 'Đã nhận trả lại' } as const
const TYPE_VI = { Receipt: 'Nhập', Issue: 'Xuất', Transfer: 'Chuyển kho' } as const

/**
 * Tồn theo lô và hạn dùng (kèm lọc sắp hết hạn theo số ngày người xem chọn), danh sách số sê-ri với tình trạng và lịch sử từng số.
 * Lô hết hạn chỉ là cảnh báo: màn này giúp thấy để xử lý, không chặn phiếu nào.
 */
export function StockLots() {
  const [warehouses, setWarehouses] = useState<Warehouse[]>([])
  // ERP 22: danh mục lỗi không thành "chưa có vật tư theo dõi lô"; đang tải, thiếu quyền, lỗi đều hiện đúng tình trạng, có nút tải lại.
  const [catalog, setCatalog] = useState<LotCatalog>({ state: 'loading' })
  const [catalogTick, setCatalogTick] = useState(0)
  useEffect(() => {
    let live = true
    setCatalog({ state: 'loading' })
    get<Warehouse[]>('/warehouses').then(w => { if (live) setWarehouses(w) }, () => { if (live) setWarehouses([]) })
    get<Item[]>('/items').then(r => { if (live) setCatalog(catalogOf(r)) }, e => { if (!live) return; try { setCatalog(catalogError(e)) } catch { /* ngữ cảnh cũ */ } })
    return () => { live = false }
  }, [catalogTick])
  const items: Item[] = catalogItems(catalog)
  const [asOf, setAsOf] = useState(today())
  const [warehouseId, setWarehouseId] = useState('')
  const [itemId, setItemId] = useState('')
  const [nearDays, setNearDays] = useState('30')
  const [onlyNear, setOnlyNear] = useState(false)
  const query = new URLSearchParams({ asOf, nearDays: String(Math.max(0, Number.parseInt(nearDays, 10) || 0)), onlyNearExpiry: String(onlyNear), ...(warehouseId ? { warehouseId } : {}), ...(itemId ? { itemId } : {}) }).toString()
  const { value: rows, ready, load } = useFresh<LotRow[]>(query)
  const { busy, error, run } = useAction()
  const show = useCallback(() => run(() => load(() => get<LotRow[]>(`/stock/lots?${query}`))), [run, load, query])
  useEffect(() => { show() }, [show])
  const list = rows ?? []
  if (noLotItems(catalog, ready && rows ? rows.length : null)) return <section className="panel"><h3>Lô, số sê-ri</h3><p className="muted">Chưa có vật tư nào theo dõi lô hoặc số sê-ri. Bật ở Danh mục, vật tư (trước nghiệp vụ kho đầu tiên của vật tư).</p></section>
  return <>
    {catalog.state === 'loading' && <p className="muted" role="status">Đang tải danh mục vật tư…</p>}
    {catalog.state === 'error' && <p className="msg error" role="alert">{catalog.message} Danh sách chọn vật tư chưa có; tồn theo lô bên dưới vẫn là số của máy chủ. <button type="button" onClick={() => setCatalogTick(t => t + 1)}>Tải lại</button></p>}
    <section className="panel" aria-label="Tồn theo lô">
      <h3>Tồn theo lô và hạn dùng</h3>
      <div className="toolbar">
        <label>Tại ngày <input type="date" value={asOf} onChange={e => setAsOf(e.target.value)} /></label>
        <label>Kho <select value={warehouseId} onChange={e => setWarehouseId(e.target.value)}><option value="">Tất cả</option>{warehouses.map(w => <option key={w.id} value={w.id}>{w.code} – {w.name}</option>)}</select></label>
        <label>Vật tư <ItemSelect ariaLabel="Vật tư theo dõi lô" items={items} value={itemId} onChange={setItemId} /></label>
        <label>Sắp hết hạn trong (ngày) <input inputMode="numeric" size={4} value={nearDays} onChange={e => setNearDays(e.target.value)} /></label>
        <label><input type="checkbox" checked={onlyNear} onChange={e => setOnlyNear(e.target.checked)} /> Chỉ lô đã hoặc sắp hết hạn</label>
        <button disabled={busy} onClick={show}>Xem</button>
        <ExportButton fileName={`Ton_theo_lo_${asOf}`} sheet="Tồn theo lô" title="Tồn kho theo lô, số sê-ri" subtitle={`Tại ngày ${formatDate(asOf)}`} disabled={!ready}
          columns={[{ header: 'Kho' }, { header: 'Mã vật tư' }, { header: 'Tên vật tư', width: 30 }, { header: 'ĐVT' }, { header: 'Lô, số sê-ri' }, { header: 'Ngày sản xuất' }, { header: 'Hạn dùng' }, { header: 'Số lượng', numeric: true }, { header: 'Giá trị', numeric: true }, { header: 'Còn (ngày)', numeric: true }, { header: 'Tình trạng' }]}
          rows={list.map(r => [r.warehouseCode, r.itemCode, r.itemName, r.unit, r.lotCode, r.manufacturedDate, r.expiryDate, r.quantity, r.value, r.daysToExpiry == null ? null : String(r.daysToExpiry), r.expired ? 'Đã hết hạn' : r.nearExpiry ? 'Sắp hết hạn' : ''])} />
      </div>
      <ErrorBox error={error} />
      <div className="scroll"><table className="grid"><thead><tr><th>Kho</th><th>Vật tư</th><th>Lô, số sê-ri</th><th>Ngày sản xuất</th><th>Hạn dùng</th><th className="num">Số lượng</th><th className="num">Giá trị</th><th className="num">Còn (ngày)</th><th>Tình trạng</th></tr></thead>
        <tbody>{list.map(r => <tr key={`${r.lotId}|${r.warehouseCode}`} className={r.expired ? 'warn' : ''}><td>{r.warehouseCode}</td><td title={r.itemName}>{r.itemCode}</td><td>{r.lotCode}</td><td>{formatDate(r.manufacturedDate)}</td><td>{formatDate(r.expiryDate)}</td>
          <td className="num">{formatMoney(r.quantity)} {r.unit}</td><td className="num">{r.value == null ? '' : formatMoney(r.value)}</td><td className="num">{r.daysToExpiry ?? ''}</td>
          <td style={{ color: r.expired ? 'var(--danger)' : undefined }}>{r.expired ? 'Đã hết hạn' : r.nearExpiry ? 'Sắp hết hạn' : ''}</td></tr>)}
          {ready && list.length === 0 && <tr><td colSpan={9} className="muted">Không có lô nào còn tồn theo điều kiện đã chọn.</td></tr>}</tbody></table></div>
      <p className="muted">Giá trị từng lô chỉ có ở vật tư tính giá thực tế đích danh. Lô hết hạn vẫn xuất được, phiếu chỉ hiện cảnh báo.</p>
    </section>
    {items.some(i => i.tracksSerial) && <Serials items={items.filter(i => i.tracksSerial)} />}
  </>
}

function Serials({ items }: { items: Item[] }) {
  const [itemId, setItemId] = useState('')
  const [search, setSearch] = useState('')
  const [rows, setRows] = useState<SerialRow[] | null>(null)
  const [history, setHistory] = useState<{ serial: SerialRow; rows: HistoryRow[] } | null>(null)
  const { busy, error, run } = useAction()
  const show = () => run(async () => setRows(await get<SerialRow[]>(`/stock/serials?${new URLSearchParams({ ...(itemId ? { itemId } : {}), ...(search.trim() ? { search: search.trim() } : {}) })}`)))
  return <section className="panel" aria-label="Số sê-ri">
    <h3>Số sê-ri</h3>
    <div className="toolbar">
      <label>Vật tư <ItemSelect ariaLabel="Vật tư theo dõi số sê-ri" items={items} value={itemId} onChange={setItemId} /></label>
      <label>Số sê-ri <input value={search} onChange={e => setSearch(e.target.value)} onKeyDown={e => { if (e.key === 'Enter') show() }} /></label>
      <button disabled={busy} onClick={show}>Tìm</button>
    </div>
    <ErrorBox error={error} />
    {rows && <div className="scroll"><table className="grid"><thead><tr><th>Vật tư</th><th>Số sê-ri</th><th>Tình trạng</th><th>Kho</th><th>Lần cuối</th><th /></tr></thead>
      <tbody>{rows.map(r => <tr key={r.lotId}><td title={r.itemName}>{r.itemCode}</td><td>{r.serialNumber}</td><td>{SERIAL_VI[r.status]}</td><td>{r.warehouseCode ?? ''}</td><td>{formatDate(r.lastDate)} · {r.lastDocument}</td>
        <td><button disabled={busy} onClick={() => run(async () => setHistory({ serial: r, rows: await get<HistoryRow[]>(`/stock/serials/${r.lotId}/history`) }))}>Lịch sử</button></td></tr>)}
        {rows.length === 0 && <tr><td colSpan={6} className="muted">Không tìm thấy số sê-ri nào.</td></tr>}</tbody></table></div>}
    {history && <div className="panel" aria-label="Lịch sử số sê-ri">
      <div className="toolbar"><strong>Lịch sử {history.serial.itemCode} · {history.serial.serialNumber}</strong><button onClick={() => setHistory(null)}>Đóng</button></div>
      <div className="scroll"><table className="grid"><thead><tr><th>Ngày</th><th>Phiếu</th><th>Loại</th><th>Kho</th><th className="num">Số lượng</th><th>Đối tượng</th></tr></thead>
        <tbody>{history.rows.map((h, i) => <tr key={i}><td>{formatDate(h.date)}</td><td>{h.documentNumber}{h.reversal ? ' (đảo)' : ''}</td><td>{TYPE_VI[h.type]}</td><td>{h.warehouseCode}</td><td className="num">{formatMoney(h.quantity)}</td><td>{h.partnerName ?? ''}</td></tr>)}</tbody></table></div>
    </div>}
  </section>
}
