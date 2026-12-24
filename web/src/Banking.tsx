import { PRODUCT_NAME } from './brand'
import { useCallback, useEffect, useState } from 'react'
import { get, post } from './api'
import { askForm, askText, askConfirm } from './ask'
import { AccountSelect, ErrorBox, ExportButton, FlowStrip, PartnerSelect, PrintedAt, DoneMsg } from './common'
import { useAction, useCatalog } from './hooks'
import { navStore } from './nav'
import { PrintCompany, PrintJob } from './print'
import { type Info, doneOf, voucherLink, type DoneOf } from './done'
import { useListIntent, useOpenTarget, focusRowProps } from './opentarget'
import { mergeById } from './mergeById'
import { addMoney, amountInWords, csvCell, formatDate, formatMoney, parseMoney, today } from './money'
import type { PartnerBank } from './BankAccounts'
import { useFresh, useResetOnChange } from './fresh'
import { useUnsavedGuard } from './unsaved'
import { notPreparer } from './approval'

interface PaymentOrder { id: string; rowVersion: number; number: string; bankAccountId: string; beneficiaryAccountNo: string | null; beneficiaryBank: string | null; beneficiaryName: string | null; partnerId: string; amount: string; requestedDate: string; description: string; status: string; executedDate: string | null; bankReference: string | null; voucherId: string | null }

interface TransferFile { rows: { id: string; number: string; beneficiaryName: string; beneficiaryAccountNo: string; beneficiaryBank: string; amount: string; description: string; exportNo: number }[]; total: string; copy: boolean }

const PO_STATUS: Record<string, string> = {
  Created: 'Đã lập', Approved: 'Đã duyệt', SentToBank: 'Đã gửi NH', ExecutedByBank: 'NH đã thực hiện', Posted: 'Đã hạch toán', Reconciled: 'Đã đối chiếu sao kê', Cancelled: 'Đã hủy',
}

export function BankingView() {
  const [tab, setTab] = useState<'orders' | 'recon'>(() => (navStore.intent?.tab === 'recon' ? 'recon' : 'orders'))
  return (
    <>
      <div className="toolbar">
        <h2>Ngân hàng</h2>
        <button className={tab === 'orders' ? 'primary' : ''} onClick={() => setTab('orders')}>Lệnh thanh toán</button>
        <button className={tab === 'recon' ? 'primary' : ''} onClick={() => setTab('recon')}>Sao kê &amp; đối chiếu</button>
      </div>
      {tab === 'orders' ? <PaymentOrders /> : <Reconciliation />}
    </>
  )
}

