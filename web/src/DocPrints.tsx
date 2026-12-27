import type { Voucher } from './api'
import { TYPE_VI, STATUS_VI } from './labels'
import { FormButton } from './FormPrint'
import { FormDoc } from './FormDoc'
import { cashFill, expenseFill, stockFill, paymentRequestFill, type CashFacts } from './formfill'
import { addMoney, amountInWords, formatDate, formatMoney } from './money'
import { PrintJob } from './print'
import { functionalUnit, loadPrint, longDate, type PrintData } from './printdata'
import { PrintDoc } from './printdoc'
import { moneyUnit, type PrintSigner } from './printlayout'

const SIGN = 'Ký, họ tên', STAMP = 'Ký, họ tên, đóng dấu', DOTS = '…………………………………………'
const s = (title: string, note = SIGN): PrintSigner => ({ title, note })
const CASH_FORMS: Record<string, { title: string; receipt: boolean; /** Mẫu Phụ lục I; phiếu báo ngân hàng không có mẫu. */ no: string | null }> = {
  CR: { title: 'PHIẾU THU', receipt: true, no: '01-TT' }, CP: { title: 'PHIẾU CHI', receipt: false, no: '02-TT' },
  BR: { title: 'PHIẾU THU (BÁO CÓ NGÂN HÀNG)', receipt: true, no: null }, BP: { title: 'PHIẾU CHI (BÁO NỢ NGÂN HÀNG)', receipt: false, no: null },
}
const NOTE = 'Thông tư 99/2025/TT-BTC không có mẫu riêng cho chứng từ này'
const notPosted = (status: string, label: string | undefined) => (status === 'Posted' ? undefined : status === 'Reversed' ? 'ĐÃ BỊ ĐẢO' : `${(label ?? status).toUpperCase()}, CHƯA GHI SỔ`)

/** Phiếu thu, chi, báo Có, báo Nợ và phiếu kế toán. Số tiền trên phiếu thu, chi là tiền thật vào ra, không phải tổng Nợ. */
export function VoucherPrint({ voucher: v, onDone }: { voucher: Voucher; onDone: () => void }) {
  return <PrintJob onDone={onDone} load={() => loadPrint('voucher', v.id)} label={`${TYPE_VI[v.voucherType] ?? 'Chứng từ'} ${v.number}`}>{d => {
    const form = CASH_FORMS[v.voucherType]
    // Tiền đi ngược chiều của loại phiếu (bút toán đảo) thì in dạng phiếu kế toán, không gọi là phiếu thu hay chi.
    if (!form || !d.money || d.money.inward !== form.receipt) return <JournalForm v={v} d={d} />
    if (!form.no) return <CashForm v={v} d={d} form={form} money={d.money} />
    const fill = cashFill(v, cashFacts(v, d, d.money), form.receipt)
    return <FormDoc no={form.no} data={d} fill={fill} stamp={notPosted(v.status, STATUS_VI[v.status])} extra={fill.warn && <p><i>{fill.warn}</i></p>} />
  }}</PrintJob>
}

function cashFacts(v: Voucher, d: PrintData, money: NonNullable<PrintData['money']>): CashFacts {
  const isCash = (id: string) => (v.mainAccountId ? id === v.mainAccountId : !!d.facts.accounts[id]?.cash)
  const codes = (cash: boolean) => [...new Set(v.lines.filter(l => isCash(l.accountId) === cash).map(l => d.facts.accounts[l.accountId]?.code ?? '').filter(Boolean))]
  const partnerId = v.partnerId ?? v.lines.find(l => l.partnerId)?.partnerId, p = partnerId ? d.facts.partners[partnerId] : undefined
  return { amount: money.amount, unit: functionalUnit(d), mainCodes: codes(true), otherCodes: codes(false), who: v.counterpartyName || p?.name || null, address: v.counterpartyUnit || p?.address || null, attached: d.attachedCount,
    foreign: money.currency && money.foreignAmount ? { amount: money.foreignAmount, currency: money.currency, unit: moneyUnit(money.currency, money.currencyName), rate: money.rate } : null }
}

