import { useState } from 'react'
import { post } from './api'
import { ErrorBox } from './common'
import { ResultGate, isSuperseded } from './fresh'
import { useAction } from './hooks'
import { addMoney, formatDate, formatMoney, subMoney, today } from './money'
import { BASIS_VI, changedSince, profitQuery, type Basis, type ProfitQuery } from './contractprofitcalc'

interface ProfitRow { contractId: string | null; code: string; name: string; partnerCode: string; revenue: string; cost: string; gross: string; directCost?: string; overhead: string; net: string; marginPercent: string | null; quantity: string; unit: string | null; uncostedLines: number; noStockLines: number }
interface TypedOrder { orderId: string; number: string; orderDate: string; partnerCode: string; contractNo: string }
interface Report { from: string; to: string; basis: Basis; overheadTotal: string; overheadAllocated: string; overheadPending: string; pendingReason: string | null; rows: ProfitRow[]; unlinked: ProfitRow; typedOnly: TypedOrder[] }

const sum = (rows: ProfitRow[], f: (r: ProfitRow) => string) => addMoney(rows.map(f))
const scopeText = (q: ProfitQuery) => `${formatDate(q.from)} – ${formatDate(q.to)}, ${q.overheadAccounts.length ? `TK chi phí chung ${q.overheadAccounts.join(', ')}` : 'không chia chi phí chung'}, chia theo ${BASIS_VI[q.basis].toLowerCase()}`

