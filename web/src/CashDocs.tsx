import { useEffect, useMemo, useRef, useState } from 'react'
import { get, post, put, type OpenItem, type Voucher } from './api'
import { useFresh } from './fresh'
import { useSourceRef } from './opentarget'
import { addOpenItems, pickItem, settleProblem, unlinkAll, type SettleLine } from './settleLines'
import { AccountSelect, DoneMsg, ErrorBox, PartnerSelect, FlowStrip } from './common'
import { navStore } from './nav'
import { STATUS_VI, TYPE_VI } from './labels'
import { useAction, useCatalog } from './hooks'
import { voucherLink } from './done'
import { confirmDiscard, useDraftGuard } from './unsaved'
import { MoneyInput } from './MoneyInput'
import { useFormShortcuts } from './shortcuts'
import { attachedCount, addMoney, daysBefore, formatDate, formatMoney, parseMoney, today } from './money'
import { who } from './approval'
import { enterMoves } from './enternav'
import { PasteLines } from './PasteLines'
import type { PasteColumn } from './pastetable'
import { confirmDocNotDuplicate } from './suspects'

const EVENTS: Record<string, { value: string; label: string; needsPartner: boolean; needsCounter: boolean }[]> = {
  CR: [{ value: 'CUSTOMER_RECEIPT', label: 'Thu tiền khách hàng', needsPartner: true, needsCounter: false }],
  BR: [{ value: 'CUSTOMER_RECEIPT', label: 'Khách hàng chuyển khoản', needsPartner: true, needsCounter: false }],
  CP: [{ value: 'EXPENSE', label: 'Chi phí', needsPartner: false, needsCounter: true },
       { value: 'SUPPLIER_PAYMENT', label: 'Trả nhà cung cấp', needsPartner: true, needsCounter: false }],
  BP: [{ value: 'SUPPLIER_PAYMENT', label: 'Trả nhà cung cấp', needsPartner: true, needsCounter: false },
       { value: 'INTERNAL_TRANSFER', label: 'Chuyển tiền nội bộ', needsPartner: false, needsCounter: true }],
}

interface DocLine extends SettleLine { counterAccountId: string; description: string; dueDate?: string }
interface DocOpenItems { accountCode: string | null; items: OpenItem[]; otherAccounts: { accountId: string; accountCode: string; open: string }[]; pending: { journalLineId: string; type: 'voucher' | 'paymentOrder'; id: string; number: string; amount: string }[] }
const blank = (): DocLine => ({ amount: '', counterAccountId: '', settle: '', description: '' })

/** Phiếu thu/chi, báo Nợ/Có: định khoản do Posting Rule Engine sinh ra theo nghiệp vụ được chọn. */
/** Sửa phiếu Nháp: dựng lại form từ chứng từ đã lưu (dòng đối ứng = dòng khác TK quỹ/ngân hàng chính); lưu bằng PUT /documents. */
function linesOf(v: Voucher): DocLine[] {
  const rest = v.lines.filter(l => l.accountId !== v.mainAccountId)
  return (rest.length ? rest : v.lines).map(l => ({ amount: formatMoney(l.amount), counterAccountId: l.accountId, settle: l.settleJournalLineId ?? '', description: l.description ?? '', dueDate: l.dueDate ?? undefined }))
}

