import { useCallback, useEffect, useState } from 'react'
import { get, post } from './api'
import { askForm, askText } from './ask'
import { AccountSelect, ErrorBox, ExportButton, Modal } from './common'
import { navStore } from './nav'
import { useAction, useCatalog } from './hooks'
import { useFresh } from './fresh'
import { addMoney, formatDate, formatMoney, parseMoney, parseSignedMoney, today } from './money'
import { MoneyInput } from './MoneyInput'
import { hasPermission, usePermissions } from './perms'
import { ENTRY_KIND, mayTax, periodName } from './taxlib'

interface Entry { id: string; kind: string; amount: string; entryDate: string; voucherNumber: string | null; voucherId: string | null; reversesEntryId: string | null; reference: string | null; note: string | null; counts: boolean; whyNot: string | null }
interface Row { id: string; taxType: string; authority: string; unitScope: string; periodFrom: string; periodTo: string; code: string; dueDate: string | null; principal: string; adjustment: string; paid: string; offset: string; refund: string
  remaining: string; overpaid: string; overdue: boolean; entries: Entry[] }
interface Ledger { rows: Row[]; ledger: { taxType: string; obligationRemaining: string; ledgerBalance: string | null; difference: string | null; note: string }[]; taxTypes: string[] }
interface Slip { journalLineId: string; voucherId: string; voucherNumber: string; postingDate: string; accountCode: string; description: string | null; amount: string; available: string; onBankStatement: boolean }
const name = (r: Row) => `${r.taxType} ${periodName(r.periodFrom, r.periodTo)}${r.code && ` · ${r.code}`}${r.unitScope && ` · ${r.unitScope}`}`
const positive = (v: string) => { const m = parseMoney(v); return m && m !== '0' ? null : 'Nhập số tiền lớn hơn 0.' }