function PaymentOrders() {
  const { accounts, partners } = useCatalog()
  const openId = useOpenTarget('paymentOrder')
  const [only, setOnly] = useState(useListIntent())   // đúng các lệnh vừa lập, hoặc theo trạng thái
  const [pinned, setPinned] = useState<PaymentOrder | null>(null)   // lệnh được mở thẳng, kể cả khi nằm ngoài trang đầu
  const [list, setList] = useState<PaymentOrder[]>([])
  const [form, setForm] = useState({ bankAccountId: '', partnerId: '', amount: '', requestedDate: today(), description: '', beneficiaryAccountNo: '', beneficiaryBank: '', beneficiaryName: '' })
  const [info, setInfo] = useState<Info>(null)
  const [pbanks, setPbanks] = useState<PartnerBank[]>([])
  const [cbanks, setCbanks] = useState<{ accountId: string; bankName: string; accountNo: string; accountName: string }[]>([])
  const [picked, setPicked] = useState<Set<string>>(new Set())
  const [printing, setPrinting] = useState<PaymentOrder[] | null>(null)
  const { busy, error, setError, run } = useAction()
  const [paging, setPaging] = useState({ total: 0, hasMore: false })
  const pageUrl = useCallback((skip: number) => `/payment-orders/page?${new URLSearchParams({ ...(only?.ids ? { ids: only.ids.join(',') } : {}), ...(only?.status ? { status: only.status } : {}), skip: String(skip), take: '200' })}`, [only])
  const loadMore = () => run(async () => {
    const page = await get<{ items: PaymentOrder[]; total: number; hasMore: boolean }>(pageUrl(list.length))
    setList(l => mergeById(l, page.items)); setPaging({ total: page.total, hasMore: page.hasMore })
  })
  const load = useCallback(() => run(async () => {
    const page = await get<{ items: PaymentOrder[]; total: number; hasMore: boolean }>(pageUrl(0))
    setList(page.items); setPaging({ total: page.total, hasMore: page.hasMore })
    if (openId) setPinned((await get<{ items: PaymentOrder[] }>(`/payment-orders/page?ids=${openId}`)).items[0] ?? null)
    setPbanks(await get<PartnerBank[]>('/bank-accounts/partners').catch(() => []))
    setCbanks(await get<{ accountId: string; bankName: string; accountNo: string; accountName: string }[]>('/bank-accounts/company').catch(() => []))
  }), [run, pageUrl, openId])
  useEffect(() => { load() }, [load])
  const shown = pinned && !list.some(p => p.id === pinned.id) ? [pinned, ...list] : list
  const act = (fn: () => Promise<unknown>, msg: DoneOf) => run(async () => { const r = await fn(); setInfo(doneOf(msg, r)); await load() })
  const partnerName = (id: string) => partners.find(p => p.id === id)?.code ?? ''
  const payer = (p: PaymentOrder) => cbanks.find(c => c.accountId === p.bankAccountId)
  const chosen = shown.filter(p => picked.has(p.id))
  /** Chỉ lệnh đã duyệt (hoặc đã gửi, xuất lại thành bản sao) và đủ thông tin thụ hưởng mới vào được tệp chuyển tiền. */
  const transferable = (p: PaymentOrder) => ['Approved', 'SentToBank'].includes(p.status) && !!p.beneficiaryAccountNo && !!p.beneficiaryBank && !!p.beneficiaryName
  const blocked = chosen.filter(p => !transferable(p))
  /** Máy chủ kiểm lại cả lô ngay lúc xuất: có lệnh vừa bị hủy, đổi hoặc chưa duyệt thì không có tệp nào. */
  const transferFile = async () => {
    const f = await post<TransferFile>('/payment-orders/transfer-file', { items: chosen.map(p => ({ id: p.id, rowVersion: p.rowVersion })) })
    setInfo({ text: `Đã xuất tệp ${f.rows.length} lệnh, tổng ${formatMoney(f.total)}.${f.copy ? ' Đây là BẢN SAO: có lệnh đã nằm trong tệp xuất trước hoặc đã gửi ngân hàng, kiểm tra để không chuyển hai lần.' : ''} Trạng thái lệnh chưa đổi; nạp ngân hàng xong thì bấm "Đã gửi NH".` })
    return f
  }
  const csv = () => run(async () => {
    const f = await transferFile()
    const q = csvCell
    const body = ['STT;Số UNC;Tên người thụ hưởng;Số tài khoản;Ngân hàng;Số tiền;Nội dung'].concat(f.rows.map((p, i) => [i + 1, p.number, q(p.beneficiaryName), `'${p.beneficiaryAccountNo}`, q(p.beneficiaryBank), p.amount.replace('.', ','), q(p.description)].join(';')))
    const url = URL.createObjectURL(new Blob(['\ufeff' + body.join('\r\n')], { type: 'text/csv;charset=utf-8' }))
    const a = document.createElement('a'); a.href = url; a.download = `Chuyen_tien_${today()}${f.copy ? '_BAN_SAO' : ''}.csv`; a.click(); URL.revokeObjectURL(url)
  })
  /** In từ dữ liệu vừa đọc lại; lệnh đã đổi so với lúc chọn thì không in. */
  const printUnc = (orders: PaymentOrder[]) => run(async () => {
    const fresh: PaymentOrder[] = []
    for (let i = 0; i < orders.length; i += 100) fresh.push(...(await get<{ items: PaymentOrder[] }>(`/payment-orders/page?ids=${orders.slice(i, i + 100).map(p => p.id).join(',')}&take=200`)).items)
    const changed = orders.filter(p => fresh.find(x => x.id === p.id)?.rowVersion !== p.rowVersion)
    if (changed.length) { await load(); throw new Error(`Lệnh ${changed.map(p => p.number).join(', ')} đã thay đổi sau khi bạn chọn. Danh sách đã tải lại, hãy kiểm tra rồi in lại.`) }
    setPrinting(orders)
  })
  const confirmName = async (p: PaymentOrder) => {
    const name = await askText('Tên chủ tài khoản thụ hưởng', '', { note: `Lệnh ${p.number}: tài khoản ${p.beneficiaryAccountNo} tại ${p.beneficiaryBank}. Nhập đúng tên chủ tài khoản theo hồ sơ của người nhận tiền.` })
    if (name) act(() => post(`/payment-orders/${p.id}/beneficiary?rowVersion=${p.rowVersion}`, { name }), `Đã xác nhận người thụ hưởng của ${p.number}.`)
  }

  const bankOf = (b?: PartnerBank) => ({ beneficiaryAccountNo: b?.accountNo ?? '', beneficiaryBank: b ? (b.branch ? `${b.bankName} – ${b.branch}` : b.bankName) : '', beneficiaryName: b?.accountName ?? '' })
  const ownBanks = pbanks.filter(b => b.partnerId === form.partnerId && b.isActive !== false)
  /** Chọn đối tượng thì điền tài khoản thụ hưởng mặc định của đúng đối tượng đó; đổi đối tượng thì bỏ tài khoản của người cũ (kể cả khi đã sửa tay: số tài khoản không bao giờ đi theo người khác). */
  const pickPartner = (id: string) => setForm(f => {
    if (id === f.partnerId) return f
    const own = pbanks.filter(b => b.partnerId === id && b.isActive !== false), b = own.length === 1 ? own[0] : own.filter(x => x.isDefault).length === 1 ? own.find(x => x.isDefault) : undefined
    return { ...f, partnerId: id, ...bankOf(b) }
  })
  const create = () => {
    const amount = parseMoney(form.amount)
    if (!amount) { setError(new Error('Số tiền không hợp lệ.')); return }
    act(() => post('/payment-orders', { ...form, amount, settleJournalLineId: null, businessEvent: 'SUPPLIER_PAYMENT' }), (o: PaymentOrder) => { setForm(f => ({ ...f, partnerId: '', amount: '', description: '', beneficiaryAccountNo: '', beneficiaryBank: '', beneficiaryName: '' })); return `Đã lập lệnh thanh toán ${o.number}.` })
  }

  return (
    <>
      <FlowStrip steps={[
        { label: 'Lệnh thanh toán Nháp (từ chấp nhận thanh toán, hàng chờ trả lương hoặc lập tay)', journal: false, count: `${list.filter(o => o.status === 'Created').length} lệnh chờ duyệt` },
        { label: `Duyệt lệnh (${notPreparer()})`, journal: false, count: `${list.filter(o => o.status === 'Approved').length} lệnh chờ gửi ngân hàng` },
        { label: 'Gửi ngân hàng', journal: false, count: `${list.filter(o => o.status === 'SentToBank').length} lệnh chờ ngân hàng chi` },
        { label: 'Ngân hàng đã chi → lập chứng từ chi', journal: true, screen: 'vouchers', count: `${list.filter(o => o.status === 'ExecutedByBank').length} lệnh chờ ghi sổ` },
        { label: 'Đối chiếu sao kê', journal: false, count: `${list.filter(o => o.status === 'Posted').length} lệnh chờ đối chiếu` },
      ]} />
      <ErrorBox error={error} />
      {!error && <DoneMsg done={info} />}
      <div className="panel">
        <div className="form-row">
          <label>Tài khoản chi<AccountSelect accounts={accounts} value={form.bankAccountId} onChange={v => setForm(f => ({ ...f, bankAccountId: v }))} filter={a => a.cashKind === 'Bank'} /></label>
          <label>Nhà cung cấp<PartnerSelect partners={partners} value={form.partnerId} onChange={pickPartner} /></label>
          <label>Số tiền<input className="num" value={form.amount} onChange={e => setForm(f => ({ ...f, amount: e.target.value }))} onBlur={() => { const p = parseMoney(form.amount); if (p) setForm(f => ({ ...f, amount: formatMoney(p) })) }} /></label>
          <label>Ngày đề nghị<input type="date" value={form.requestedDate} onChange={e => setForm(f => ({ ...f, requestedDate: e.target.value }))} /></label>
          {ownBanks.length > 1 && <label>Tài khoản đã khai<select aria-label="Tài khoản thụ hưởng đã khai" value={ownBanks.find(b => b.accountNo === form.beneficiaryAccountNo && bankOf(b).beneficiaryBank === form.beneficiaryBank)?.id ?? ''} onChange={e => setForm(f => ({ ...f, ...bankOf(ownBanks.find(b => b.id === e.target.value)) }))}>
            <option value="">— chọn tài khoản nhận tiền —</option>{ownBanks.map(b => <option key={b.id} value={b.id}>{b.accountNo} · {b.bankName} · {b.accountName}</option>)}</select></label>}
          <label>Số TK thụ hưởng<input value={form.beneficiaryAccountNo} onChange={e => setForm(f => ({ ...f, beneficiaryAccountNo: e.target.value, beneficiaryName: '' }))} /></label>
          <label>Ngân hàng thụ hưởng<input value={form.beneficiaryBank} onChange={e => setForm(f => ({ ...f, beneficiaryBank: e.target.value, beneficiaryName: '' }))} /></label>
          <label>Tên chủ tài khoản<input value={form.beneficiaryName} onChange={e => setForm(f => ({ ...f, beneficiaryName: e.target.value }))} /></label>
          <label style={{ flex: 1, minWidth: 220 }}>Nội dung<input value={form.description} onChange={e => setForm(f => ({ ...f, description: e.target.value }))} /></label>
          <button className="primary" onClick={create} disabled={busy} style={{ alignSelf: 'flex-end' }}>Lập lệnh</button>
        </div>
      </div>
      {only && <div className="toolbar"><span>Đang lọc: {only.ids ? `${only.ids.length} lệnh vừa lập` : (only.status ?? '').split(',').map(s => PO_STATUS[s] ?? s).join(', ')}</span><button onClick={() => setOnly(undefined)}>Hiện mọi lệnh</button></div>}
      <div className="toolbar">
        <span className="muted">Đã chọn {chosen.length} lệnh · {formatMoney(addMoney(chosen.map(p => p.amount)))}</span>
        {blocked.length > 0 && <span className="muted" style={{ color: 'var(--danger)' }}>Chưa đưa vào tệp chuyển tiền được: {blocked.map(p => p.number).join(', ')} (chưa duyệt, đã chi, hoặc thiếu tài khoản / tên người thụ hưởng)</span>}
        <ExportButton fileName={`Chuyen_tien_${today()}`} sheet="Chuyển tiền" disabled={chosen.length === 0 || blocked.length > 0}
          fetchRows={async () => (await transferFile()).rows.map((p, i) => [String(i + 1), p.number, p.beneficiaryName, p.beneficiaryAccountNo, p.beneficiaryBank, p.amount, p.description])}
          columns={[{ header: 'STT', width: 6 }, { header: 'Số UNC', width: 16 }, { header: 'Tên người thụ hưởng', width: 34 }, { header: 'Số tài khoản', width: 20 }, { header: 'Ngân hàng', width: 28 }, { header: 'Số tiền', numeric: true, width: 18 }, { header: 'Nội dung', width: 40 }]}
          rows={chosen.map((p, i) => [String(i + 1), p.number, p.beneficiaryName, p.beneficiaryAccountNo, p.beneficiaryBank, p.amount, p.description])} />
        <button disabled={busy || chosen.length === 0 || blocked.length > 0} onClick={csv} title="CSV UTF-8, dấu ; ngăn cột — để nạp vào ngân hàng điện tử (mẫu từng ngân hàng khác nhau: đối chiếu trước khi nạp)">Xuất CSV</button>
        <button disabled={chosen.length === 0} onClick={() => printUnc(chosen)}>In UNC đã chọn</button>
      </div>
      <div className="scroll">
        <table className="grid">
          <thead><tr><th /><th>Số</th><th>Ngày</th><th>NCC</th><th>Tài khoản thụ hưởng</th><th>Nội dung</th><th className="num">Số tiền</th><th>Trạng thái</th><th>Mã GD NH</th><th>Thao tác</th></tr></thead>
          <tbody>{shown.map(p => (
            <tr key={p.id} {...focusRowProps(p.id, openId)}>
              <td><input type="checkbox" aria-label={`Chọn ${p.number}`} disabled={p.status === 'Cancelled'} checked={picked.has(p.id)} onChange={e => setPicked(s => { const n = new Set(s); if (e.target.checked) n.add(p.id); else n.delete(p.id); return n })} /></td>
              <td>{p.number}</td><td>{formatDate(p.requestedDate)}</td><td>{partnerName(p.partnerId)}</td>
              <td>{p.beneficiaryAccountNo ? <>{p.beneficiaryAccountNo}<div className="muted">{p.beneficiaryBank}</div>{p.beneficiaryName ? <div className="muted">{p.beneficiaryName}</div> : ['Created', 'Approved'].includes(p.status) && <button className="link" disabled={busy} onClick={() => confirmName(p)}>Xác nhận tên chủ tài khoản</button>}</> : <span className="muted" title="Khai báo ở Danh mục đối tượng › Ngân hàng">chưa có</span>}</td><td>{p.description}</td>
              <td className="num">{formatMoney(p.amount)}</td><td><span className="badge">{PO_STATUS[p.status] ?? p.status}</span></td><td>{p.bankReference}</td>
              <td style={{ display: 'flex', gap: 4 }}>
                {p.status === 'Created' && <button disabled={busy} onClick={() => act(() => post(`/payment-orders/${p.id}/approve?rowVersion=${p.rowVersion}`), `Đã duyệt ${p.number}.`)}>Duyệt</button>}
                {p.status === 'Approved' && <button disabled={busy} onClick={() => act(() => post(`/payment-orders/${p.id}/send`), `Đã ghi nhận gửi ngân hàng ${p.number}.`)}>Đã gửi NH</button>}
                {p.status === 'SentToBank' && <button onClick={async () => {
                  const a = await askForm({ title: `Ngân hàng đã thực hiện ${p.number}`, note: `${formatMoney(p.amount)} cho ${p.beneficiaryName ?? partnerName(p.partnerId)}`, fields: [{ key: 'ref', label: 'Mã giao dịch ngân hàng' }, { key: 'date', label: 'Ngày ngân hàng thực hiện', type: 'date', initial: today() }] })
                  if (a) act(() => post(`/payment-orders/${p.id}/execute`, { executedDate: a.date, bankReference: a.ref }),
                    (r: { voucher: { id: string; number: string } }) => ({ text: `Đã ghi nhận ngân hàng thực hiện ${p.number}; đã tạo báo Nợ ${r.voucher.number} (Nháp) — duyệt và ghi sổ ở màn hình Chứng từ.`, links: [voucherLink(r.voucher.id, r.voucher.number)] }))
                }}>NH đã thực hiện</button>}
                {p.status === 'ExecutedByBank' && <button disabled={busy} onClick={() => act(() => post(`/payment-orders/${p.id}/recreate-voucher`), (v: { id: string; number: string }) => ({ text: `Đã lập lại chứng từ hạch toán ${v.number}.`, links: [voucherLink(v.id, v.number)] }))}>Lập lại chứng từ</button>}
                {p.voucherId && <button className="link" onClick={() => navStore.go?.('vouchers', undefined, { open: { type: 'voucher', id: p.voucherId! } })}>Mở chứng từ</button>}
                {p.status !== 'Cancelled' && <button onClick={() => printUnc([p])}>In UNC</button>}
                {['Created', 'Approved', 'SentToBank'].includes(p.status) && <button className="danger" onClick={async () => {
                  const reason = await askText('Lý do hủy lệnh:'); if (reason) act(() => post(`/payment-orders/${p.id}/cancel?rowVersion=${p.rowVersion}`, { reason }), `Đã hủy ${p.number}.`)
                }}>Hủy</button>}
              </td>
            </tr>))}
            {paging.hasMore && <tr><td colSpan={10}><span className="muted">Đã tải {list.length}/{paging.total} lệnh (mới nhất trước). </span><button disabled={busy} onClick={loadMore}>Tải thêm</button></td></tr>}
            {list.length === 0 && <tr><td colSpan={10} className="muted">Chưa có lệnh thanh toán.</td></tr>}
          </tbody>
        </table>
      </div>
      {printing && <UncPrint orders={printing} payer={payer} partnerName={id => partners.find(p => p.id === id)?.name ?? ''} onDone={() => setPrinting(null)} />}
    </>
  )
}