export function CashDocsView({ voucher = null, onDone }: { voucher?: Voucher | null; onDone?: () => void }) {
  const { accounts, partners } = useCatalog()
  // Mở từ khoản công nợ (chờ thu tiền, công nợ, chờ thanh toán): chỉ nhận đối tượng và ID khoản; số còn lại lấy từ máy chủ.
  const source = useSourceRef('openItems'), from = voucher ? undefined : source
  // Ý định từ "Thêm nhanh" (Thu / Chi): App xóa sau khi dựng xong, nên đọc trong lúc render là an toàn kể cả khi dựng hai lần.
  const [intent] = useState(() => (voucher ? undefined : navStore.intent))
  const [type, setType] = useState(voucher?.voucherType ?? intent?.voucherType ?? 'CR')
  const [event, setEvent] = useState(voucher?.businessEvent ?? intent?.businessEvent ?? 'CUSTOMER_RECEIPT')
  const [date, setDate] = useState(voucher?.postingDate ?? today())
  const [description, setDescription] = useState(voucher?.description ?? '')
  const [partnerId, setPartnerId] = useState(voucher?.partnerId ?? from?.partnerId ?? '')
  const [cpName, setCpName] = useState(voucher?.counterpartyName ?? '')
  const [cpUnit, setCpUnit] = useState(voucher?.counterpartyUnit ?? '')
  const [attached, setAttached] = useState(voucher?.attachedCount?.toString() ?? '')
  const [mainAccountId, setMainAccountId] = useState(voucher?.mainAccountId ?? '')
  const [lines, setLines] = useState<DocLine[]>(voucher ? linesOf(voucher) : [blank()])
  const [dirty, markSaved] = useDraftGuard([type, event, date, description, partnerId, cpName, cpUnit, attached, mainAccountId, lines])
  const [created, setCreated] = useState<Voucher | null>(null)
  const [balance, setBalance] = useState<string | null>(null)
  const [recent, setRecent] = useState<Voucher[]>([])
  const { busy, error, setError, run } = useAction()
  const ev = EVENTS[type].find(e => e.value === event) ?? EVENTS[type][0]
  const cashKind = type === 'CR' || type === 'CP' ? 'Cash' : 'Bank'
  const arapRole = event === 'CUSTOMER_RECEIPT' ? 'Receivable' : event === 'SUPPLIER_PAYMENT' ? 'Payable' : null

  // Đổi loại phiếu thì về nghiệp vụ mặc định của loại đó; lần dựng đầu giữ nghiệp vụ đã chọn (từ phiếu sửa hoặc Thêm nhanh).
  const prevType = useRef(type)
  // oxlint-disable-next-line react/set-state-in-effect -- đổi loại phiếu thì về nghiệp vụ mặc định
  useEffect(() => { if (!voucher) { if (prevType.current !== type) { setEvent(EVENTS[type][0].value); setLines(unlinkAll) } setMainAccountId('') } prevType.current = type }, [type, voucher])
  // Khoản mở theo đúng loại phiếu, nghiệp vụ, đối tượng và ngày đang chọn; đổi điều kiện thì danh sách cũ hết hiệu lực ngay, phản hồi muộn bị bỏ.
  const itemsKey = `${type}|${event}|${partnerId}|${date}`
  const { value: open, ready: openReady, load: loadOpen } = useFresh<DocOpenItems>(itemsKey)
  const openItems = useMemo(() => open?.items ?? [], [open])
  const applied = useRef(false)
  useEffect(() => {
    if (!arapRole || !partnerId || !date) return
    loadOpen(() => get<DocOpenItems>(`/documents/open-items?${new URLSearchParams({ documentType: type, businessEvent: event, partnerId, date })}`)).then(r => {
      if (!r || !from || applied.current) return
      applied.current = true
      const mine = r.items.filter(i => from.lineIds.includes(i.journalLineId))
      setLines(ls => addOpenItems(ls, mine, x => ({ ...blank(), ...x })))
      setDescription(d => d || (mine.length ? `${type.startsWith('B') ? 'Chuyển khoản, ' : ''}${type.endsWith('R') ? 'Thu tiền' : 'Trả tiền'} theo ${mine.map(i => i.voucherNumber).join(', ')}`.slice(0, 250) : ''))
      if (mine.length < from.lineIds.length) setError(new Error('Khoản công nợ vừa chọn không còn mở, là khoản ngoại tệ (dùng màn Ngoại tệ), hoặc nằm ở tài khoản mà nghiệp vụ này không thanh toán.'))
    }).catch(setError)
  }, [arapRole, type, event, partnerId, date, created, from, loadOpen, setError])
  const pickPartner = (id: string) => { if (id !== partnerId) setLines(unlinkAll); setPartnerId(id) }
  const pickEvent = (v: string) => { if (v !== event) setLines(unlinkAll); setEvent(v) }
  const problem = settleProblem(lines, openItems, openReady)

  // Fund balance up to the document date (posted entries only) and the latest documents touching that fund.
  useEffect(() => {
    // oxlint-disable-next-line react/set-state-in-effect -- tải số dư quỹ khi đổi tài khoản/ngày
    if (!mainAccountId) { setBalance(null); setRecent([]); return }
    const q = new URLSearchParams({ accountId: mainAccountId, from: `${date.slice(0, 4)}-01-01`, to: date })
    get<{ closingBalance: string }>(`/reports/account-ledger?${q}`).then(l => setBalance(l.closingBalance)).catch(() => setBalance(null))
    const sinceDate = daysBefore(date, 60)
    if (!sinceDate) { setRecent([]); return }   // ô ngày bị xóa trống: chờ nhập lại, không để cả màn hình trắng
    const r = new URLSearchParams({ accountId: mainAccountId, from: sinceDate, take: '200' })
    get<{ items: Voucher[] }>(`/vouchers?${r}`)
      .then(d => setRecent(d.items.filter(v => ['CR', 'CP', 'BR', 'BP'].includes(v.voucherType)).slice(-10).reverse())).catch(() => setRecent([]))
  }, [mainAccountId, date, created])
  const outflow = type === 'CP' || type === 'BP'
  const total = addMoney(lines.map(l => parseMoney(l.amount) ?? '0'))
  const overdraw = outflow && balance != null && total !== '0' && addMoney([balance, '-' + total]).startsWith('-')

  const save = () => run(async () => {
    const amounts = lines.map(l => parseMoney(l.amount))
    if (amounts.some(a => a == null)) { setError(new Error('Có dòng số tiền không hợp lệ.')); return }
    if (problem) { setError(new Error(problem)); return }
    const body = {
      documentType: type, businessEvent: event, voucherDate: voucher?.voucherDate ?? date, postingDate: date, description,
      partnerId: partnerId || null, mainAccountId: mainAccountId || null, counterpartyName: cpName.trim() || null, counterpartyUnit: cpUnit.trim() || null, attachedCount: attachedCount(attached),
      lines: lines.map((l, i) => ({ amount: amounts[i], counterAccountId: ev.needsCounter ? l.counterAccountId || null : null, settleJournalLineId: l.settle || null, description: l.description || null, dueDate: l.dueDate ?? null })),
    }
    if (!await confirmDocNotDuplicate(body, voucher?.id)) return
    if (voucher) { await put(`/documents/${voucher.id}?rowVersion=${voucher.rowVersion}`, body); onDone?.(); return }
    const v = await post<Voucher>('/documents', body)
    setCreated(v)
    const ls = [blank()]
    setLines(ls); setAttached(''); markSaved([type, event, date, description, partnerId, cpName, cpUnit, '', mainAccountId, ls])
  })

  /** Đang sửa phiếu: đóng màn sửa. Đang lập mới: bỏ nội dung vừa nhập, giữ loại chứng từ, ngày và quỹ. */
  const close = async () => {
    if (!onDone && !dirty || !await confirmDiscard(dirty)) return
    if (onDone) { onDone(); return }
    const ls = [blank()]
    setDescription(''); setPartnerId(''); setCpName(''); setCpUnit(''); setAttached(''); setLines(ls); markSaved([type, event, date, '', '', '', '', '', mainAccountId, ls])
  }
  const addLine = () => setLines(ls => [...ls, blank()])
  useFormShortcuts({ save, addLine, close, busy })

  // Khoản công nợ dán theo số chứng từ: chỉ nhận khoản còn mở đúng đối tượng, số trùng nhiều khoản thì không đoán.
  const pasteColumns = useMemo<PasteColumn[]>(() => [
    { key: 'amount', label: 'Số tiền', aliases: ['thanh tien', 'so tien thanh toan'], kind: 'money' },
    ...(ev.needsCounter ? [{ key: 'account', label: 'TK đối ứng', aliases: ['tk', 'tai khoan', 'tai khoan doi ung'], kind: 'code' as const,
      codes: accounts.filter(a => (event === 'INTERNAL_TRANSFER' ? a.cashKind !== 'None' : a.cashKind === 'None')).map(a => ({ id: a.id, code: a.code, name: a.name, isActive: a.isActive && a.isPostable })) }] : []),
    ...(ev.needsPartner ? [{ key: 'item', label: 'Thanh toán cho chứng từ', aliases: ['so chung tu', 'chung tu', 'chung tu cong no'], kind: 'code' as const, optional: true,
      codes: openItems.filter(o => openItems.filter(x => x.voucherNumber === o.voucherNumber).length === 1).map(o => ({ id: o.journalLineId, code: o.voucherNumber, name: `còn ${formatMoney(o.open)}` })) }] : []),
    { key: 'note', label: 'Diễn giải', aliases: ['dien giai dong', 'noi dung'], kind: 'text', optional: true }], [ev, event, accounts, openItems])
  const undo = useRef<DocLine[]>([])

  const upd = (i: number, p: Partial<DocLine>) => setLines(ls => ls.map((l, j) => (j === i ? { ...l, ...p } : l)))

  return (
    <>
      <div className="toolbar"><h2>{voucher ? `Sửa ${TYPE_VI[voucher.voucherType]} ${voucher.number}` : 'Thu / Chi tiền'}</h2>{onDone && <button onClick={close} disabled={busy}>Đóng</button>}<button className="primary" title="Phím tắt Ctrl+S" onClick={save} disabled={busy}>Lưu nháp</button></div>
      <FlowStrip steps={[
        { label: 'Lập phiếu thu / chi (nháp)', journal: false, count: 'theo quy tắc định khoản' },
        { label: `Gửi duyệt → duyệt (${who()})`, journal: false, screen: 'vouchers', count: 'màn Chứng từ' },
        { label: 'Ghi sổ (Nhật ký: tiền / đối ứng)', journal: true, screen: 'vouchers', count: 'bù trừ công nợ nếu có' },
        { label: 'Sổ quỹ, đối chiếu', journal: false, screen: 'ledger', count: 'kiểm kê quỹ định kỳ' },
      ]} />
      <ErrorBox error={error} />
      <DoneMsg done={created && { text: `Đã tạo ${TYPE_VI[created.voucherType]} ${created.number} (Nháp, ${formatMoney(created.totalDebit)}). Còn gửi duyệt và ghi sổ.`, links: [voucherLink(created.id, created.number)] }} />
      {mainAccountId && balance != null && <div className={overdraw ? 'msg error' : 'msg ok'}>
        Số dư đã ghi sổ đến {formatDate(date)}: <b>{formatMoney(balance)}</b>
        {outflow && total !== '0' && <> · Phiếu này chi <b>{formatMoney(total)}</b> → còn {formatMoney(addMoney([balance, '-' + total]))}</>}
        {overdraw && ' — vượt số dư, hệ thống sẽ chặn khi ghi sổ nếu quỹ không cho phép âm.'}
      </div>}
      <div className="panel" onKeyDown={enterMoves}>
        <div className="form-row">
          <label>Loại chứng từ
            <select value={type} onChange={e => setType(e.target.value)} disabled={!!voucher}>
              {Object.keys(EVENTS).map(t => <option key={t} value={t}>{TYPE_VI[t]}</option>)}
            </select>
          </label>
          <label>Nghiệp vụ
            <select value={event} onChange={e => pickEvent(e.target.value)}>
              {EVENTS[type].map(e => <option key={e.value} value={e.value}>{e.label}</option>)}
            </select>
          </label>
          <label>Ngày<input type="date" value={date} onChange={e => setDate(e.target.value)} /></label>
          <label>{cashKind === 'Cash' ? 'Quỹ' : 'Tài khoản ngân hàng'}
            <AccountSelect accounts={accounts} value={mainAccountId} onChange={setMainAccountId} filter={a => a.cashKind === cashKind} />
          </label>
          {ev.needsPartner && <label>Đối tượng<PartnerSelect partners={partners} value={partnerId} onChange={pickPartner} /></label>}
          <label>Họ tên người {outflow ? 'nhận' : 'nộp'} tiền<input value={cpName} maxLength={200} onChange={e => setCpName(e.target.value)} placeholder={partners.find(p => p.id === partnerId)?.name ?? 'nếu khác đối tượng'} /></label>
          <label>Đơn vị / địa chỉ<input value={cpUnit} maxLength={300} onChange={e => setCpUnit(e.target.value)} placeholder={partners.find(p => p.id === partnerId)?.address ?? ''} /></label>
          <label title="In ở dòng Kèm theo … chứng từ gốc. Để trống nếu chưa biết.">Số chứng từ gốc kèm theo<input inputMode="numeric" style={{ width: 90 }} value={attached} onChange={e => setAttached(e.target.value)} /></label>
          <label style={{ flex: 1, minWidth: 220 }}>Diễn giải<input value={description} onChange={e => setDescription(e.target.value)} /></label>
        </div>
        <div className="scroll"><table className="grid">
          <thead><tr><th>#</th><th className="num">Số tiền</th>{ev.needsCounter && <th>TK đối ứng</th>}{ev.needsPartner && <th>Thanh toán cho chứng từ</th>}<th>Diễn giải</th><th /></tr></thead>
          <tbody>
            {lines.map((l, i) => (
              <tr key={i}>
                <td>{i + 1}</td>
                <td><MoneyInput aria-label="Số tiền" value={l.amount} onChange={e => upd(i, { amount: e.target.value })} /></td>
                {ev.needsCounter && <td><AccountSelect accounts={accounts} value={l.counterAccountId} onChange={id => upd(i, { counterAccountId: id })}
                  filter={a => (event === 'INTERNAL_TRANSFER' ? a.cashKind !== 'None' : a.cashKind === 'None')} ariaLabel="TK đối ứng" /></td>}
                {ev.needsPartner && <td>
                  <select value={l.settle} aria-label="Chứng từ công nợ" onChange={e => { const item = openItems.find(o => o.journalLineId === e.target.value); setLines(ls => ls.map((x, j) => (j === i ? pickItem(x, item) : x))) }}>
                    {l.settle && !openItems.some(o => o.journalLineId === l.settle) && <option value={l.settle}>{openReady ? 'Khoản không còn mở — chọn lại' : 'Đang tải khoản công nợ…'}</option>}
                    <option value="">(ứng trước / chưa phân bổ)</option>
                    {openItems.map(o => <option key={o.journalLineId} value={o.journalLineId}>{o.voucherNumber} · {formatDate(o.postingDate)} · còn {formatMoney(o.open)}</option>)}
                  </select>
                  {open?.pending.filter(p => p.journalLineId === l.settle && p.id !== voucher?.id).map(p => <div key={p.id} className="muted">Đã có {p.type === 'voucher' ? 'phiếu' : 'lệnh chi'} chưa ghi sổ {p.number} ({formatMoney(p.amount)}) cho khoản này. <button className="link" onClick={() => navStore.go?.(p.type === 'voucher' ? 'vouchers' : 'bank', undefined, { open: { type: p.type, id: p.id } })}>Mở {p.number}</button></div>)}</td>}
                <td><input aria-label="Diễn giải dòng" value={l.description} onChange={e => upd(i, { description: e.target.value })} /></td>
                <td><button aria-label="Xóa dòng" onClick={() => setLines(ls => ls.filter((_, j) => j !== i))}>✕</button></td>
              </tr>
            ))}
          </tbody>
        </table></div>
        <button style={{ marginTop: 8 }} title="Phím tắt Insert" onClick={addLine}>+ Thêm dòng</button>
        <PasteLines key={`${type}|${event}`} columns={pasteColumns} disabled={busy || (ev.needsPartner && !!partnerId && !openReady)} onUndo={() => setLines(undo.current)} onAdd={rows => { undo.current = lines
          setLines(ls => [...ls.filter(l => l.amount.trim() || l.counterAccountId || l.settle), ...rows.map(r => ({ ...blank(), amount: r.cells.amount.value, counterAccountId: r.cells.account?.value ?? '', settle: r.cells.item?.value ?? '', description: r.cells.note.value }))]) }} />
        {ev.needsPartner && openReady && openItems.some(o => !lines.some(l => l.settle === o.journalLineId)) && <button style={{ marginTop: 8, marginLeft: 8 }} onClick={() => setLines(ls => addOpenItems(ls, openItems, x => ({ ...blank(), ...x })))}>+ Thêm mọi khoản còn mở ({openItems.length})</button>}
        {problem && <div className="msg error">{problem}</div>}
        {!!open?.otherAccounts.length && <p className="muted">Đối tượng còn số mở ở tài khoản khác ({open.otherAccounts.map(o => `${o.accountCode}: ${formatMoney(o.open)}`).join('; ')}); nghiệp vụ này chỉ thanh toán được khoản ở {open.accountCode}.</p>}
        {recent.length > 0 && <><h3>Phiếu gần đây của {cashKind === 'Cash' ? 'quỹ' : 'tài khoản'} này</h3>
          <table className="grid"><thead><tr><th>Ngày</th><th>Số</th><th>Diễn giải</th><th className="num">Số tiền</th><th>Trạng thái</th></tr></thead><tbody>
            {recent.map(v => <tr key={v.id}><td>{formatDate(v.postingDate)}</td><td>{v.number}</td><td>{v.description}</td><td className="num">{formatMoney(v.totalDebit)}</td><td>{STATUS_VI[v.status]}</td></tr>)}
          </tbody></table></>}
        <p className="muted">Định khoản được sinh từ quy tắc đang hiệu lực cho nghiệp vụ đã chọn; số tiền thanh toán không được vượt số còn phải thu/trả của chứng từ.</p>
      </div>
    </>
  )
}