/** Biên lai thu tiền của phiếu thu; bảng kê chi tiền của phiếu chi. */
export function CashExtraPrint({ voucher: v }: { voucher: Voucher }) {
  const form = CASH_FORMS[v.voucherType], stamp = notPosted(v.status, STATUS_VI[v.status])
  if (!form?.no) return null
  const load = async () => {
    const d = await loadPrint('voucher', v.id)
    if (!d.money || d.money.inward !== form.receipt) throw new Error('tiền đi ngược chiều của loại phiếu, mẫu này không dùng được')
    const f = cashFacts(v, d, d.money)
    if (form.receipt) return { ...cashFill(v, f, true), stamp }
    return { ...expenseFill(v, v.lines.map(l => ({ side: l.side, amount: l.amount, cash: v.mainAccountId ? l.accountId === v.mainAccountId : !!d.facts.accounts[l.accountId]?.cash, description: l.description })), f.who, f.unit, f.attached), stamp }
  }
  return <FormButton no={form.receipt ? '06-TT' : '09-TT'} date={v.voucherDate} label={form.receipt ? 'In biên lai thu tiền' : 'In bảng kê chi tiền'} load={load} />
}

function CashForm({ v, d, form, money }: { v: Voucher; d: PrintData; form: (typeof CASH_FORMS)[string]; money: NonNullable<PrintData['money']> }) {
  const code = (id: string) => d.facts.accounts[id]?.code ?? ''
  const isCash = (id: string) => (v.mainAccountId ? id === v.mainAccountId : d.facts.accounts[id]?.cash)
  const codes = (cash: boolean) => [...new Set(v.lines.filter(l => !!isCash(l.accountId) === cash).map(l => code(l.accountId)).filter(Boolean))].join(', ')
  const partnerId = v.partnerId ?? v.lines.find(l => l.partnerId)?.partnerId
  const p = partnerId ? d.facts.partners[partnerId] : undefined
  const who = form.receipt ? 'nộp' : 'nhận', foreign = money.currency && money.foreignAmount
  return <PrintDoc data={d} title={form.title} note={NOTE} stamp={notPosted(v.status, STATUS_VI[v.status])}
    signers={[s('Giám đốc', STAMP), s('Kế toán trưởng'), s('Người lập phiếu'), s(`Người ${who} tiền`)]}
    sub={<><div className="center">{longDate(v.voucherDate)} · Số: <b>{v.number}</b>{v.postingDate !== v.voucherDate ? ` · Ghi sổ ngày ${formatDate(v.postingDate)}` : ''}</div>
      <div className="center">{form.receipt ? 'Nợ' : 'Có'}: {codes(true)} · {form.receipt ? 'Có' : 'Nợ'}: {codes(false)}</div></>}>
    <p>Họ và tên người {who} tiền: <b>{v.counterpartyName || p?.name || DOTS}</b></p>
    <p>Đơn vị, địa chỉ: {v.counterpartyUnit || p?.address || DOTS}{p?.taxCode ? ` · Mã số thuế: ${p.taxCode}` : ''}</p>
    <p>Lý do {form.receipt ? 'nộp' : 'chi'}: {v.description}</p>
    {foreign
      ? <><p>Số tiền: <b>{formatMoney(money.foreignAmount)} {money.currency}</b></p>
        <p>Bằng chữ: <i>{amountInWords(money.foreignAmount!, moneyUnit(money.currency!, money.currencyName))}</i></p>
        <p>Quy đổi: <b>{formatMoney(money.amount)}</b> {functionalUnit(d)}{money.rate ? `, tỷ giá ${formatMoney(money.rate)}` : ''}</p></>
      : <><p>Số tiền: <b>{formatMoney(money.amount)}</b> {functionalUnit(d)}</p><p>Bằng chữ: <i>{amountInWords(money.amount, functionalUnit(d))}</i></p></>}
    <p>Kèm theo: {d.attachedCount ?? '…………'} chứng từ gốc.</p>
  </PrintDoc>
}