/** Ủy nhiệm chi: mỗi lệnh một trang, đủ bên chi, bên thụ hưởng, số tiền bằng số và bằng chữ, nội dung, chữ ký. */
function UncPrint({ orders, payer, partnerName, onDone }: { orders: PaymentOrder[]; payer: (p: PaymentOrder) => { bankName: string; accountNo: string; accountName: string } | undefined; partnerName: (id: string) => string; onDone: () => void }) {
  return (
    <PrintJob onDone={onDone}>
      {orders.map(p => {
        const pay = payer(p)
        return <div key={p.id} style={{ pageBreakAfter: 'always' }}>
          <div><b>{pay?.accountName || <PrintCompany />}</b></div>
          <h1>ỦY NHIỆM CHI</h1>
          <div className="center">Số: <b>{p.number}</b> · Ngày {formatDate(p.requestedDate)}</div>
          {['Created', 'SentToBank', 'ExecutedByBank', 'Posted', 'Reconciled'].includes(p.status) && <div className="center"><span className="stamp">{p.status === 'Created' ? 'BẢN NHÁP — CHƯA DUYỆT, KHÔNG NỘP NGÂN HÀNG' : 'BẢN SAO — LỆNH ĐÃ GỬI NGÂN HÀNG'}</span></div>}
          <table>
            <tbody>
              <tr><td><b>Đơn vị trả tiền</b></td><td>{pay?.accountName || <PrintCompany />}</td></tr>
              <tr><td><b>Số tài khoản</b></td><td>{pay?.accountNo ?? '………………………………'}</td></tr>
              <tr><td><b>Tại ngân hàng</b></td><td>{pay?.bankName ?? '………………………………'}</td></tr>
              <tr><td><b>Đơn vị nhận tiền</b></td><td>{p.beneficiaryName ?? `${partnerName(p.partnerId)} (chưa xác nhận tên chủ tài khoản)`}</td></tr>
              <tr><td><b>Số tài khoản</b></td><td>{p.beneficiaryAccountNo ?? '………………………………'}</td></tr>
              <tr><td><b>Tại ngân hàng</b></td><td>{p.beneficiaryBank ?? '………………………………'}</td></tr>
              <tr><td><b>Số tiền bằng số</b></td><td className="num"><b>{formatMoney(p.amount)}</b> đồng</td></tr>
              <tr><td><b>Số tiền bằng chữ</b></td><td><i>{amountInWords(p.amount)}</i></td></tr>
              <tr><td><b>Nội dung</b></td><td>{p.description}</td></tr>
            </tbody>
          </table>
          <div className="signs"><div><b>Người lập</b><br /><i>(Ký, họ tên)</i></div><div><b>Kế toán trưởng</b><br /><i>(Ký, họ tên)</i></div><div><b>Chủ tài khoản</b><br /><i>(Ký, họ tên, đóng dấu)</i></div></div>
          <div className="foot">Mẫu in nội bộ {PRODUCT_NAME} — chưa đối chiếu với mẫu ủy nhiệm chi của ngân hàng [CẦN XÁC MINH]. In lúc <PrintedAt />.</div>
        </div>
      })}
    </PrintJob>
  )
}