/** Lãi lỗ theo hợp đồng bán: báo cáo quản trị, không sinh bút toán. Chi phí chung chia theo tiêu thức người dùng chọn; mẫu số bằng 0 thì để chờ. */
export function ContractProfit() {
  const first = today().slice(0, 8) + '01'
  const [v, setV] = useState({ from: first, to: today(), accounts: '', basis: 'NetRevenue' as Basis })
  const [weights, setWeights] = useState<Record<string, string>>({})
  // Kết quả luôn đi kèm bộ lọc đã tính ra nó. Bấm nhiều lần hay lần trước về chậm: chỉ nhận lần gọi sau cùng (ResultGate).
  const [shown, setShown] = useState<{ query: ProfitQuery; report: Report } | null>(null)
  const [gate] = useState(() => new ResultGate('profit'))
  const { busy, error, run } = useAction()
  const query = profitQuery(v, weights)
  const changed = shown ? changedSince(shown.query, query) : []
  const stale = changed.length > 0
  const go = () => run(async () => {
    const q = query
    try { setShown({ query: q, report: await gate.load(() => post<Report>('/contracts/reports/profit', q)) }) }
    catch (e) { if (!isSuperseded(e)) throw e }
  })
  const report = shown?.report
  const manual = v.basis === 'Manual'
  // Bộ lọc đã đổi: giữ danh sách hợp đồng (để nhập trọng số) nhưng không hiện số của lần tính cũ.
  const money = (x: string) => stale ? '' : formatMoney(x)
  const row = (r: ProfitRow) => <tr key={r.contractId ?? 'none'}><td>{r.code || '—'}</td><td>{r.name}{!stale && r.uncostedLines > 0 ? ` (${r.uncostedLines} dòng chờ tính giá)` : ''}{!stale && r.noStockLines > 0 ? ` (${r.noStockLines} dòng không qua kho, giá vốn 0)` : ''}</td><td>{r.partnerCode}</td>
    <td className="num">{money(r.revenue)}</td><td className="num">{money(r.cost)}</td><td className="num">{money(r.gross)}</td><td className="num">{money(r.directCost ?? '0')}</td><td className="num">{money(r.overhead)}</td><td className="num">{money(r.net)}</td><td className="num">{!stale && r.marginPercent ? `${formatMoney(r.marginPercent)}%` : ''}</td>
    {manual && <td>{r.contractId && <input aria-label={`Trọng số ${r.code}`} value={weights[r.contractId] ?? ''} onChange={e => setWeights({ ...weights, [r.contractId!]: e.target.value })} style={{ width: 90 }} />}</td>}</tr>
  const hasUnlinked = report && (report.unlinked.revenue !== '0' || report.unlinked.cost !== '0')
  // Đối chiếu trong kết quả: chi phí chung trên các dòng phải bằng số máy chủ báo đã chia; phần chưa chia và dòng chưa gắn hợp đồng tách riêng.
  const allocatedOnRows = report ? sum(report.rows, r => r.overhead) : '0'
  const allocationGap = report ? subMoney(report.overheadAllocated, allocatedOnRows) : '0'
  const cols = manual ? 11 : 10
  const tail = <td colSpan={cols - 9} />
  return (
    <section aria-label="Lãi lỗ theo hợp đồng">
      <h3>Lãi lỗ theo hợp đồng</h3>
      <p className="muted">Báo cáo quản trị, không sinh bút toán. Doanh thu, giá vốn lấy từ hóa đơn bán đã ghi sổ có đơn gắn hợp đồng. Chi phí trực tiếp lấy từ dòng chứng từ, dòng hóa đơn mua dịch vụ đã ghi sổ có gắn hợp đồng bán, không chia vào chi phí chung.</p>
      <div className="toolbar">
        <label>Từ ngày<input type="date" value={v.from} onChange={e => setV({ ...v, from: e.target.value })} /></label>
        <label>Đến ngày<input type="date" value={v.to} onChange={e => setV({ ...v, to: e.target.value })} /></label>
        <label>TK chi phí chung<input aria-label="Tài khoản chi phí chung" placeholder="mã TK, cách nhau dấu phẩy" value={v.accounts} onChange={e => setV({ ...v, accounts: e.target.value })} /></label>
        <label>Tiêu thức chia<select aria-label="Tiêu thức chia chi phí chung" value={v.basis} onChange={e => setV({ ...v, basis: e.target.value as Basis })}>{(Object.keys(BASIS_VI) as Basis[]).map(b => <option key={b} value={b}>{BASIS_VI[b]}</option>)}</select></label>
        <button className="primary" disabled={busy} onClick={go}>{stale ? 'Tính lại' : 'Xem'}</button>
      </div>
      <ErrorBox error={error} />
      {shown && report && <>
        <p className={stale ? 'msg error' : 'muted'} role="status">{stale
          ? `Số đang ẩn là của lần tính ${scopeText(shown.query)}. Đã đổi ${changed.join(', ')}: bấm "Tính lại" để có số theo bộ lọc mới.${manual ? ' Danh sách hợp đồng giữ lại để nhập trọng số.' : ''}`
          : `Kết quả cho ${scopeText(shown.query)}.`}</p>
        {!stale && report.overheadTotal !== '0' && <p>Chi phí chung {formatMoney(report.overheadTotal)}, đã chia {formatMoney(report.overheadAllocated)}{report.overheadPending !== '0' ? `, còn chờ ${formatMoney(report.overheadPending)}` : ''}.{report.pendingReason ? ` ${report.pendingReason}` : ''}</p>}
        {!stale && allocationGap !== '0' && <div className="msg error">Chi phí chung trên các dòng ({formatMoney(allocatedOnRows)}) khác số đã chia ({formatMoney(report.overheadAllocated)}), lệch {formatMoney(allocationGap)}.</div>}
        <div className="scroll"><table className="grid" aria-label="Kết quả lãi lỗ theo hợp đồng"><thead><tr><th>Hợp đồng</th><th>Tên</th><th>Khách hàng</th><th className="num">Doanh thu</th><th className="num">Giá vốn</th><th className="num">Lãi gộp</th><th className="num" title="Chi phí ghi trên dòng chứng từ hoặc dòng hóa đơn mua dịch vụ có gắn hợp đồng bán">Chi phí trực tiếp</th><th className="num">Chi phí chung</th><th className="num">Lãi lỗ</th><th className="num">Biên</th>{manual && <th>Trọng số</th>}</tr></thead>
          <tbody>{report.rows.map(row)}
            {report.rows.length === 0 && <tr><td colSpan={cols} className="muted">Không có hóa đơn bán hay chi phí trực tiếp gắn hợp đồng trong khoảng ngày này.</td></tr>}</tbody>
          {!stale && <tfoot>
            <tr data-total="contracts"><td colSpan={3}>Cộng các hợp đồng</td><td className="num">{formatMoney(sum(report.rows, r => r.revenue))}</td><td className="num">{formatMoney(sum(report.rows, r => r.cost))}</td><td className="num">{formatMoney(sum(report.rows, r => r.gross))}</td>
              <td className="num">{formatMoney(sum(report.rows, r => r.directCost ?? '0'))}</td><td className="num">{formatMoney(allocatedOnRows)}</td><td className="num">{formatMoney(sum(report.rows, r => r.net))}</td>{tail}</tr>
            {hasUnlinked && <tr data-total="unlinked"><td colSpan={3}>Chưa gắn hợp đồng (không chia chi phí chung)</td><td className="num">{formatMoney(report.unlinked.revenue)}</td><td className="num">{formatMoney(report.unlinked.cost)}</td><td className="num">{formatMoney(report.unlinked.gross)}</td>
              <td className="num">{formatMoney(report.unlinked.directCost ?? '0')}</td><td className="num">0</td><td className="num">{formatMoney(report.unlinked.net)}</td>{tail}</tr>}
            {report.overheadPending !== '0' && <tr data-total="pending"><td colSpan={3}>Chi phí chung chưa chia</td><td colSpan={4} /><td className="num">{formatMoney(report.overheadPending)}</td><td />{tail}</tr>}
          </tfoot>}</table></div>
        {!stale && report.typedOnly.length > 0 && <><h4>Đơn chỉ có số hợp đồng gõ tay, chờ gán hợp đồng</h4>
          <ul>{report.typedOnly.map(o => <li key={o.orderId}>{o.number} ngày {formatDate(o.orderDate)}, {o.partnerCode}: số hợp đồng ghi "{o.contractNo}"</li>)}</ul></>}
      </>}
    </section>
  )
}
