import { useState } from 'react'
import { post } from './api'
import { ErrorBox } from './common'
import { useAction } from './hooks'
import { formatDate, formatMoney, today } from './money'
import { BASIS_VI, accountCodes, type Basis } from './contractprofitcalc'

interface ProfitRow { contractId: string | null; code: string; name: string; partnerCode: string; revenue: string; cost: string; gross: string; directCost?: string; overhead: string; net: string; marginPercent: string | null; quantity: string; unit: string | null; uncostedLines: number; noStockLines: number }
interface TypedOrder { orderId: string; number: string; orderDate: string; partnerCode: string; contractNo: string }
interface Report { from: string; to: string; basis: Basis; overheadTotal: string; overheadAllocated: string; overheadPending: string; pendingReason: string | null; rows: ProfitRow[]; unlinked: ProfitRow; typedOnly: TypedOrder[] }


/** Lãi lỗ theo hợp đồng bán: báo cáo quản trị, không sinh bút toán. Chi phí chung chia theo tiêu thức người dùng chọn; mẫu số bằng 0 thì để chờ. */
export function ContractProfit() {
  const first = today().slice(0, 8) + '01'
  const [v, setV] = useState({ from: first, to: today(), accounts: '', basis: 'NetRevenue' as Basis })
  const [weights, setWeights] = useState<Record<string, string>>({})
  const [report, setReport] = useState<Report | null>(null)
  const { busy, error, run } = useAction()
  const go = () => run(async () => setReport(await post<Report>('/contracts/reports/profit', {
    from: v.from, to: v.to, overheadAccounts: accountCodes(v.accounts), basis: v.basis,
    manualWeights: v.basis === 'Manual' ? Object.fromEntries(Object.entries(weights).filter(([, w]) => w.trim()).map(([k, w]) => [k, w.trim()])) : null })))
  const row = (r: ProfitRow, manual: boolean) => <tr key={r.contractId ?? 'none'}><td>{r.code || '—'}</td><td>{r.name}{r.uncostedLines > 0 ? ` (${r.uncostedLines} dòng chờ tính giá)` : ''}{r.noStockLines > 0 ? ` (${r.noStockLines} dòng không qua kho, giá vốn 0)` : ''}</td><td>{r.partnerCode}</td>
    <td className="num">{formatMoney(r.revenue)}</td><td className="num">{formatMoney(r.cost)}</td><td className="num">{formatMoney(r.gross)}</td><td className="num">{formatMoney(r.directCost ?? '0')}</td><td className="num">{formatMoney(r.overhead)}</td><td className="num">{formatMoney(r.net)}</td><td className="num">{r.marginPercent ? `${formatMoney(r.marginPercent)}%` : ''}</td>
    {manual && <td>{r.contractId && <input aria-label={`Trọng số ${r.code}`} value={weights[r.contractId] ?? ''} onChange={e => setWeights({ ...weights, [r.contractId!]: e.target.value })} style={{ width: 90 }} />}</td>}</tr>
  const manual = v.basis === 'Manual'
  return (
    <section aria-label="Lãi lỗ theo hợp đồng">
      <h3>Lãi lỗ theo hợp đồng</h3>
      <p className="muted">Báo cáo quản trị, không sinh bút toán. Doanh thu, giá vốn lấy từ hóa đơn bán đã ghi sổ có đơn gắn hợp đồng. Chi phí trực tiếp lấy từ dòng chứng từ, dòng hóa đơn mua dịch vụ đã ghi sổ có gắn hợp đồng bán, không chia vào chi phí chung.</p>
      <div className="toolbar">
        <label>Từ ngày<input type="date" value={v.from} onChange={e => setV({ ...v, from: e.target.value })} /></label>
        <label>Đến ngày<input type="date" value={v.to} onChange={e => setV({ ...v, to: e.target.value })} /></label>
        <label>TK chi phí chung<input aria-label="Tài khoản chi phí chung" placeholder="mã TK, cách nhau dấu phẩy" value={v.accounts} onChange={e => setV({ ...v, accounts: e.target.value })} /></label>
        <label>Tiêu thức chia<select aria-label="Tiêu thức chia chi phí chung" value={v.basis} onChange={e => setV({ ...v, basis: e.target.value as Basis })}>{(Object.keys(BASIS_VI) as Basis[]).map(b => <option key={b} value={b}>{BASIS_VI[b]}</option>)}</select></label>
        <button className="primary" disabled={busy} onClick={go}>Xem</button>
      </div>
      <ErrorBox error={error} />
      {report && <>
        {report.overheadTotal !== '0' && <p>Chi phí chung {formatMoney(report.overheadTotal)}, đã chia {formatMoney(report.overheadAllocated)}{report.overheadPending !== '0' ? `, còn chờ ${formatMoney(report.overheadPending)}` : ''}.{report.pendingReason ? ` ${report.pendingReason}` : ''}</p>}
        <div className="scroll"><table className="grid"><thead><tr><th>Hợp đồng</th><th>Tên</th><th>Khách hàng</th><th className="num">Doanh thu</th><th className="num">Giá vốn</th><th className="num">Lãi gộp</th><th className="num" title="Chi phí ghi trên dòng chứng từ hoặc dòng hóa đơn mua dịch vụ có gắn hợp đồng bán">Chi phí trực tiếp</th><th className="num">Chi phí chung</th><th className="num">Lãi lỗ</th><th className="num">Biên</th>{manual && <th>Trọng số</th>}</tr></thead>
          <tbody>{report.rows.map(r => row(r, manual))}{report.unlinked.revenue !== '0' || report.unlinked.cost !== '0' ? row(report.unlinked, manual) : null}
            {report.rows.length === 0 && <tr><td colSpan={manual ? 11 : 10} className="muted">Không có hóa đơn bán hay chi phí trực tiếp gắn hợp đồng trong khoảng ngày này.</td></tr>}</tbody></table></div>
        {report.typedOnly.length > 0 && <><h4>Đơn chỉ có số hợp đồng gõ tay, chờ gán hợp đồng</h4>
          <ul>{report.typedOnly.map(o => <li key={o.orderId}>{o.number} ngày {formatDate(o.orderDate)}, {o.partnerCode}: số hợp đồng ghi "{o.contractNo}"</li>)}</ul></>}
      </>}
    </section>
  )
}