/** Sổ nghĩa vụ thuế: chỉ theo dõi và nối tới chứng từ nộp thuế đã ghi sổ, không tạo bút toán. */
export function TaxLedger() {
  usePermissions()
  const [asOf, setAsOf] = useState(today()), [type, setType] = useState('')
  const [open, setOpen] = useState<string | null>(null)
  const [dialog, setDialog] = useState<{ kind: 'pay' } | { kind: 'offset'; from: Row } | { kind: 'new' } | null>(null)
  const { value: data, ready, load } = useFresh<Ledger>(`${asOf}|${type}`)
  const { busy, error, run } = useAction()
  const reload = useCallback(() => run(async () => { if (asOf) await load(() => get(`/tax/obligations?asOf=${asOf}${type ? `&taxType=${encodeURIComponent(type)}` : ''}`)) }), [run, load, asOf, type])
  useEffect(() => { reload() }, [reload])
  const may = mayTax('tax.result', hasPermission), rows = data?.rows ?? []
  const record = async (r: Row, kind: 'Adjustment' | 'Declared' | 'Refund') => {
    const a = await askForm({ title: `${kind === 'Adjustment' ? 'Điều chỉnh' : kind === 'Refund' ? 'Tiền hoàn đã nhận' : 'Số phải nộp'}: ${name(r)}`, note: kind === 'Adjustment' ? 'Số ấn định, tiền chậm nộp ghi số dương; miễn, giảm ghi số âm.' : undefined, fields: [
      { key: 'm', label: 'Số tiền', type: kind === 'Adjustment' ? 'signed-money' : 'money', check: kind === 'Adjustment' ? v => { const m = parseSignedMoney(v); return m && m !== '0' ? null : 'Nhập số tiền khác 0.' } : positive }, { key: 'd', label: 'Ngày', type: 'date', initial: today() }, { key: 'r', label: 'Số văn bản hoặc căn cứ' }, { key: 'n', label: 'Ghi chú', optional: true }] })
    if (a) run(async () => { await post(`/tax/obligations/${r.id}/entries`, { kind, amount: parseSignedMoney(a.m), date: a.d, reference: a.r, note: a.n || null }); await reload() }, { exclusive: true })
  }
  return <>
    <div className="toolbar">
      <label>Đến ngày<input type="date" value={asOf} onChange={e => setAsOf(e.target.value)} /></label>
      <label>Sắc thuế<select value={type} onChange={e => setType(e.target.value)}><option value="">Tất cả</option>{['GTGT', 'TNDN', 'TNCN', 'Nhà thầu', 'TTĐB', 'Tài nguyên', 'Phí BVMT', 'XNK', 'Khác'].map(t => <option key={t}>{t}</option>)}</select></label>
      {may && <><button className="primary" disabled={busy || rows.length === 0} onClick={() => setDialog({ kind: 'pay' })}>Nối chứng từ nộp thuế</button><button disabled={busy || !data} onClick={() => setDialog({ kind: 'new' })}>Thêm nghĩa vụ</button></>}
      <ExportButton fileName={`So_nghia_vu_thue_${asOf}`} sheet="Nghĩa vụ thuế" title="Sổ theo dõi nghĩa vụ thuế" subtitle={`Đến ngày ${formatDate(asOf)}`} disabled={!ready}
        columns={[{ header: 'Sắc thuế' }, { header: 'Kỳ', width: 18 }, { header: 'Mã' }, { header: 'Cơ quan thuế', width: 26 }, { header: 'Hạn nộp' }, ...['Phải nộp', 'Điều chỉnh', 'Đã nộp', 'Bù trừ', 'Hoàn', 'Còn phải nộp', 'Nộp thừa'].map(header => ({ header, numeric: true }))]}
        rows={rows.map(r => [r.taxType, periodName(r.periodFrom, r.periodTo), r.code, r.authority, r.dueDate ? formatDate(r.dueDate) : '', r.principal, r.adjustment, r.paid, r.offset, r.refund, r.remaining, r.overpaid])} />
    </div>
    <ErrorBox error={error} />
    {data && (rows.length === 0 ? <p className="muted">Chưa có nghĩa vụ nào. Mở hồ sơ đã nộp và bấm “Đưa vào sổ nghĩa vụ”, hoặc thêm tay cho khoản tạm nộp, tiền chậm nộp.</p> : <div className="scroll"><table className="grid">
      <thead><tr><th>Nghĩa vụ</th><th>Hạn nộp</th><th className="num">Phải nộp</th><th className="num">Điều chỉnh</th><th className="num">Đã nộp</th><th className="num">Bù trừ</th><th className="num">Hoàn</th><th className="num">Còn phải nộp</th><th className="num">Nộp thừa</th><th /></tr></thead>
      <tbody>{rows.map(r => <RowView key={r.id} r={r} open={open === r.id} onToggle={() => setOpen(open === r.id ? null : r.id)} may={may} busy={busy} onRecord={k => record(r, k)} onOffset={() => setDialog({ kind: 'offset', from: r })}
        onReverse={async e => { const reason = await askText('Lý do ghi ngược dòng này'); if (reason) run(async () => { await post(`/tax/obligations/entries/${e.id}/reverse`, { reason }); await reload() }) }} />)}</tbody></table></div>)}
    {data && !type && <section className="panel"><h3>So với sổ cái</h3><div className="scroll"><table className="grid"><thead><tr><th>Sắc thuế</th><th className="num">Còn phải nộp theo sổ nghĩa vụ</th><th className="num">Số dư tài khoản thuế</th><th className="num">Chênh</th><th>Nhận xét</th></tr></thead>
      <tbody>{data.ledger.map(l => <tr key={l.taxType}><td>{l.taxType}</td><td className="num">{formatMoney(l.obligationRemaining)}</td><td className="num">{l.ledgerBalance === null ? 'chưa có' : formatMoney(l.ledgerBalance)}</td><td className="num">{l.difference === null ? '' : formatMoney(l.difference)}</td><td style={{ whiteSpace: 'normal' }}>{l.note}</td></tr>)}</tbody></table></div></section>}
    {dialog?.kind === 'pay' && <PayModal rows={rows} onClose={() => setDialog(null)} onSaved={() => { setDialog(null); reload() }} />}
    {dialog?.kind === 'offset' && <OffsetModal from={dialog.from} rows={rows} onClose={() => setDialog(null)} onSaved={() => { setDialog(null); reload() }} />}
    {dialog?.kind === 'new' && data && <NewModal types={data.taxTypes} onClose={() => setDialog(null)} onSaved={() => { setDialog(null); reload() }} />}
  </>
}

