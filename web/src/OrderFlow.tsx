import { useEffect, useState } from 'react'
import { get } from './api'
import { ErrorBox } from './common'
import { navStore } from './nav'
import { useAction } from './hooks'
import { formatDate, formatMoney } from './money'
import type { NavIntent, OpenType } from './navIntents'

interface Axis { axis: string; state: string; label: string; detail: string }
interface FlowDoc { kind: string; id: string; number: string; status: string; date: string | null; quantity: string | null; amount: string | null; screen: string; openType: OpenType | null; openId: string | null }
interface Next { code: string; label: string; screen: string; ownerId: string; ownerName: string; due: string | null }
export interface OrderFlowData { orderId: string; number: string; kind: string; status: string; partnerName: string; axes: Axis[]; documents: FlowDoc[]; next: Next | null }
interface WorkRow { orderId: string; number: string; kind: string; partnerName: string; actionCode: string; action: string; screen: string; ownerName: string; due: string | null; ageDays: number; overdue: boolean }

const AXIS_VI: Record<string, string> = { Approval: 'Duyệt', Fulfilment: 'Thực hiện', Invoicing: 'Hóa đơn', Payment: 'Tiền' }
const STATE_COLOR: Record<string, string> = { None: 'var(--muted, #888)', Partial: 'var(--warn, #b7791f)', Full: 'var(--ok, #2f855a)', Closed: 'var(--muted, #888)', NA: 'var(--muted, #888)' }

/** Việc kế tiếp của một đơn mở thẳng màn làm việc với đúng đơn đó: lập phiếu kho, lập hóa đơn từ đơn, hoặc hồ sơ của đơn. */
function goNext(orderId: string, kind: string, next: { code: string; screen: string }) {
  const k = kind as 'Sales' | 'Purchase', from = { type: 'order', id: orderId } as const
  const intent: NavIntent | undefined = next.code === 'DELIVER' || next.code === 'RECEIVE' ? { stockTab: 'docs', stockType: next.code === 'DELIVER' ? 'Issue' : 'Receipt', from }
    : next.code === 'INVOICE' ? { from } : next.code === 'SERVICE_INVOICE' ? { from } : next.screen === 'orders' ? { open: from } : undefined
  navStore.go?.(next.screen, next.screen === 'stock' ? undefined : k, intent)
}

/** Hồ sơ chu trình của một đơn: bốn trục trạng thái độc lập, hành động kế tiếp kèm người phụ trách và hạn, và các chứng từ liên quan để bấm đi tới. */
export function OrderFlowPanel({ orderId, onClose }: { orderId: string; onClose: () => void }) {
  const [flow, setFlow] = useState<OrderFlowData | null>(null)
  const { error, run } = useAction()
  useEffect(() => { run(async () => setFlow(await get<OrderFlowData>(`/cycles/orders/${orderId}/flow`))) }, [orderId, run])
  return (
    <div className="panel">
      <div className="toolbar"><strong>Hồ sơ chu trình {flow?.number ?? ''}{flow ? ` · ${flow.partnerName}` : ''}</strong><button onClick={onClose}>Đóng</button></div>
      <ErrorBox error={error} />
      {flow && <>
        <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(190px, 1fr))', gap: 8, margin: '8px 0' }}>
          {flow.axes.map(a => (
            <div key={a.axis} style={{ border: '1px solid var(--line)', borderRadius: 6, padding: '6px 8px', borderLeft: `4px solid ${STATE_COLOR[a.state] ?? 'var(--line)'}` }}>
              <div className="muted">{AXIS_VI[a.axis] ?? a.axis}</div>
              <strong>{a.label}</strong>
              <div className="muted">{a.detail}</div>
            </div>))}
        </div>
        {flow.next
          ? <div className="msg ok">Việc kế tiếp: <strong>{flow.next.label}</strong> · phụ trách {flow.next.ownerName || '—'}{flow.next.due ? ` · hạn ${formatDate(flow.next.due)}` : ''}
              {' '}<button onClick={() => goNext(flow.orderId, flow.kind, flow.next!)}>Làm tiếp</button></div>
          : <div className="muted">Không còn việc kế tiếp.</div>}
        <div className="scroll"><table className="grid">
          <thead><tr><th>Loại</th><th>Số</th><th>Trạng thái</th><th>Ngày</th><th className="num">Số lượng</th><th className="num">Số tiền</th><th /></tr></thead>
          <tbody>{flow.documents.map((d, i) => (
            <tr key={`${d.kind}-${d.id}-${i}`}><td>{d.kind}</td><td>{d.number}</td><td>{d.status}</td><td>{d.date ? formatDate(d.date) : ''}</td>
              <td className="num">{d.quantity != null ? formatMoney(d.quantity) : ''}</td><td className="num">{d.amount != null ? formatMoney(d.amount) : ''}</td>
              <td>{d.openType && d.openId ? (d.openId !== flow.orderId && <button onClick={() => navStore.go?.(d.screen, d.openType === 'invoice' ? flow.kind as 'Sales' | 'Purchase' : undefined, { open: { type: d.openType!, id: d.openId! } })}>Mở {d.number}</button>) : null}</td></tr>))}
            {flow.documents.length === 0 && <tr><td colSpan={7} className="muted">Chưa có chứng từ phát sinh.</td></tr>}
          </tbody>
        </table></div>
      </>}
    </div>
  )
}

