import { useState } from 'react'
import { ErrorBox, Modal } from './common'
import { addMoney, formatDate, formatMoney, today } from './money'
import { navStore } from './nav'
import { yearResultsToShow, type YearResultRow } from './yearresults'

const TITLE = 'Chuyển lãi/lỗ năm trước (4212 → 4211)'

/** Gợi ý đầu năm trên màn Kỳ kế toán: xem trước hai dòng bút toán rồi mới lập chứng từ nháp. `asked`: người dùng tìm đúng việc này nên luôn trả lời, kể cả khi không có gì để chuyển. */
export function YearResultPanel({ rows, asked, busy, error, onCreate }: { rows: YearResultRow[]; asked?: boolean; busy: boolean; error: unknown; onCreate: (row: YearResultRow) => Promise<unknown> }) {
  const [openId, setOpenId] = useState<string | null>(null)
  const shown = yearResultsToShow(rows, today(), asked), open = shown.find(r => r.fiscalYearId === openId && r.state === 'Ready')
  if (shown.length === 0) return null
  const side = (s: 'D' | 'C') => addMoney((open?.lines ?? []).filter(l => l.side === s).map(l => l.amount))
  return (
    <div className="panel" data-section="year-result" aria-label={TITLE}>
      <strong>{TITLE}</strong>
      {shown.map(r => (
        <div key={r.fiscalYearId} className="toolbar" style={{ marginTop: 6 }}>
          <span className={r.state === 'Done' ? 'muted' : undefined} style={r.state === 'Mismatch' ? { color: 'var(--danger)' } : undefined}>Năm {r.yearCode}: {r.message}</span>
          {r.vouchers.map(v => <button key={v.id} onClick={() => navStore.go?.('vouchers', undefined, { open: { type: 'voucher', id: v.id } })}>Mở {v.number}</button>)}
          {r.state === 'Ready' && <button className="primary" disabled={busy} onClick={() => setOpenId(r.fiscalYearId)}>Xem trước và lập chứng từ</button>}
        </div>))}
      {open && <Modal quick title={`${TITLE}, năm ${open.yearCode}`} busy={busy} onClose={() => setOpenId(null)}
        footer={<><button onClick={() => setOpenId(null)}>Đóng</button><button className="primary" disabled={busy} onClick={() => onCreate(open)}>Tạo chứng từ nháp</button></>}>
        <ErrorBox error={error} />
        <p>{open.message} Chứng từ ghi ngày {formatDate(open.startDate)}, ở trạng thái Nháp.</p>
        {open.warning && <p className="msg error">{open.warning}</p>}
        <table className="grid"><thead><tr><th>Tài khoản</th><th className="num">Nợ</th><th className="num">Có</th></tr></thead>
          <tbody>{open.lines.map((l, n) => <tr key={n}><td>{l.accountCode} {l.accountName}{l.partnerName ? ` (${l.partnerName})` : ''}</td>
            <td className="num">{l.side === 'D' ? formatMoney(l.amount) : ''}</td><td className="num">{l.side === 'C' ? formatMoney(l.amount) : ''}</td></tr>)}</tbody>
          <tfoot><tr><th>Cộng</th><th className="num">{formatMoney(side('D'))}</th><th className="num">{formatMoney(side('C'))}</th></tr></tfoot></table>
      </Modal>}
    </div>
  )
}