function RowView({ r, open, onToggle, may, busy, onRecord, onOffset, onReverse }: { r: Row; open: boolean; onToggle: () => void; may: boolean; busy: boolean; onRecord: (k: 'Adjustment' | 'Declared' | 'Refund') => void; onOffset: () => void; onReverse: (e: Entry) => void }) {
  const undone = new Set(r.entries.map(e => e.reversesEntryId).filter(Boolean))
  return <>
    <tr><td>{name(r)}<div className="muted">{r.authority}</div></td><td style={r.overdue ? { color: 'var(--danger)' } : undefined}>{r.dueDate && formatDate(r.dueDate)}{r.overdue && ' · quá hạn'}</td>
      {[r.principal, r.adjustment, r.paid, r.offset, r.refund, r.remaining, r.overpaid].map((v, i) => <td key={i} className="num">{i === 5 ? <b>{formatMoney(v)}</b> : formatMoney(v)}</td>)}<td><button aria-expanded={open} onClick={onToggle}>{open ? 'Thu gọn' : 'Chi tiết'}</button></td></tr>
    {open && <tr><td colSpan={10} style={{ whiteSpace: 'normal' }}>
      {may && <div className="toolbar"><button disabled={busy} onClick={() => onRecord('Declared')}>Ghi số phải nộp…</button><button disabled={busy} onClick={() => onRecord('Adjustment')}>Điều chỉnh…</button><button disabled={busy || r.overpaid === '0'} onClick={onOffset}>Bù trừ số nộp thừa…</button><button disabled={busy || r.overpaid === '0'} onClick={() => onRecord('Refund')}>Đã nhận hoàn…</button></div>}
      <table className="grid"><thead><tr><th>Ngày</th><th>Loại</th><th className="num">Số tiền</th><th>Chứng từ, căn cứ</th><th /></tr></thead>
        <tbody>{r.entries.map(e => <tr key={e.id} className={e.counts ? undefined : 'muted'}><td>{formatDate(e.entryDate)}</td><td>{e.reversesEntryId ? 'Ghi ngược: ' : ''}{ENTRY_KIND[e.kind]}</td><td className="num">{formatMoney(e.amount)}</td>
          <td style={{ whiteSpace: 'normal' }}>{e.voucherId && <button className="link" onClick={() => navStore.go?.('vouchers', undefined, { open: { type: 'voucher', id: e.voucherId! } })}>{e.voucherNumber}</button>} {[e.reference, e.note].filter(Boolean).join(' · ')}{e.whyNot && <div>Không tính: {e.whyNot}</div>}</td>
          <td>{may && !e.reversesEntryId && !undone.has(e.id) && <button disabled={busy} onClick={() => onReverse(e)}>Ghi ngược…</button>}</td></tr>)}</tbody></table></td></tr>}
  </>
}