/** Chứng từ đi qua quỹ hoặc tài khoản tiền: tiền thật vào ra có thể khác tổng Nợ (phí, chiết khấu, chênh lệch tỷ giá). */
function MoneyLine({ d, money }: { d: PrintData; money: NonNullable<PrintData['money']> }) {
  const what = money.inward ? 'Tiền thực thu' : 'Tiền thực chi', own = functionalUnit(d)
  return money.currency && money.foreignAmount
    ? <p>{what}: <b>{formatMoney(money.foreignAmount)} {money.currency}</b> (<i>{amountInWords(money.foreignAmount, moneyUnit(money.currency, money.currencyName))}</i>), quy đổi <b>{formatMoney(money.amount)}</b> {own}{money.rate ? `, tỷ giá ${formatMoney(money.rate)}` : ''}</p>
    : <p>{what}: <b>{formatMoney(money.amount)}</b> {own} (<i>{amountInWords(money.amount, own)}</i>)</p>
}

function JournalForm({ v, d }: { v: Voucher; d: PrintData }) {
  const code = (id: string) => d.facts.accounts[id]?.code ?? ''
  const foreign = v.lines.some(l => l.foreignCurrency), partners = v.lines.some(l => l.partnerId)
  return <PrintDoc data={d} title={(TYPE_VI[v.voucherType] ?? 'Chứng từ kế toán').toUpperCase()} note={NOTE} stamp={notPosted(v.status, STATUS_VI[v.status])}
    signers={[s('Người lập'), s('Kế toán trưởng'), s('Giám đốc', STAMP)]}
    sub={<div className="center">Số: <b>{v.number}</b> · Ngày chứng từ {formatDate(v.voucherDate)} · Ngày ghi sổ {formatDate(v.postingDate)}</div>}>
    <p>Nội dung: {v.description}</p>
    <div className="unit">Đơn vị tính: {functionalUnit(d)}</div>
    <table>
      <thead><tr><th>STT</th><th>Diễn giải</th><th>TK Nợ</th><th>TK Có</th>{partners && <th>Đối tượng</th>}{foreign && <th>Nguyên tệ</th>}<th>Số tiền</th></tr></thead>
      <tbody>{v.lines.map(l => {
        const p = l.partnerId ? d.facts.partners[l.partnerId] : undefined
        return <tr key={l.lineNo}><td className="center">{l.lineNo}</td><td className="text">{l.description ?? v.description}</td><td>{l.side === 'D' ? code(l.accountId) : ''}</td><td>{l.side === 'C' ? code(l.accountId) : ''}</td>
          {partners && <td className="text">{p ? `${p.code} – ${p.name}` : ''}</td>}{foreign && <td className="num">{l.foreignCurrency ? `${formatMoney(l.foreignAmount)} ${l.foreignCurrency}` : ''}</td>}<td className="num">{formatMoney(l.amount)}</td></tr>
      })}</tbody>
      <tfoot><tr className="total"><td colSpan={4 + (partners ? 1 : 0) + (foreign ? 1 : 0)}>Cộng (Nợ = Có)</td><td className="num">{formatMoney(v.totalDebit)}</td></tr></tfoot>
    </table>
    <p>Tổng số tiền bằng chữ: <i>{amountInWords(v.totalDebit, functionalUnit(d))}</i></p>
    {d.money && (d.money.currency || d.money.amount !== v.totalDebit) && <MoneyLine d={d} money={d.money} />}
    <p>Kèm theo: {d.attachedCount ?? '…………'} chứng từ gốc.</p>
  </PrintDoc>
}

export interface PrintedStockDoc { id: string; number: string; type: string; status: string; documentDate?: string; postingDate: string; description: string; partnerId?: string | null; warehouseId: string; toWarehouseId: string | null }
const STOCK_TITLE: Record<string, string> = { Receipt: 'PHIẾU NHẬP KHO', Issue: 'PHIẾU XUẤT KHO', Transfer: 'PHIẾU ĐIỀU CHUYỂN KHO' }

