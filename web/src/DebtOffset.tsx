import { useEffect, useState } from 'react'
import { get, post, type OpenItem } from './api'
import { DoneMsg, ErrorBox, Modal } from './common'
import { useAction, useCatalog } from './hooks'
import { voucherLink, type Info } from './done'
import { useFresh, useResetOnChange } from './fresh'
import { addMoney, formatDate, formatMoney, parseMoney } from './money'
import { MoneyInput } from './MoneyInput'

interface Row extends OpenItem { accountId: string; accountCode: string }
interface Preview { currency: string | null; total: string; difference: string; lines: { journalLineId: string; voucherNumber: string; side: 'Debit' | 'Credit'; offset: string; bookAmount: string; openBefore: string; openAfter: string }[] }

/** Bù trừ nợ phải thu với nợ phải trả của cùng một đối tác: lập chứng từ nháp, duyệt và ghi sổ ở màn Chứng từ. Hai bên công nợ giữ nguyên cho tới khi ghi sổ. */
export function DebtOffset({ partnerId, date, onClose }: { partnerId: string; date: string; onClose: () => void }) {
  const { accounts, partners } = useCatalog()
  const { value: rows, load } = useFresh<Row[]>(`${partnerId}|${date}`)
  const [picked, setPicked] = useState<Record<string, string>>({})
  const [evidence, setEvidence] = useState('')
  const [info, setInfo] = useState<Info>(null)
  const { busy, error, run } = useAction()
  const { value: preview, ready, load: fetchPreview, clear } = useFresh<Preview>(JSON.stringify([partnerId, date, picked]))
  useResetOnChange(`${partnerId}|${date}`, () => setPicked({}))
  const debtAccounts = accounts.filter(a => a.openItemNature === 'Receivable' || a.openItemNature === 'Payable')
  const accountKey = debtAccounts.map(a => a.id).join(',')
  useEffect(() => {
    run(() => load(async () => {
      const lists = await Promise.all(debtAccounts.map(async a => (await get<OpenItem[]>(`/settlement/open-items?accountId=${a.id}&partnerId=${partnerId}&asOf=${date}`))
        .filter(i => i.side === (a.openItemNature === 'Receivable' ? 'Debit' : 'Credit')).map(i => ({ ...i, accountId: a.id, accountCode: a.code }))))
      return lists.flat()
    }))
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [partnerId, date, accountKey, load, run])

  const openOf = (r: Row) => (r.foreignCurrency ? r.openForeign ?? '0' : r.open)
  const side = (s: Row['side']) => (rows ?? []).filter(r => r.side === s)
  const total = (s: Row['side']) => addMoney(side(s).filter(r => r.journalLineId in picked).map(r => parseMoney(picked[r.journalLineId]) || '0'))
  const items = (s: Row['side']) => side(s).filter(r => r.journalLineId in picked).map(r => {
    const amount = parseMoney(picked[r.journalLineId])
    if (!amount) throw new Error(`Số bù trừ của ${r.voucherNumber} không hợp lệ.`)
    return { journalLineId: r.journalLineId, amount }
  })
  const payload = () => ({ date, partnerId, receivables: items('Debit'), payables: items('Credit'), evidence })
  const partner = partners.find(p => p.id === partnerId)
  const table = (s: Row['side'], title: string) => (
    <section>
      <h4>{title}: chọn bù {formatMoney(total(s))}</h4>
      {side(s).length === 0 ? <p className="muted">Không có khoản còn mở.</p> : <div className="scroll"><table className="grid">
        <thead><tr><th /><th>TK</th><th>Chứng từ</th><th>Hạn</th><th className="num">Còn lại</th><th className="num">Số bù</th></tr></thead>
        <tbody>{side(s).map(r => <tr key={r.journalLineId}>
          <td><input type="checkbox" aria-label={`Bù ${r.voucherNumber}`} checked={r.journalLineId in picked} onChange={e => setPicked(p => {
            const n = { ...p }; if (e.target.checked) n[r.journalLineId] = openOf(r); else delete n[r.journalLineId]; return n })} /></td>
          <td>{r.accountCode}</td><td>{r.originVoucherNumber ?? r.voucherNumber}</td><td>{formatDate(r.dueDate)}</td><td className="num">{formatMoney(openOf(r))} {r.foreignCurrency}</td>
          <td className="num">{r.journalLineId in picked && <MoneyInput aria-label={`Số bù ${r.voucherNumber}`} value={picked[r.journalLineId]}
            onChange={e => setPicked(p => ({ ...p, [r.journalLineId]: e.target.value }))} />}</td></tr>)}</tbody></table></div>}
    </section>)

  return (
    <Modal title={`Bù trừ phải thu, phải trả: ${partner ? `${partner.code} ${partner.name}` : ''}`} onClose={onClose}>
      <p className="muted">Chứng từ lập ở trạng thái Nháp, Nợ phải trả và Có phải thu cùng số tiền, không qua tài khoản tiền. Công nợ hai bên chỉ giảm khi chứng từ được duyệt và ghi sổ.</p>
      <ErrorBox error={error} />
      {!error && <DoneMsg done={info} />}
      {table('Debit', 'Phải thu')}
      {table('Credit', 'Phải trả')}
      <label>Biên bản, thỏa thuận bù trừ (số, ngày) <input value={evidence} onChange={e => setEvidence(e.target.value)} /></label>
      {preview && <div className="msg ok">Bù {formatMoney(preview.total)} {preview.currency}: {preview.lines.map(l => `${l.voucherNumber} còn ${formatMoney(l.openAfter)}`).join('; ')}
        {preview.difference !== '0' && `. ${preview.difference.startsWith('-') ? 'Lỗ' : 'Lãi'} tỷ giá ${formatMoney(preview.difference.replace('-', ''))}`}</div>}
      <div style={{ display: 'flex', gap: 8, marginTop: 8 }}>
        <button disabled={busy || Object.keys(picked).length < 2} onClick={() => run(() => fetchPreview(() => post<Preview>('/settlement/offset/preview', payload())))}>Xem trước</button>
        <button className="primary" disabled={busy || !ready || !evidence.trim()} onClick={() => run(async () => {
          const v = await post<{ id: string; number: string }>('/settlement/offset', payload())
          setPicked({}); clear(); setInfo({ text: `Đã lập chứng từ bù trừ ${v.number} (Nháp), chờ gửi duyệt và ghi sổ.`, links: [voucherLink(v.id, v.number)] })
        })}>Lập chứng từ nháp</button>
      </div>
    </Modal>
  )
}