/** Việc cần làm theo đơn: mỗi đơn chưa xong một dòng với hành động kế tiếp, người phụ trách, hạn; đơn quá hạn lên đầu. */
export function OrderWorklist({ kind, onOpen }: { kind: 'Sales' | 'Purchase'; onOpen: (orderId: string) => void }) {
  const [rows, setRows] = useState<WorkRow[] | null>(null)
  const [more, setMore] = useState({ total: 0, hasMore: false })
  const { busy, error, run } = useAction()
  const PAGE = 60
  const load = (skip: number) => run(async () => {
    const page = await get<{ items: WorkRow[]; total: number; hasMore: boolean }>(`/cycles/order-worklist?kind=${kind}&skip=${skip}&take=${PAGE}`)
    setRows(prev => skip === 0 ? page.items : [...(prev ?? []), ...page.items]); setMore({ total: page.total, hasMore: page.hasMore })
  })
  // oxlint-disable-next-line react-hooks/exhaustive-deps -- tải lại từ đầu khi đổi chiều mua/bán; `load` chỉ đọc kind
  useEffect(() => { load(0) }, [kind])
  return (
    <div className="panel">
      <strong>Việc cần làm theo đơn</strong>
      <ErrorBox error={error} />
      <div className="scroll"><table className="grid">
        <thead><tr><th>Đơn</th><th>Đối tượng</th><th>Việc kế tiếp</th><th>Phụ trách</th><th>Hạn</th><th className="num">Tuổi (ngày)</th><th /></tr></thead>
        <tbody>{(rows ?? []).map(r => (
          <tr key={r.orderId} style={r.overdue ? { color: 'var(--danger)' } : undefined}>
            <td>{r.number}</td><td>{r.partnerName}</td><td>{r.action}</td><td>{r.ownerName}</td><td>{r.due ? formatDate(r.due) : ''}{r.overdue ? ' (quá hạn)' : ''}</td><td className="num">{r.ageDays}</td>
            <td style={{ display: 'flex', gap: 4 }}><button onClick={() => onOpen(r.orderId)}>Hồ sơ</button><button onClick={() => goNext(r.orderId, r.kind, { code: r.actionCode, screen: r.screen })}>Làm tiếp</button></td></tr>))}
          {rows && rows.length === 0 && <tr><td colSpan={7} className="muted">Không có đơn nào đang chờ xử lý.</td></tr>}
        </tbody>
      </table></div>
      {rows && more.total > 0 && <p className="muted">Hiện {rows.length}/{more.total} đơn còn việc.{more.hasMore && <> <button disabled={busy} onClick={() => load(rows.length)}>Xem thêm</button></>}</p>}
    </div>
  )
}