export function StockPrint({ doc: k, statusLabel, onDone }: { doc: PrintedStockDoc; statusLabel?: string; onDone: () => void }) {
  return <PrintJob onDone={onDone} load={() => loadPrint('stock', k.id)} label={`${STOCK_TITLE[k.type] ?? 'PHIẾU KHO'} ${k.number}`}>{d => {
    const lines = d.stockLines ?? [], wh = (id: string | null) => { const w = id ? d.facts.warehouses[id] : undefined; return w ? `${w.code} – ${w.name}` : '' }
    const p = k.partnerId ? d.facts.partners[k.partnerId] : undefined
    const orders = [...new Set(lines.map(l => l.orderNumber).filter(Boolean))].join(', '), date = k.documentDate ?? k.postingDate
    if (k.type !== 'Transfer') {
      const fill = stockFill({ number: k.number, date, postingDate: k.postingDate, receipt: k.type === 'Receipt', warehouse: wh(k.warehouseId), partner: p?.name ?? null, address: p?.address ?? null, reason: k.description, orders, hidden: d.valuesHidden, unit: functionalUnit(d), debit: d.debitAccounts, credit: d.creditAccounts,
        lines: lines.map(l => ({ ...l, name: d.facts.items[l.itemId]?.name ?? '', code: d.facts.items[l.itemId]?.code ?? '', unit: d.facts.items[l.itemId]?.unit ?? '' })) })
      return <FormDoc no={k.type === 'Receipt' ? '01-VT' : '02-VT'} data={d} fill={fill} stamp={notPosted(k.status, statusLabel)} extra={fill.warn && <p><i>{fill.warn}</i></p>} />
    }
    // Còn dòng chưa tính giá thì không in tổng: tổng của một phần dễ bị hiểu là giá trị cả phiếu.
    const priced = lines.every(l => l.value !== null), money = !d.valuesHidden
    return <PrintDoc data={d} title={STOCK_TITLE[k.type] ?? 'PHIẾU KHO'} note={NOTE} stamp={notPosted(k.status, statusLabel)}
      signers={[s('Người lập phiếu'), s('Người nhận hàng'), s('Thủ kho'), s('Kế toán trưởng')]}
      sub={<div className="center">{longDate(date)} · Số: <b>{k.number}</b>{date !== k.postingDate ? ` · Ghi sổ ngày ${formatDate(k.postingDate)}` : ''}</div>}>
      <p>Họ tên người nhận hàng: {DOTS}{p ? ` · Đơn vị: ${p.code} – ${p.name}` : ''}</p>
      <p>Lý do: {k.description}</p>
      <p>Từ kho: {wh(k.warehouseId)} · Đến kho: {wh(k.toWarehouseId)}{orders ? ` · Theo đơn hàng: ${orders}` : ''}</p>
      {money && <div className="unit">Đơn vị tính tiền: {functionalUnit(d)}</div>}
      <table>
        <thead><tr><th>STT</th><th>Tên, mã vật tư</th><th>ĐVT</th><th>Số lượng</th>{money && <><th>Đơn giá</th><th>Thành tiền</th></>}</tr></thead>
        <tbody>{lines.map(l => { const it = d.facts.items[l.itemId]; return <tr key={l.lineNo}><td className="center">{l.lineNo}</td><td className="text">{it?.name} ({it?.code}){l.description ? ` – ${l.description}` : ''}</td><td className="center">{it?.unit}</td>
          <td className="num">{formatMoney(l.quantity)}</td>{money && <><td className="num">{l.unitPrice === null ? '' : formatMoney(l.unitPrice)}</td><td className="num">{l.value === null ? '' : formatMoney(l.value)}</td></>}</tr> })}</tbody>
        {money && <tfoot><tr className="total"><td colSpan={5}>{priced ? 'Cộng' : 'Cộng (còn dòng chưa tính giá)'}</td><td className="num">{priced ? formatMoney(addMoney(lines.map(l => l.value!))) : ''}</td></tr></tfoot>}
      </table>
      {!money && <p><i>Bản in không có đơn giá, giá trị vì người in không có quyền xem.</i></p>}
    </PrintDoc>
  }}</PrintJob>
}