function PayModal({ rows, onClose, onSaved }: { rows: Row[]; onClose: () => void; onSaved: () => void }) {
  const [type, setType] = useState(rows.find(r => r.remaining !== '0')?.taxType ?? rows[0].taxType), [account, setAccount] = useState('')
  const [from, setFrom] = useState(`${today().slice(0, 4)}-01-01`), [to, setTo] = useState(today())
  const { value: slips, load } = useFresh<Slip[]>(`${type}|${account}|${from}|${to}`)
  const [slipId, setSlip] = useState(''), [amounts, setAmounts] = useState<Record<string, string>>({}), [reference, setReference] = useState('')
  const { accounts } = useCatalog()
  const { busy, error, run } = useAction()
  const find = () => run(() => load(() => get(`/tax/obligations/payments?taxType=${encodeURIComponent(type)}${account ? `&accountId=${account}` : ''}&from=${from}&to=${to}`)))
  const slip = slips?.find(s => s.journalLineId === slipId)
  const items = Object.entries(amounts).filter(([, v]) => v.trim() !== '').map(([obligationId, v]) => ({ obligationId, amount: parseMoney(v) }))
  const bad = items.some(i => i.amount === null || i.amount === '0'), total = addMoney(items.map(i => i.amount ?? '0'))
  const over = !!slip && addMoney([slip.available, `-${total}`]).startsWith('-')
  const ready = !!slip && items.length > 0 && !bad && !over
  return <Modal title="Nối chứng từ nộp thuế với nghĩa vụ" busy={busy} onClose={onClose} footer={<><button disabled={busy} onClick={onClose}>Đóng</button><button className="primary" disabled={!ready || busy} onClick={() => run(async () => { await post('/tax/obligations/payments', { journalLineId: slipId, items, reference: reference || null }); onSaved() }, { exclusive: true })}>Nối, không tạo bút toán</button></>}>
    <ErrorBox error={error} />
    <p className="muted">Tìm chứng từ chi tiền ghi Nợ tài khoản thuế đã ghi sổ. Một giấy nộp có thể trả nhiều nghĩa vụ. Phần đã nối không hiện lại.</p>
    <div className="form-grid"><label>Sắc thuế<select value={type} onChange={e => { setType(e.target.value); setSlip('') }}>{[...new Set(rows.map(r => r.taxType))].map(t => <option key={t}>{t}</option>)}</select></label>
      <label>Tài khoản thuế (để trống: theo vai trò đã khai)<AccountSelect accounts={accounts} value={account} onChange={v => { setAccount(v); setSlip('') }} ariaLabel="Tài khoản thuế" /></label>
      <label>Từ ngày<input type="date" value={from} onChange={e => { setFrom(e.target.value); setSlip('') }} /></label><label>Đến ngày<input type="date" value={to} onChange={e => { setTo(e.target.value); setSlip('') }} /></label></div>
    <button disabled={busy} onClick={find}>Tìm chứng từ nộp</button>
    {slips && (slips.length === 0 ? <p>Không có chứng từ nộp nào còn chưa nối trong khoảng này.</p> : <div className="scroll"><table className="grid"><thead><tr><th /><th>Chứng từ</th><th>Ngày</th><th className="num">Số tiền</th><th className="num">Chưa nối</th><th>Nội dung</th></tr></thead>
      <tbody>{slips.map(s => <tr key={s.journalLineId}><td><input type="radio" name="slip" aria-label={`Chọn ${s.voucherNumber}`} checked={slipId === s.journalLineId} onChange={() => setSlip(s.journalLineId)} /></td><td>{s.voucherNumber}</td><td>{formatDate(s.postingDate)}</td><td className="num">{formatMoney(s.amount)}</td><td className="num">{formatMoney(s.available)}</td>
        <td style={{ whiteSpace: 'normal' }}>{s.description}<div className="muted">{s.onBankStatement ? 'Đã khớp sao kê' : 'Chưa khớp sao kê'}</div></td></tr>)}</tbody></table></div>)}
    {slip && <><div className="scroll"><table className="grid"><thead><tr><th>Nghĩa vụ</th><th className="num">Còn phải nộp</th><th className="num">Nộp cho khoản này</th></tr></thead>
      <tbody>{rows.filter(r => r.taxType === type || account).map(r => <tr key={r.id}><td>{name(r)}</td><td className="num">{formatMoney(r.remaining)}</td><td><MoneyInput aria-label={`Nộp cho ${name(r)}`} value={amounts[r.id] ?? ''} onChange={e => setAmounts({ ...amounts, [r.id]: e.target.value })} /></td></tr>)}</tbody></table></div>
      <p>Tổng nối {formatMoney(total)} trên {formatMoney(slip.available)}{over && <b style={{ color: 'var(--danger)' }}> · vượt số của chứng từ</b>}</p><label>Số giấy nộp tiền <input value={reference} maxLength={200} onChange={e => setReference(e.target.value)} /></label></>}
  </Modal>
}

