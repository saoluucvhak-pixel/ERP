import { MoneyInput } from './MoneyInput'
import { addMoney, formatDate, formatMoney } from './money'

export interface PickLine { journalLineId: string; voucherNumber: string; postingDate: string; accountCode: string; description: string | null; lineAmount: string; assigned: string; held?: string; partnerName?: string | null }

/** Chọn dòng bút toán đã ghi sổ và số tiền gán. Số còn lại của dòng do máy chủ kiểm tra lại lúc lưu. */
export function PickLines({ lines, picked, onChange, empty }: { lines: PickLine[]; picked: Record<string, string>; onChange: (p: Record<string, string>) => void; empty: string }) {
  if (lines.length === 0) return <p className="muted">{empty}</p>
  return <div className="scroll"><table className="grid"><thead><tr><th /><th>Chứng từ</th><th>Ngày</th><th>TK</th><th>Diễn giải</th><th className="num">Số tiền dòng</th><th className="num">Đã gán</th><th className="num">Gán lần này</th></tr></thead>
    <tbody>{lines.map(c => <tr key={c.journalLineId}>
      <td><input type="checkbox" aria-label={`Chọn ${c.voucherNumber}`} checked={c.journalLineId in picked} onChange={e => {
        const next = { ...picked }
        if (e.target.checked) next[c.journalLineId] = formatMoney(addMoney([c.lineAmount, '-' + c.assigned])); else delete next[c.journalLineId]
        onChange(next)
      }} /></td>
      <td>{c.voucherNumber}</td><td>{formatDate(c.postingDate)}</td><td>{c.accountCode}</td><td style={{ whiteSpace: 'normal' }}>{[c.partnerName, c.description].filter(Boolean).join(' · ')}</td>
      <td className="num">{formatMoney(c.lineAmount)}</td><td className="num">{formatMoney(c.assigned)}</td>
      <td className="num">{c.journalLineId in picked && <MoneyInput aria-label={`Số tiền gán ${c.voucherNumber}`} value={picked[c.journalLineId]} onChange={e => onChange({ ...picked, [c.journalLineId]: e.target.value })} />}</td>
    </tr>)}</tbody></table></div>
}