export interface PrintedOrder { id: string; number: string; status: string; requestedDate: string; partnerId: string; amount: string; description: string; beneficiaryName: string | null; beneficiaryAccountNo: string | null; beneficiaryBank: string | null }

/** Ủy nhiệm chi: mỗi lệnh một trang, đủ bên chi, bên thụ hưởng, số tiền bằng số và bằng chữ, nội dung, chữ ký. */
export function UncPrint({ orders, onDone }: { orders: PrintedOrder[]; onDone: () => void }) {
  const stamp = (status: string) => (status === 'Created' ? 'BẢN NHÁP, CHƯA DUYỆT, KHÔNG NỘP NGÂN HÀNG' : status === 'Cancelled' ? 'LỆNH ĐÃ HỦY, KHÔNG NỘP NGÂN HÀNG' : status === 'Approved' ? undefined : 'BẢN SAO, LỆNH ĐÃ GỬI NGÂN HÀNG')
  return <PrintJob onDone={onDone} load={() => Promise.all(orders.map(o => loadPrint('payment', o.id)))} label={orders.length === 1 ? `Ủy nhiệm chi ${orders[0].number}` : `Ủy nhiệm chi, ${orders.length} lệnh`}>{all => <>{orders.map((o, i) => {
    const d = all[i], pay = d.facts.payer, amount = d.money?.amount ?? o.amount
    return <PrintDoc key={o.id} data={d} title="ỦY NHIỆM CHI" stamp={stamp(o.status)} note="chưa đối chiếu với mẫu ủy nhiệm chi của ngân hàng [CẦN XÁC MINH]"
      signers={[s('Người lập'), s('Kế toán trưởng'), s('Chủ tài khoản', STAMP)]} sub={<div className="center">Số: <b>{o.number}</b> · {longDate(o.requestedDate)}</div>}>
      <table><tbody>
        <tr><td><b>Đơn vị trả tiền</b></td><td>{pay?.accountName || d.facts.company.name}</td></tr>
        <tr><td><b>Số tài khoản</b></td><td>{pay?.accountNo ?? DOTS}</td></tr>
        <tr><td><b>Tại ngân hàng</b></td><td>{pay?.bankName ?? DOTS}</td></tr>
        <tr><td><b>Đơn vị nhận tiền</b></td><td>{o.beneficiaryName ?? `${d.facts.partners[o.partnerId]?.name ?? ''} (chưa xác nhận tên chủ tài khoản)`}</td></tr>
        <tr><td><b>Số tài khoản</b></td><td>{o.beneficiaryAccountNo ?? DOTS}</td></tr>
        <tr><td><b>Tại ngân hàng</b></td><td>{o.beneficiaryBank ?? DOTS}</td></tr>
        <tr><td><b>Số tiền bằng số</b></td><td><b>{formatMoney(amount)}</b> {functionalUnit(d)}</td></tr>
        <tr><td><b>Số tiền bằng chữ</b></td><td><i>{amountInWords(amount, functionalUnit(d))}</i></td></tr>
        <tr><td><b>Nội dung</b></td><td className="text">{o.description}</td></tr>
      </tbody></table>
    </PrintDoc>
  })}</>}</PrintJob>
}

/** Giấy đề nghị thanh toán của một lệnh chi. */
export function PaymentRequestButton({ order: o, partnerName }: { order: PrintedOrder; partnerName: string }) {
  return <FormButton no="05-TT" date={o.requestedDate} label="In giấy đề nghị thanh toán" load={async () => ({ ...paymentRequestFill(o, partnerName, functionalUnit(await loadPrint('payment', o.id))), stamp: o.status === 'Cancelled' ? 'LỆNH ĐÃ HỦY' : undefined })} />
}