interface Candidate { journalLineId: string; voucherNumber: string; postingDate: string; amount: string; score: number }
/** Dòng sao kê không có mã giao dịch được hệ thống gán mã "AUTO-…": hiển thị là chưa có mã. */
const refText = (r: string) => (r.startsWith('AUTO-') ? '(không có mã)' : r)

interface StatementOnly { id: string; transactionDate: string; amount: string; bankReference: string; description: string; status: string; candidates: Candidate[] }
interface BookOnly { journalLineId: string; voucherNumber: string; postingDate: string; signedAmount: string; description: string | null }
interface Statement { id: string; fromDate: string; toDate: string; closingBalance: string; sourceName: string; importedAt: string; lines: number; openLines: number }
interface Report { bookBalance: string; statementBalance: string | null; statementOnly: StatementOnly[]; bookOnly: BookOnly[]; unexplainedDifference: string | null }
interface Match { id: string; origin: string; score: number; transactionDate: string; amount: string; bankReference: string; voucherNumber: string }

/** "yyyy-mm-dd;-12.000.000;REF;nội dung" → signed canonical amount; null when invalid. */
function parseSigned(s: string): string | null {
  const t = s.trim()
  const neg = t.startsWith('-')
  const p = parseMoney(neg ? t.slice(1) : t)
  return p == null ? null : (neg ? '-' + p : p)
}