function OffsetModal({ from, rows, onClose, onSaved }: { from: Row; rows: Row[]; onClose: () => void; onSaved: () => void }) {
  const targets = rows.filter(r => r.id !== from.id && r.remaining !== '0')
  const [toId, setTo] = useState(''), [amount, setAmount] = useState(''), [date, setDate] = useState(today()), [reference, setReference] = useState('')
  const { busy, error, run } = useAction()
  const ready = !!toId && positive(amount) === null && !!date && !!reference.trim()
  return <Modal title={`Bù trừ số nộp thừa của ${name(from)}`} busy={busy} onClose={onClose} footer={<><button disabled={busy} onClick={onClose}>Đóng</button><button className="primary" disabled={!ready || busy} onClick={() => run(async () => { await post('/tax/obligations/offset', { fromId: from.id, toId, amount: parseMoney(amount), date, reference }); onSaved() }, { exclusive: true })}>Bù trừ</button></>}>
    <ErrorBox error={error} /><p>Đang nộp thừa {formatMoney(from.overpaid)}.</p><div className="form-grid">
      <label>Chuyển sang<select value={toId} onChange={e => setTo(e.target.value)}><option value="">Chọn nghĩa vụ còn phải nộp</option>{targets.map(r => <option key={r.id} value={r.id}>{name(r)}, còn {formatMoney(r.remaining)}</option>)}</select></label>
      <label>Số tiền<MoneyInput value={amount} onChange={e => setAmount(e.target.value)} /></label><label>Ngày<input type="date" value={date} onChange={e => setDate(e.target.value)} /></label>
      <label>Số văn bản bù trừ<input value={reference} maxLength={200} onChange={e => setReference(e.target.value)} /></label></div></Modal>
}

function NewModal({ types, onClose, onSaved }: { types: string[]; onClose: () => void; onSaved: () => void }) {
  const y = today().slice(0, 4)
  const [f, setF] = useState({ taxType: 'TNDN', authority: '', periodFrom: `${y}-01-01`, periodTo: `${y}-12-31`, code: '', unitScope: '', dueDate: '', note: '' })
  const { busy, error, run } = useAction()
  const ready = !!f.authority.trim() && !!f.periodFrom && !!f.periodTo
  const field = (k: keyof typeof f, label: string, type = 'text') => <label>{label}<input type={type} value={f[k]} onChange={e => setF({ ...f, [k]: e.target.value })} /></label>
  return <Modal title="Thêm nghĩa vụ thuế" busy={busy} onClose={onClose} footer={<><button disabled={busy} onClick={onClose}>Đóng</button><button className="primary" disabled={!ready || busy} onClick={() => run(async () => { await post('/tax/obligations', { ...f, code: f.code || null, unitScope: f.unitScope || null, dueDate: f.dueDate || null, note: f.note || null }); onSaved() }, { exclusive: true })}>Thêm</button></>}>
    <ErrorBox error={error} /><div className="form-grid"><label>Sắc thuế<select value={f.taxType} onChange={e => setF({ ...f, taxType: e.target.value })}>{types.map(t => <option key={t}>{t}</option>)}</select></label>
      {field('authority', 'Cơ quan thuế quản lý')}{field('periodFrom', 'Kỳ từ', 'date')}{field('periodTo', 'Kỳ đến', 'date')}{field('code', 'Mã khoản (ví dụ tạm nộp quý, chậm nộp)')}{field('unitScope', 'Đơn vị')}{field('dueDate', 'Hạn nộp', 'date')}{field('note', 'Ghi chú')}</div></Modal>
}
