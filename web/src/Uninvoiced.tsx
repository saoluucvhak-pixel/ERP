import { useState } from 'react'
import { get } from './api'
import { ErrorBox, ExportButton } from './common'
import { navStore } from './nav'
import { useAction } from './hooks'
import { useFresh } from './fresh'
import { addMoney, formatDate, formatMoney, today } from './money'

export interface UninvoicedRow { stockDocumentId: string; stockDocumentNumber: string; postingDate: string; lineNo: number; itemCode: string; itemName: string; unit: string; quantity: string; invoicedQuantity: string
  partnerId: string | null; remainingQuantity: string; remainingValue: string | null; draftQuantity: string; availableNow: string; historyIncomplete: boolean }

/**
 * Hàng chưa có hóa đơn tại một ngày. "Chưa có hóa đơn" là số lịch sử của ngày đó (hóa đơn nháp hay hóa đơn ghi sau không làm giảm);
 * "Còn lập được hôm nay" là lượng khả dụng hiện tại. Hai số khác nhau là bình thường.
 */
export function Uninvoiced({ kind, partners }: { kind: 'Purchase' | 'Sales'; partners: { id: string; code: string; name: string }[] }) {
  const [asOf, setAsOf] = useState(today)
  const { value: rows, ready, load } = useFresh<UninvoicedRow[]>(`${kind}|${asOf}`)
  const { busy, error, run } = useAction()
  const partner = (id: string | null) => { const p = partners.find(x => x.id === id); return p ? `${p.code} – ${p.name}` : '' }
  const buying = kind === 'Purchase', doc = buying ? 'Phiếu nhập' : 'Phiếu xuất'
  const known = (rows ?? []).filter(r => r.remainingValue !== null)
  return (
    <details className="panel" onToggle={e => { if (e.currentTarget.open && !rows && !busy) void run(() => load(() => get<UninvoicedRow[]>(`/reports/uninvoiced?kind=${kind}&asOf=${asOf}`))) }}>
      <summary><strong>{kind === 'Purchase' ? 'Hàng về chưa có hóa đơn' : 'Hàng đã giao chưa có hóa đơn'} tại một ngày</strong></summary>
      <div className="toolbar">
        <label>Tại ngày <input type="date" value={asOf} max={today()} onChange={e => setAsOf(e.target.value)} /></label>
        <button disabled={busy || !asOf} onClick={() => run(() => load(() => get<UninvoicedRow[]>(`/reports/uninvoiced?kind=${kind}&asOf=${asOf}`)))}>Xem</button>
        <ExportButton disabled={!ready || !rows?.length} fileName={`Chua_co_hoa_don_${asOf}`} sheet="Chưa có hóa đơn" title={kind === 'Purchase' ? 'Hàng về chưa có hóa đơn' : 'Hàng đã giao chưa có hóa đơn'} subtitle={`Tại ngày ${formatDate(asOf)}`}
          columns={[{ header: 'Ngày' }, { header: doc, width: 18 }, { header: 'Đối tượng', width: 32 }, { header: 'Mặt hàng', width: 32 }, { header: 'ĐVT' }, { header: 'Lượng trên phiếu', numeric: true }, { header: 'Đã có hóa đơn', numeric: true }, { header: 'Chưa có hóa đơn', numeric: true }, ...(buying ? [{ header: 'Giá trị theo giá phiếu', numeric: true }] : []), { header: 'Còn lập được hôm nay', numeric: true }, { header: 'Ghi chú', width: 30 }]}
          rows={(rows ?? []).map(r => [r.postingDate, r.stockDocumentNumber, partner(r.partnerId), `${r.itemCode} – ${r.itemName}`, r.unit, r.quantity, r.invoicedQuantity, r.remainingQuantity, ...(buying ? [r.remainingValue ?? ''] : []), r.availableNow, note(r)])} />
      </div>
      <ErrorBox error={error} />
      {rows && (rows.length === 0 ? <p className="muted">Không còn dòng nào chưa có hóa đơn tại {formatDate(asOf)}.</p> : <div className="scroll"><table className="grid">
        <thead><tr><th>Ngày</th><th>{doc}</th><th>Đối tượng</th><th>Mặt hàng</th><th className="num">Trên phiếu</th><th className="num">Đã có hóa đơn</th><th className="num">Chưa có hóa đơn</th>{buying && <th className="num">Giá trị theo giá phiếu</th>}<th className="num">Còn lập được hôm nay</th></tr></thead>
        <tbody>{rows.map(r => <tr key={`${r.stockDocumentId}:${r.lineNo}`}><td>{formatDate(r.postingDate)}</td>
          <td><button className="link" onClick={() => navStore.go?.('stock', undefined, { stockTab: 'docs', open: { type: 'stockDocument', id: r.stockDocumentId } })}>{r.stockDocumentNumber}</button></td>
          <td>{partner(r.partnerId)}</td><td>{r.itemCode} – {r.itemName}{note(r) && <div className="muted">{note(r)}</div>}</td>
          <td className="num">{formatMoney(r.quantity)} {r.unit}</td><td className="num">{formatMoney(r.invoicedQuantity)}</td><td className="num"><b>{formatMoney(r.remainingQuantity)}</b></td>
          {buying && <td className="num">{r.remainingValue === null ? 'chưa có giá' : formatMoney(r.remainingValue)}</td>}<td className="num">{formatMoney(r.availableNow)}</td></tr>)}</tbody>
        {buying && <tfoot><tr><td colSpan={7}>Cộng giá trị{known.length < rows.length ? ` (chưa gồm ${rows.length - known.length} dòng chưa có giá)` : ''}</td><td className="num">{formatMoney(addMoney(known.map(r => r.remainingValue!)))}</td><td /></tr></tfoot>}</table></div>)}
    </details>
  )
}
const note = (r: UninvoicedRow) => [r.historyIncomplete && 'Hóa đơn cũ thiếu dữ liệu ngày đảo, cần kiểm tra lại số tại ngày này', r.draftQuantity !== '0' && `Hóa đơn nháp đang giữ ${formatMoney(r.draftQuantity)}`].filter(Boolean).join('. ')