function Reconciliation() {
  const { accounts } = useCatalog()
  const [bankAccountId, setBankAccountId] = useState('')
  const list0 = useListIntent()
  const [asOf, setAsOf] = useState(list0?.to ?? today())
  const [csv, setCsv] = useState('')
  const [hdr, setHdr] = useState({ fromDate: today().slice(0, 8) + '01', toDate: today(), opening: '0', closing: '0', sourceName: 'sao-ke.csv' })
  const key = `${bankAccountId}|${asOf}`
  const { value: view, ready, load: fetchView } = useFresh<{ report: Report; matches: Match[] }>(key)
  const report = view?.report ?? null, matches = view?.matches ?? []
  const [info, setInfo] = useState<Info>(null)
  const [draft, setDraft] = useState<{ lineId: string; accountId: string; description: string; reason: string } | null>(null)
  const { busy, error, setError, run } = useAction()
  const [imported, setImported] = useState<{ id: string; name: string; lines: number } | null>(null)   // sao kê đã nhập nhưng chưa tự khớp xong
  useResetOnChange(key, () => { setDraft(null); setInfo(null) })
  useResetOnChange(bankAccountId, () => setImported(null))
  useUnsavedGuard(!!csv.trim() || !!draft)
  // Đổi tài khoản khi còn sao kê đang nhập: nội dung đó thuộc tài khoản cũ, phải được bỏ (có xác nhận), không để nạp nhầm sang tài khoản mới.
  const changeAccount = async (id: string) => {
    if (id === bankAccountId) return
    if ((csv.trim() || draft) && !await askConfirm('Đổi tài khoản ngân hàng?', 'Sao kê hoặc chứng từ đang nhập thuộc tài khoản hiện tại và sẽ bị bỏ khi đổi tài khoản.', 'Đổi tài khoản', true)) return
    setCsv(''); setHdr(h => ({ ...h, opening: '0', closing: '0', sourceName: 'sao-ke.csv' })); setBankAccountId(id)
  }

  const load = () => run(() => fetchView(async () => ({
    report: await get<Report>(`/reports/bank-reconciliation?bankAccountId=${bankAccountId}&asOf=${asOf}`),
    matches: await get<Match[]>(`/bank-reconciliation/matches?bankAccountId=${bankAccountId}`),
  })))

  const { value: statements, load: fetchStatements } = useFresh<Statement[]>(bankAccountId)
  const loadStatements = useCallback(async () => { if (bankAccountId) await fetchStatements(() => get<Statement[]>(`/bank-statements?bankAccountId=${bankAccountId}`)) }, [bankAccountId, fetchStatements])
  useEffect(() => { loadStatements().catch(setError) }, [loadStatements, setError])

  const importCsv = () => run(async () => {
    const lines = csv.split(/\r?\n/).map(l => l.trim()).filter(Boolean).map((l, i) => {
      const [transactionDate, amount, bankReference, ...desc] = l.split(';')
      const a = parseSigned(amount ?? '')
      if (!/^\d{4}-\d{2}-\d{2}$/.test(transactionDate ?? '') || !a) throw new Error(`Dòng ${i + 1} sai định dạng: ngày;số tiền;mã GD (có thể bỏ trống);nội dung`)
      return { transactionDate, amount: a, bankReference: (bankReference ?? '').trim(), description: desc.join(';').trim() }
    })
    const opening = parseSigned(hdr.opening), closing = parseSigned(hdr.closing)
    if (!opening || !closing) { setError(new Error('Số dư đầu/cuối không hợp lệ.')); return }
    const sum = addMoney([opening, ...lines.map(l => l.amount)])
    if (sum !== closing) { setError(new Error(`Số dư đầu + phát sinh = ${formatMoney(sum)} khác số dư cuối ${formatMoney(closing)}.`)); return }
    // Hai bước tách rời: nhập xong là sao kê đã nằm trong sổ. Bỏ nội dung đang nhập ngay lúc đó, để tự khớp có lỗi thì chỉ chạy lại tự khớp trên đúng sao kê này, không nhập lại tệp.
    const st = await post<{ id: string }>('/bank-statements', { bankAccountId, fromDate: hdr.fromDate, toDate: hdr.toDate, openingBalance: opening, closingBalance: closing, sourceName: hdr.sourceName, sourceContent: csv, lines })
    setCsv(''); setImported({ id: st.id, name: hdr.sourceName, lines: lines.length })
    await loadStatements()
    await matchStatement(st.id, `Đã nhập ${lines.length} giao dịch. `)
  })
  const matchStatement = async (id: string, before = '') => {
    let r: { matched: number; pending: number; unmatched: number }
    try { r = await post(`/bank-statements/${id}/auto-match`) } catch (e) {
      throw new Error(`${before}Chưa tự khớp được: ${e instanceof Error ? e.message : String(e)} Sao kê đã được lưu, không cần nhập lại; bấm “Chạy lại tự khớp” ở danh sách sao kê đã nhập.`)
    }
    setImported(null)
    setInfo(`${before}Tự khớp ${r.matched}, chờ xác nhận ${r.pending}, chưa khớp ${r.unmatched}.`)
    await loadStatements(); await load()
  }

  return (
    <>
      <ErrorBox error={error} />
      {!error && <DoneMsg done={info} />}
      <div className="toolbar">
        <label>Tài khoản ngân hàng<AccountSelect accounts={accounts} value={bankAccountId} onChange={changeAccount} filter={a => a.cashKind === 'Bank'} /></label>
        <label>Đến ngày<input type="date" value={asOf} onChange={e => setAsOf(e.target.value)} /></label>
        <button className="primary" onClick={load} disabled={busy || !bankAccountId}>Xem đối chiếu</button>
      </div>
      <details className="panel">
        <summary>Nhập sao kê (CSV: <code>yyyy-mm-dd;số tiền (+ vào / − ra);mã GD (bỏ trống nếu ngân hàng không có);nội dung</code>)</summary>
        <div className="form-row" style={{ marginTop: 8 }}>
          <label>Từ ngày<input type="date" value={hdr.fromDate} onChange={e => setHdr(h => ({ ...h, fromDate: e.target.value }))} /></label>
          <label>Đến ngày<input type="date" value={hdr.toDate} onChange={e => setHdr(h => ({ ...h, toDate: e.target.value }))} /></label>
          <label>Số dư đầu<input className="num" value={hdr.opening} onChange={e => setHdr(h => ({ ...h, opening: e.target.value }))} /></label>
          <label>Số dư cuối<input className="num" value={hdr.closing} onChange={e => setHdr(h => ({ ...h, closing: e.target.value }))} /></label>
          <label>Tên file<input value={hdr.sourceName} onChange={e => setHdr(h => ({ ...h, sourceName: e.target.value }))} /></label>
        </div>
        <textarea aria-label="Nội dung sao kê" rows={6} style={{ width: '100%' }} value={csv} onChange={e => setCsv(e.target.value)} placeholder="2026-03-06;-12.000.000;FT26065ABC123;TT hoa don" />
        <button className="primary" onClick={importCsv} disabled={busy || !bankAccountId || !csv.trim()}>Nhập &amp; tự khớp</button>
      </details>
      {statements && statements.length > 0 && <details className="panel" open={!!imported}>
        <summary>Sao kê đã nhập ({statements.length})</summary>
        <div className="scroll"><table className="grid"><thead><tr><th>Từ ngày</th><th>Đến ngày</th><th>Tệp</th><th className="num">Số giao dịch</th><th className="num">Chưa khớp</th><th className="num">Số dư cuối</th><th /></tr></thead>
          <tbody>{statements.map(s => <tr key={s.id} className={s.id === imported?.id ? 'focus-row' : undefined}><td>{formatDate(s.fromDate)}</td><td>{formatDate(s.toDate)}</td><td>{s.sourceName}</td><td className="num">{s.lines}</td><td className="num">{s.openLines}</td><td className="num">{formatMoney(s.closingBalance)}</td>
            <td>{s.openLines > 0 && <button disabled={busy} onClick={() => run(() => matchStatement(s.id))}>Chạy lại tự khớp</button>}</td></tr>)}</tbody></table></div>
      </details>}
      {report && (
        <>
          <div className={`msg ${report.unexplainedDifference === '0' ? 'ok' : 'error'}`}>
            Số dư sổ: <strong>{formatMoney(report.bookBalance)}</strong> · Số dư sao kê: <strong>{report.statementBalance == null ? 'chưa có sao kê' : formatMoney(report.statementBalance)}</strong>
            {report.unexplainedDifference != null && <> · Chênh lệch chưa giải thích: <strong>{formatMoney(report.unexplainedDifference)}</strong></>}
          </div>
          <div className="panel">
            <strong>Giao dịch chỉ có trên sao kê ({report.statementOnly.length})</strong>
            <table className="grid">
              <thead><tr><th>Ngày</th><th>Mã GD</th><th>Nội dung</th><th className="num">Số tiền</th><th>Trạng thái / ứng viên</th></tr></thead>
              <tbody>{report.statementOnly.map(l => (
                <tr key={l.id}><td>{formatDate(l.transactionDate)}</td><td>{refText(l.bankReference)}</td><td>{l.description}</td><td className="num">{formatMoney(l.amount)}</td>
                  <td>{l.status === 'Matched' ? <span className="muted">Đã khớp với bút toán ghi sổ sau ngày báo cáo</span> : <>{l.candidates.length === 0 ? <span className="muted">Chưa có bút toán tương ứng </span> : l.candidates.map(c => (
                    <button key={c.journalLineId} disabled={busy || !ready} onClick={() => run(async () => { await post('/bank-reconciliation/confirm', { statementLineId: l.id, journalLineId: c.journalLineId }); await load() })}>
                      Khớp {c.voucherNumber} ({formatDate(c.postingDate)}, điểm {c.score})</button>))}
                    <button disabled={busy || !ready} onClick={() => run(async () => {
                      const s = await get<{ accountId: string | null; reason: string }>(`/bank-statement-lines/${l.id}/suggestion`)
                      setDraft({ lineId: l.id, accountId: s.accountId ?? '', description: l.description, reason: s.reason })
                    })}>Tạo chứng từ</button>
                    {draft?.lineId === l.id && <div className="form-row" style={{ marginTop: 6 }}>
                      <span className="muted">{draft.reason}</span>
                      <label>TK đối ứng<AccountSelect accounts={accounts} value={draft.accountId} onChange={id => setDraft(d => d && { ...d, accountId: id })} filter={a => a.id !== bankAccountId && !a.requiresPartner} /></label>
                      <label>Diễn giải<input value={draft.description} onChange={e => setDraft(d => d && { ...d, description: e.target.value })} /></label>
                      <button className="primary" disabled={busy || !ready || !draft.accountId} onClick={() => run(async () => {
                        const v = await post<{ id: string; number: string }>(`/bank-statement-lines/${l.id}/voucher`, { counterAccountId: draft.accountId, description: draft.description || null })
                        setDraft(null); setInfo({ text: `Đã tạo chứng từ nháp ${v.number}. Gửi duyệt, ghi sổ ở màn hình Chứng từ, rồi bấm Xem đối chiếu và Khớp.`, links: [voucherLink(v.id, v.number)] })
                      })}>Tạo nháp</button>
                      <button onClick={() => setDraft(null)}>Hủy</button></div>}</>}</td></tr>))}
              </tbody>
            </table>
          </div>
          <div className="panel">
            <strong>Bút toán chỉ có trên sổ ({report.bookOnly.length})</strong>
            <table className="grid">
              <thead><tr><th>Ngày</th><th>Số CT</th><th>Diễn giải</th><th className="num">Số tiền</th></tr></thead>
              <tbody>{report.bookOnly.map(b => <tr key={b.journalLineId}><td>{formatDate(b.postingDate)}</td><td>{b.voucherNumber}</td><td>{b.description}</td><td className="num">{formatMoney(b.signedAmount)}</td></tr>)}</tbody>
            </table>
          </div>
          <div className="panel">
            <strong>Đã đối chiếu của tài khoản, mọi ngày ({matches.length})</strong> <span className="muted">danh sách này không giới hạn theo “Đến ngày”; các số dư và hai bảng trên tính đến {formatDate(asOf)}</span>
            <div className="scroll"><table className="grid">
              <thead><tr><th>Ngày</th><th>Mã GD</th><th>Số CT</th><th className="num">Số tiền</th><th>Cách khớp</th><th /></tr></thead>
              <tbody>{matches.map(m => (
                <tr key={m.id}><td>{formatDate(m.transactionDate)}</td><td>{refText(m.bankReference)}</td><td>{m.voucherNumber}</td><td className="num">{formatMoney(m.amount)}</td>
                  <td>{m.origin === 'Auto' ? `Tự động (điểm ${m.score})` : 'Thủ công'}</td>
                  <td><button className="danger" disabled={busy || !ready} onClick={async () => { const reason = await askText('Lý do hủy đối chiếu:'); if (reason) run(async () => { await post(`/bank-reconciliation/${m.id}/unmatch`, { reason }); await load() }) }}>Hủy khớp</button></td></tr>))}
              </tbody>
            </table></div>
          </div>
        </>
      )}
    </>
  )
}
