import { FormButtons } from './FormPrint'
import { loadFormPrint } from './printdata'
import { advanceRequestForm, advanceSettleForm, cashCountForm } from './voucherform'
import { useCallback, useEffect, useState } from 'react'
import { get, post, put, session, type OpenItem } from './api'
import { readyItems, useOpenItems, type OpenQuery } from './openitems'
import { OpenItemState } from './OpenItemState'
import { askText } from './ask'
import { AccountSelect, ErrorBox, ExportButton, Modal, ModalClose, PartnerSelect, FlowStrip, DoneMsg } from './common'
import { useAction, useCatalog } from './hooks'
import { useFresh } from './fresh'
import { type Info, voucherLink } from './done'
import { focusRowProps, useOpenTarget, intentTab, wantsNew } from './opentarget'
import { addMoney, formatDate, formatMoney, mulMoney, optionalAmount, optionalRate, parseMoney, parseRate, parseWholeNumber, shareOf, today } from './money'
import { CurrencySelect } from './CurrencySelect'
import { SmartFilter } from './SmartFilter'
import { useFilterState } from './filterstate'
import { matchesQuery } from './filter'
import { who } from './approval'
import { MoneyInput } from './MoneyInput'
import { QtyInput } from './QtyInput'
import { useOpenGuard } from './unsaved'
import { useServerList, type ListPage } from './serverlist'
import { ListSums, ListTail } from './ListTail'
import { everyPage, sumsRows, sumsText } from './listpages'
import { PhotosToggle } from './Photos'
import { navStore } from './nav'

type AStatus = 'Requested' | 'Approved' | 'Paid' | 'PartiallySettled' | 'Settled' | 'Rejected' | 'Cancelled'
interface Row { id: string; number: string; employeeId: string; employeeCode: string; employeeName: string; purpose: string; amount: string; requestDate: string; dueDate: string; status: AStatus
  paymentVoucherNumber: string | null; settlementVoucherNumber: string | null; paymentPending: boolean; settlementPending: boolean; outstanding: string; spentAmount: string | null; overdueDays: number
  department: string | null; paid: string; refunded: string; payroll: string; extraPaid: string; owed: string; paidDate: string | null; paymentVoucherId: string | null; paymentVoucherType: string | null; paymentOrderNumber: string | null; rounds: number; rowVersion: number }
interface Line { lineNo: number; expenseAccountCode: string; amount: string; description: string | null; documentNo: string | null; documentDate: string | null; round: number | null; kind: 'Expense' | 'SupplierPayment'
  partnerCode: string | null; partnerName: string | null; sellerName: string | null; sellerTaxCode: string | null; invoiceSeries: string | null; vatRate: string | null; vatAmount: string; vatAccountCode: string | null }
interface Round { id: string; roundNo: number; date: string; spent: string; refund: string; payroll: string; extra: string; handling: string; isFinal: boolean; live: boolean
  voucherId: string | null; voucherNumber: string | null; voucherState: string | null; cashVoucherId: string | null; cashVoucherNumber: string | null; cashVoucherType: string | null; cashVoucherState: string | null
  paymentOrderId: string | null; paymentOrderNumber: string | null; paymentOrderState: string | null; carriedIn: string; advancedNow: string; note: string | null }
interface Holding { id: string; number: string; outstanding: string; dueDate: string; overdueDays: number }
interface View { row: Row; decisionNote: string | null; lines: Line[]; rounds: Round[]; payments: { voucherId: string; number: string; voucherType: string; date: string; amount: string }[]; holdings: Holding[]; overdueOverride: string | null }
interface Aging { employeeId: string; employeeCode: string; employeeName: string; notDue: string; over1To30: string; over31To60: string; over60: string; total: string; owed: string }
interface Page extends ListPage<Row> { counts: Record<string, number> }
interface SettleLine { kind: 'Expense' | 'SupplierPayment'; accountId: string; amount: string; description: string; documentNo: string; documentDate: string; partnerId: string; settleLineId: string
  invoice: boolean; sellerName: string; sellerTaxCode: string; series: string; vatRate: string; vatAmount: string; vatAccountId: string }
type Handling = 'NONE' | 'REFUND_NOW' | 'KEEP' | 'PAYROLL' | 'EXTRA_NOW' | 'EXTRA_LATER'
interface Settle { row: Row; date: string; lines: SettleLine[]; handling: Handling | ''; cash: string; viaOrder: boolean; note: string; payrollLineId: string }
interface Request { id?: string; rowVersion?: number; employeeId: string; department: string; purpose: string; amount: string; date: string; due: string }

const STATUS_VI: Record<AStatus, string> = { Requested: 'Chờ duyệt', Approved: 'Đã duyệt', Paid: 'Đã chi', PartiallySettled: 'Quyết toán một phần', Settled: 'Đã quyết toán', Rejected: 'Từ chối', Cancelled: 'Đã hủy' }
const HANDLING_VI: Record<string, string> = { NONE: 'Khớp số tạm ứng', REFUND_NOW: 'Nộp lại tiền', KEEP: 'Giữ lại trên TK tạm ứng', PAYROLL: 'Trừ vào lương', EXTRA_NOW: 'Chi bổ sung ngay', EXTRA_LATER: 'Ghi nhận, chi bổ sung sau' }
/** Còn phần chi vượt chờ chi bổ sung (trên TK phải trả phần chi vượt, hoặc số dư Có TK tạm ứng của dữ liệu cũ). */
const owes = (r: Row) => r.owed !== '0' && !r.owed.startsWith('-')
/** Số âm: đã chi bổ sung nhiều hơn phần chi vượt còn ghi nhận (thường do đảo chứng từ quyết toán sau khi chi bổ sung), nhân viên còn nợ lại trên TK phải trả phần chi vượt. */
const employeeOwes = (r: Row) => r.owed.startsWith('-')
const vr = (r: { rowVersion: number }) => `rowVersion=${r.rowVersion}`
const neg = (v: string) => (v.startsWith('-') ? v.slice(1) : `-${v}`)
const stateText = (r: Row) => (r.status === 'Approved' && r.paymentPending ? `Đã duyệt · ${r.paymentOrderNumber ? `ủy nhiệm chi ${r.paymentOrderNumber}` : `chứng từ chi ${r.paymentVoucherNumber}`} chờ ghi sổ`
  : r.settlementPending ? `${STATUS_VI[r.status]} · quyết toán chờ ghi sổ` : owes(r) ? `${STATUS_VI[r.status]} · còn phải chi bổ sung` : STATUS_VI[r.status])
  + (employeeOwes(r) ? ` · nhân viên còn nợ ${formatMoney(neg(r.owed))} đã chi bổ sung` : '')

const blankRequest = (): Request => ({ employeeId: '', department: '', purpose: '', amount: '', date: today(), due: today() })
const blankLine = (): SettleLine => ({ kind: 'Expense', accountId: '', amount: '', description: '', documentNo: '', documentDate: '', partnerId: '', settleLineId: '', invoice: false, sellerName: '', sellerTaxCode: '', series: '', vatRate: '', vatAmount: '', vatAccountId: '' })
/** Số ảnh, PDF đính kèm của các khoản tạm ứng và các đợt quyết toán, theo mã. */
const fileCounts = async () => Object.assign({}, ...await Promise.all(['advance', 'advance_settlement'].map(t => get<Record<string, number>>(`/attachments/${t}/counts`)))) as Record<string, number>
const blankCount = () => ({ cash: '', date: today(), currency: '', other: '', qty: {}, note: '', people: '' })
/** Khoản còn mở để chọn khi quyết toán: trả hộ nhà cung cấp và trừ lương đều lấy khoản Có còn mở tại ngày quyết toán. */
const fetchOpenCredits = async (q: OpenQuery) =>
  (await get<OpenItem[]>(`/settlement/open-items?${new URLSearchParams({ accountId: q.accountId, partnerId: q.partnerId, asOf: q.asOf })}`)).filter(i => i.side === 'Credit' && i.open !== '0')
const supplierQuery = (l: SettleLine, date: string): OpenQuery | null => (l.kind === 'SupplierPayment' ? { scope: 'advance-supplier', company: session.companyId ?? '', accountId: l.accountId, partnerId: l.partnerId, asOf: date } : null)
/** Đổi ngày quyết toán: khoản phải trả, khoản lương đã chọn theo ngày cũ bỏ chọn, chọn lại từ danh sách của ngày mới. */
const clearPicks = (s: Settle): Settle => ({ ...s, payrollLineId: '', lines: s.lines.map(l => (l.kind === 'SupplierPayment' ? { ...l, settleLineId: '' } : l)) })
const lineTotal = (l: SettleLine) => addMoney([parseMoney(l.amount) ?? '0', l.kind === 'Expense' && l.invoice ? parseMoney(l.vatAmount) ?? '0' : '0'])

/** Khoản tạm ứng khác của cùng nhân viên còn giữ tiền: cảnh báo trong hộp đề nghị và hộp duyệt. */
function HoldingsNote({ list }: { list: Holding[] }) {
  if (list.length === 0) return null
  const late = list.filter(h => h.overdueDays > 0)
  return <div className={`msg ${late.length ? 'error' : ''}`} role="status">Nhân viên đang giữ {list.length} khoản tạm ứng chưa quyết toán, cộng {formatMoney(addMoney(list.map(h => h.outstanding)))}:
    <ul>{list.map(h => <li key={h.id}>{h.number}: {formatMoney(h.outstanding)}, hạn {formatDate(h.dueDate)}{h.overdueDays > 0 ? `, quá hạn ${h.overdueDays} ngày` : ''}</li>)}</ul>
    {late.length > 0 && 'Duyệt khoản mới khi còn khoản quá hạn cần ghi lý do; lý do được lưu vào nhật ký.'}</div>
}

const NO_AGING: Aging[] = []

/**
 * Tạm ứng và hoàn ứng: đề nghị → duyệt (người khác) → chi bằng phiếu chi 02-TT, báo nợ hoặc ủy nhiệm chi → quyết toán từng đợt (bảng kê chi, hóa đơn GTGT, trả hộ nhà cung cấp;
 * phần chênh lệch nộp lại, giữ lại, trừ lương hoặc chi bổ sung) → tuổi nợ theo hạn quyết toán. "Xem sổ tại ngày" cho số liệu theo chứng từ ghi sổ đến hết ngày đó.
 */
export function AdvancesView() {
  const openId = useOpenTarget('advance')
  const { accounts, partners } = useCatalog()
  const [tab, setTab] = useState(() => intentTab(['list', 'aging'], 'list'))
  const [asOf, setAsOf] = useState('')
  // Tuổi nợ theo ngày xem sổ của lần tải đang hiện: đổi ngày thì phản hồi của ngày cũ về muộn bị bỏ.
  const agingDay = asOf || today()
  const { value: agingRows, load: fetchAging } = useFresh<Aging[]>(agingDay)
  const aging = agingRows ?? NO_AGING
  const [counts, setCounts] = useState<Record<string, number>>({})
  const [form, setForm] = useState<Request | null>(() => (tab === 'list' && wantsNew() ? blankRequest() : null))
  const [held, setHeld] = useState<{ key: string; list: Holding[] }>({ key: '', list: [] })
  const [decide, setDecide] = useState<{ row: Row; holdings: Holding[]; note: string } | null>(null)
  const [pay, setPay] = useState<{ row: Row; cash: string; date: string; viaOrder: boolean; extra: boolean } | null>(null)
  const [settle, setSettle] = useState<Settle | null>(null)
  const openItems = useOpenItems<OpenItem>(fetchOpenCredits)
  const [view, setView] = useState<View | null>(null)
  const [info, setInfo] = useState<Info>(null)
  const [roles, setRoles] = useState<Record<string, string>>({})   // vai trò tài khoản → tài khoản: gợi ý TK thuế đầu vào, tìm khoản lương phải trả
  useEffect(() => { get<{ roleCode: string; accountId: string }[]>('/rules/role-mappings').then(l => setRoles(Object.fromEntries(l.map(x => [x.roleCode, x.accountId])))).catch(() => undefined) }, [])
  const [files, setFiles] = useState<Record<string, number>>({})   // số tệp đính kèm theo khoản, theo đợt
  const { busy, error, run, setError } = useAction()
  const loadFiles = () => fileCounts().then(setFiles).catch(() => undefined)
  useEffect(() => { fileCounts().then(setFiles).catch(() => undefined) }, [])
  const formDirty = useOpenGuard(form, form ? form.id ?? 'new' : null), payDirty = useOpenGuard(pay && [pay.cash, pay.date], pay?.row.id ?? null), settleDirty = useOpenGuard(settle && [settle.date, settle.lines, settle.handling], settle?.row.id ?? null)
  const employees = partners.filter(p => p.isEmployee), suppliers = partners.filter(p => p.isSupplier)
  const cashAccounts = accounts.filter(a => a.cashKind !== 'None'), isBank = (id: string) => accounts.find(a => a.id === id)?.cashKind === 'Bank'
  const book = !!asOf

  const fetchPage = useCallback(async (where: Record<string, string>, skip: number, take: number) => {
    const p = await get<Page>(`/advances/page?${new URLSearchParams({ ...where, ...(asOf ? { asOf } : {}), skip: String(skip), take: String(take) })}`)
    setCounts(p.counts); return p
  }, [asOf])
  const fetchOne = useCallback(async (id: string) => (await get<View>(`/advances/${id}${asOf ? `?asOf=${asOf}` : ''}`)).row, [asOf])
  const [want] = useState(() => navStore.intent?.list?.status)   // từ bảng kiểm đóng kỳ, hàng việc: mở đúng nhóm đã đếm
  const toCells = (r: Row) => [r.number, `${r.employeeCode} – ${r.employeeName}`, r.department ?? '', r.purpose, r.amount, r.requestDate, r.dueDate, stateText(r), r.paid, r.outstanding, String(r.overdueDays)]
  const list = useServerList<Row>({ guardTotals: true, id: 'advances', allDates: true, init: want ? { chip: want } : undefined, fetchPage, fetchOne, openId })
  const { reload, rows } = list
  const loadAging = useCallback(() => run(() => fetchAging(() => get<Aging[]>(`/advances/aging?asOf=${agingDay}`))), [run, fetchAging, agingDay])
  useEffect(() => { if (tab === 'aging') loadAging() }, [tab, loadAging])
  const load = useCallback(async () => { await reload(); if (tab === 'aging') await loadAging() }, [reload, loadAging, tab])
  const done = async (msg: Info) => { setInfo(msg); await load() }
  const act = (msg: string, fn: () => Promise<unknown>) => run(async () => { await fn(); await done(msg) })

  // Khoản đang giữ tiền của nhân viên tại ngày đề nghị, cập nhật khi đổi người hoặc ngày.
  const holdKey = form ? `${form.employeeId}|${form.date}|${form.id ?? ''}` : ''
  const holdings = held.key === holdKey ? held.list : []
  useEffect(() => {
    const [employeeId, date, except] = holdKey.split('|')
    if (!employeeId) return
    let live = true
    get<Holding[]>(`/advances/holdings?${new URLSearchParams({ employeeId, date, ...(except ? { except } : {}) })}`).then(list => { if (live) setHeld({ key: holdKey, list }) }).catch(() => { if (live) setHeld({ key: holdKey, list: [] }) })
    return () => { live = false }
  }, [holdKey])

  const saveRequest = () => run(async () => {
    if (!form) return
    const amount = parseMoney(form.amount)
    if (!form.employeeId || !amount) { setError(new Error('Chọn người nhận và nhập số tiền.')); return }
    const body = { employeeId: form.employeeId, purpose: form.purpose, amount, requestDate: form.date, dueDate: form.due, department: form.department || null }
    const made = form.id ? await put<{ number: string }>(`/advances/${form.id}?rowVersion=${form.rowVersion}`, body) : await post<{ number: string }>('/advances', body)
    setForm(null); await done(`Đã ${form.id ? 'sửa' : 'lập'} đề nghị tạm ứng ${made.number}.`)
  })
  const startDecide = (r: Row) => run(async () => setDecide({ row: r, holdings: (await get<View>(`/advances/${r.id}`)).holdings, note: '' }))
  const doDecide = (approve: boolean) => run(async () => {
    if (!decide) return
    const late = decide.holdings.some(h => h.overdueDays > 0)
    if (!approve && !decide.note.trim()) { setError(new Error('Ghi lý do từ chối.')); return }
    if (approve && late && !decide.note.trim()) { setError(new Error('Nhân viên còn khoản tạm ứng quá hạn quyết toán: ghi lý do vẫn duyệt.')); return }
    await post(`/advances/${decide.row.id}/decide?${vr(decide.row)}`, { approve, note: decide.note.trim() || null })
    setDecide(null); await done(approve ? `Đã duyệt ${decide.row.number}.` : `Đã từ chối ${decide.row.number}.`)
  })
  const doPay = () => run(async () => {
    if (!pay) return
    const body = { cashAccountId: pay.cash, date: pay.date, viaPaymentOrder: pay.viaOrder && isBank(pay.cash) }
    if (pay.extra) {
      const m = await post<{ cashVoucher: { id: string; number: string } | null; paymentOrder: { id: string; number: string } | null }>(`/advances/${pay.row.id}/pay-extra?${vr(pay.row)}`, body)
      setPay(null)
      await done(m.cashVoucher ? { text: `Đã lập chứng từ chi bổ sung ${m.cashVoucher.number} (nháp).`, links: [voucherLink(m.cashVoucher.id, m.cashVoucher.number)] } : `Đã lập ủy nhiệm chi ${m.paymentOrder?.number} cho phần chi bổ sung.`)
      return
    }
    const v = await post<{ id: string; number: string; paymentOrder: boolean }>(`/advances/${pay.row.id}/payment-voucher?${vr(pay.row)}`, body)
    setPay(null)
    await done(v.paymentOrder ? `Đã lập ủy nhiệm chi ${v.number}: duyệt, gửi ngân hàng và ghi nhận đã chi ở màn Ngân hàng; ghi sổ báo nợ xong khoản tạm ứng chuyển sang Đã chi.`
      : { text: `Đã lập chứng từ chi ${v.number} (nháp): gửi duyệt và ghi sổ ở màn Chứng từ; ghi sổ xong khoản tạm ứng chuyển sang Đã chi.`, links: [voucherLink(v.id, v.number)] })
  })

  const available = settle?.row.outstanding ?? '0'
  const spent = settle ? addMoney(settle.lines.map(lineTotal)) : '0'
  const diff = settle ? addMoney([available, neg(spent)]) : '0'
  const choices: Handling[] = diff === '0' ? ['NONE'] : diff.startsWith('-') ? ['EXTRA_NOW', 'EXTRA_LATER'] : ['REFUND_NOW', 'KEEP', 'PAYROLL']
  const handling = settle && choices.includes(settle.handling as Handling) ? settle.handling as Handling : choices[0]
  // ERP 25: khoản còn mở tải theo công ty, tài khoản, đối tượng, NGÀY quyết toán và loại nghiệp vụ; đổi bất kỳ điều kiện nào là tải lại, lựa chọn cũ không còn được coi là hợp lệ.
  const payrollQuery: OpenQuery | null = settle && handling === 'PAYROLL' ? { scope: 'advance-payroll', company: session.companyId ?? '', accountId: roles.PAYROLL_PAYABLE ?? '', partnerId: settle.row.employeeId, asOf: settle.date } : null
  const wagesLoad = openItems.get(payrollQuery), wages = readyItems(wagesLoad)
  const settleId = settle ? `${settle.row.id}|${settle.row.rowVersion}` : ''
  useEffect(() => { openItems.reset() }, [openItems, settleId])    // mở hộp quyết toán khác hoặc đóng hộp: bỏ số còn mở đã tải, lần sau lấy số mới
  const wanted = settle ? [...settle.lines.map(l => supplierQuery(l, settle.date)), payrollQuery].filter((x): x is OpenQuery => !!x) : []
  const wantedKey = JSON.stringify(wanted)
  useEffect(() => { for (const x of JSON.parse(wantedKey) as OpenQuery[]) openItems.ensure(x) }, [openItems, wantedKey])
  const doSettle = () => run(async () => {
    if (!settle) return
    // Dòng có hóa đơn: thuế suất, tiền thuế gõ sai thì báo lỗi theo dòng, không lặng lẽ lưu trống hay 0 (thuế đầu vào sẽ không lên sổ).
    const lines = settle.lines.filter(l => l.accountId || l.amount).map(l => ({
      expenseAccountId: l.accountId, amount: parseMoney(l.amount), description: l.description || null, documentNo: l.documentNo || null, documentDate: l.documentDate || null, kind: l.kind,
      partnerId: l.kind === 'SupplierPayment' || l.invoice ? l.partnerId || null : null, settleJournalLineId: l.kind === 'SupplierPayment' ? l.settleLineId || null : null,
      ...(l.kind === 'Expense' && l.invoice ? { sellerName: l.sellerName || null, sellerTaxCode: l.sellerTaxCode || null, invoiceSeries: l.series || null,
        vatRate: optionalRate(l.vatRate, `Thuế suất dòng ${settle.lines.indexOf(l) + 1}`), vatAmount: optionalAmount(l.vatAmount, `Tiền thuế dòng ${settle.lines.indexOf(l) + 1}`) ?? '0', vatAccountId: l.vatAccountId || null } : {}),
    }))
    if (lines.some(l => !l.expenseAccountId || !l.amount)) { setError(new Error('Mỗi dòng cần tài khoản và số tiền hợp lệ.')); return }
    if (lines.length === 0 && handling !== 'REFUND_NOW') { setError(new Error('Đợt không có dòng chi chỉ dùng để nộp lại tiền tạm ứng.')); return }
    if ((handling === 'REFUND_NOW' || handling === 'EXTRA_NOW') && !settle.cash) { setError(new Error('Chọn tài khoản tiền nhận lại hoặc chi bổ sung.')); return }
    if (handling === 'PAYROLL' && !settle.payrollLineId) { setError(new Error('Trừ lương: chọn khoản lương phải trả của nhân viên để trừ.')); return }
    // Chỉ gửi khoản đã chọn khi đúng danh sách của ngày quyết toán đang hiện đã tải xong và còn chứa khoản đó (máy chủ kiểm lại lần nữa lúc lưu).
    const unverified = settle.lines.findIndex(l => l.kind === 'SupplierPayment' && l.settleLineId && !openItems.verified(supplierQuery(l, settle.date), it => it.journalLineId === l.settleLineId))
    if (unverified >= 0) { setError(new Error(`Dòng ${unverified + 1}: khoản phải trả đã chọn chưa được xác nhận còn mở tại ngày ${formatDate(settle.date)} (danh sách đang tải, tải lỗi hoặc điều kiện đã đổi). Chờ tải xong hoặc bấm Thử lại, rồi chọn lại khoản phải trả.`)); return }
    if (handling === 'PAYROLL' && !openItems.verified(payrollQuery, it => it.journalLineId === settle.payrollLineId)) { setError(new Error(`Trừ lương: khoản lương đã chọn chưa được xác nhận còn mở tại ngày ${formatDate(settle.date)}. Chờ danh sách tải xong hoặc bấm Thử lại, rồi chọn lại khoản lương.`)); return }
    const cashNow = handling === 'REFUND_NOW' || handling === 'EXTRA_NOW'
    const m = await post<{ round: number; voucher: { id: string; number: string } | null; cashVoucher: { id: string; number: string } | null; paymentOrder: { number: string } | null }>(`/advances/${settle.row.id}/settle?${vr(settle.row)}`, {
      date: settle.date, lines, cashAccountId: cashNow ? settle.cash : null, refund: handling === 'REFUND_NOW' ? diff : '0', final: true, handling, viaPaymentOrder: handling === 'EXTRA_NOW' && settle.viaOrder && isBank(settle.cash), note: settle.note || null,
      payrollJournalLineId: handling === 'PAYROLL' ? settle.payrollLineId : null,
    })
    setSettle(null)
    const made = [m.voucher && `chứng từ quyết toán ${m.voucher.number}`, m.cashVoucher && `chứng từ tiền ${m.cashVoucher.number}`, m.paymentOrder && `ủy nhiệm chi ${m.paymentOrder.number}`].filter(Boolean).join(', ')
    await done({ text: `Đã lập đợt quyết toán ${m.round}: ${made} (nháp). Duyệt và ghi sổ ở màn Chứng từ.`, links: [m.voucher, m.cashVoucher].filter((v): v is { id: string; number: string } => !!v).map(v => voucherLink(v.id, v.number)) })
  })
  const openView = (r: Row) => run(async () => setView(await get<View>(`/advances/${r.id}${asOf ? `?asOf=${asOf}` : ''}`)))
  const c = (k: string) => counts[k] ?? 0
  const chip = (key: string, label: string) => ({ key, label, count: c(key) })

  return (
    <>
      <div className="toolbar"><h2>Tạm ứng và hoàn ứng</h2>
        <button className={tab === 'list' ? 'primary' : ''} onClick={() => setTab('list')}>Đề nghị tạm ứng</button>
        <button className={tab === 'aging' ? 'primary' : ''} onClick={() => setTab('aging')}>Tuổi nợ tạm ứng</button>
        <label>Xem sổ tại ngày<input type="date" value={asOf} onChange={e => setAsOf(e.target.value)} aria-label="Xem sổ tại ngày" /></label>
        {book && <button onClick={() => setAsOf('')}>Về hôm nay</button>}
        <button onClick={() => load()} disabled={busy || list.busy}>Tải lại</button>
        <ExportButton fileName={`Tam_ung_${asOf || today()}`} sheet="Tạm ứng" title="Sổ theo dõi tạm ứng" subtitle={`Tính đến ngày ${formatDate(asOf || today())}`} disabled={rows.length === 0}
          columns={[{ header: 'Số', width: 16 }, { header: 'Nhân viên', width: 24 }, { header: 'Bộ phận', width: 18 }, { header: 'Lý do', width: 36 }, { header: 'Số tiền', numeric: true, width: 16 }, { header: 'Ngày đề nghị', width: 14 }, { header: 'Hạn quyết toán', width: 14 }, { header: 'Trạng thái', width: 26 }, { header: 'Đã chi', numeric: true, width: 16 }, { header: 'Còn nợ', numeric: true, width: 16 }, { header: 'Quá hạn (ngày)', numeric: true, width: 12 }]}
          rows={rows.map(toCells)} count={list.total}
          // Excel và bản in lấy MỌI đề nghị khớp bộ lọc (không chỉ phần đã tải), dòng Cộng lấy đúng tổng máy chủ hiện ở chân danh sách.
          load={async () => { const pages: Page[] = []; const all = await everyPage(async (_after, skip) => { const p = await fetchPage(list.where, skip, 500); pages.push(p); return p })
            return { rows: all.map(toCells), totals: sumsRows(all.length, pages[0]?.sums, 11, { amount: 4, outstanding: 9 }) } }} />
        {!book && <button className="primary" onClick={() => setForm(blankRequest())}>Lập đề nghị tạm ứng</button>}
      </div>
      {book && <p className="msg" role="status">Đang xem sổ tại ngày {formatDate(asOf)}: chỉ đề nghị lập đến hết ngày này, số liệu theo chứng từ ghi sổ đến hết ngày này. Các thao tác tắt trong chế độ này.</p>}
      <FlowStrip steps={[
        { label: 'Đề nghị tạm ứng (người lập)', journal: false, count: `${c('Requested')} chờ duyệt` },
        { label: `Duyệt (${who()})`, journal: false, count: `${c('Approved')} chờ chi` },
        { label: 'Chi tạm ứng: phiếu chi, báo nợ, UNC (Nợ TK tạm ứng / Có tiền)', journal: true, screen: 'vouchers', count: `${c('Paid')} đang giữ tiền` },
        { label: 'Quyết toán từng đợt (chi phí, thuế GTGT, phải trả / TK tạm ứng)', journal: true, screen: 'vouchers', count: `${c('PartiallySettled')} quyết toán một phần, ${c('Settled')} xong` },
        { label: 'Tuổi nợ theo hạn quyết toán', journal: false, count: `${c('overdue')} khoản quá hạn` },
      ]} />
      <ErrorBox error={error ?? list.error} />
      {!error && <DoneMsg done={info} />}

      {tab === 'list' && <>
        <SmartFilter label="Tạm ứng" {...list.bar} dateLabel="ngày đề nghị" allDates placeholder="Tìm số, nhân viên, bộ phận, lý do, số tiền (>5tr)"
          chips={[chip('Requested', 'Chờ duyệt'), chip('Approved', 'Chờ chi'), chip('Paid', 'Đang giữ tiền'), chip('PartiallySettled', 'Quyết toán một phần'), chip('overdue', 'Quá hạn quyết toán'), chip('pending', 'Chờ ghi sổ'), chip('Settled', 'Đã quyết toán')]} />
        <div className="scroll"><table className="grid">
          <thead><tr><th>Số</th><th>Nhân viên</th><th>Lý do</th><th className="num">Số tiền</th><th>Hạn quyết toán</th><th>Trạng thái</th><th className="num">Còn nợ</th><th /></tr></thead>
          <tbody>{rows.map(r => <tr key={r.id} {...focusRowProps(r.id, openId)}>
            <td>{r.number}<div className="muted">{formatDate(r.requestDate)}</div></td><td>{r.employeeCode} – {r.employeeName}{r.department && <div className="muted">{r.department}</div>}</td><td>{r.purpose}</td>
            <td className="num">{formatMoney(r.amount)}</td><td>{formatDate(r.dueDate)}{r.overdueDays > 0 && <div style={{ color: 'var(--danger, #c0392b)' }}>quá {r.overdueDays} ngày</div>}</td>
            <td>{stateText(r)}{r.rounds > 0 && <div className="muted">{r.rounds} đợt quyết toán</div>}</td>
            <td className="num">{owes(r) ? <span title="Công ty còn phải chi bổ sung">({formatMoney(r.owed)})</span> : r.outstanding === '0' ? '' : formatMoney(r.outstanding)}</td>
            <td style={{ whiteSpace: 'nowrap' }}>{!book && <>
              {r.status === 'Requested' && <><button className="primary" disabled={busy} onClick={() => startDecide(r)}>Duyệt / từ chối</button>
                <button disabled={busy} onClick={() => setForm({ id: r.id, rowVersion: r.rowVersion, employeeId: r.employeeId, department: r.department ?? '', purpose: r.purpose, amount: r.amount, date: r.requestDate, due: r.dueDate })}>Sửa</button></>}
              {r.status === 'Approved' && !r.paymentPending && <button className="primary" disabled={busy} onClick={() => setPay({ row: r, cash: '', date: today(), viaOrder: false, extra: false })}>Chi tạm ứng</button>}
              {(r.status === 'Paid' || r.status === 'PartiallySettled') && !r.settlementPending && r.outstanding !== '0' && !owes(r) &&
                <button className="primary" disabled={busy} onClick={() => setSettle({ row: r, date: today(), lines: [blankLine()], handling: '', cash: '', viaOrder: false, note: '', payrollLineId: '' })}>Quyết toán đợt {r.rounds + 1}</button>}
              {owes(r) && !r.settlementPending && <button className="primary" disabled={busy} onClick={() => setPay({ row: r, cash: '', date: today(), viaOrder: false, extra: true })}>Chi bổ sung</button>}
              {(r.status === 'Requested' || (r.status === 'Approved' && !r.paymentPending)) && <button disabled={busy} onClick={async () => { const n = await askText('Lý do hủy:'); if (n) act('Đã hủy đề nghị.', () => post(`/advances/${r.id}/cancel?${vr(r)}`, { reason: n })) }}>Hủy</button>}
            </>}<button onClick={() => openView(r)}>Xem</button></td></tr>)}
            <ListTail list={list} cols={8} none="Không có đề nghị tạm ứng khớp bộ lọc." /></tbody>
          <ListSums cols={8} shown={list.rows.length} text={sumsText(list.total, list.sums, { amount: 'số tiền', outstanding: 'còn nợ' })} />
        </table></div>
      </>}

      {tab === 'aging' && <div className="scroll"><table className="grid">
        <thead><tr><th>Nhân viên</th><th className="num">Chưa đến hạn</th><th className="num">Quá 1–30 ngày</th><th className="num">Quá 31–60 ngày</th><th className="num">Quá 60 ngày</th><th className="num">Công ty còn phải chi</th><th className="num">Số dư TK tạm ứng</th></tr></thead>
        <tbody>{aging.map(a => <tr key={a.employeeId}><td>{a.employeeCode} – {a.employeeName}</td>{[a.notDue, a.over1To30, a.over31To60, a.over60, a.owed, a.total].map((v, i) => <td key={i} className="num">{v === '0' ? '' : formatMoney(v)}</td>)}</tr>)}
          {aging.length === 0 && <tr><td colSpan={7} className="muted">{agingRows ? 'Không có khoản tạm ứng đang giữ.' : 'Chưa có số liệu của ngày này.'}</td></tr>}</tbody>
        <tfoot>{aging.length > 0 && <tr><td><b>Cộng</b></td>{(['notDue', 'over1To30', 'over31To60', 'over60', 'owed', 'total'] as const).map(k => <td key={k} className="num"><b>{formatMoney(addMoney(aging.map(a => a[k])))}</b></td>)}</tr>}</tfoot>
      </table>
        <p className="muted">Số dư TK tạm ứng của từng nhân viên tại ngày {formatDate(asOf || today())} bằng tổng các khoản còn giữ, trừ phần chi vượt còn ghi Có TK tạm ứng ở các khoản quyết toán trước 30/12/2026; đối chiếu với sổ cái ở Trung tâm đối chiếu, mục Sổ theo dõi tạm ứng. Phần chi vượt quyết toán từ 30/12/2026 nằm trên TK phải trả nhân viên phần chi vượt, chỉ hiện ở cột Công ty còn phải chi.</p></div>}

      {form && <Modal title={form.id ? 'Sửa đề nghị tạm ứng' : 'Đề nghị tạm ứng'} onClose={() => setForm(null)} busy={busy} dirty={formDirty} onSubmit={saveRequest}
        footer={<><ModalClose disabled={busy} /><button className="primary" disabled={busy} onClick={saveRequest}>{form.id ? 'Lưu' : 'Lập đề nghị'}</button></>}>
        <div className="form-row">
          <label>Người nhận (nhân viên)<PartnerSelect partners={employees} value={form.employeeId} onChange={id => setForm({ ...form, employeeId: id })} /></label>
          <label>Bộ phận<input value={form.department} onChange={e => setForm({ ...form, department: e.target.value })} /></label>
          <label>Số tiền<MoneyInput value={form.amount} onChange={e => setForm({ ...form, amount: e.target.value })} /></label>
          <label>Ngày đề nghị<input type="date" value={form.date} onChange={e => setForm({ ...form, date: e.target.value, due: form.due < e.target.value ? e.target.value : form.due })} /></label>
          <label>Hạn quyết toán<input type="date" value={form.due} min={form.date} onChange={e => setForm({ ...form, due: e.target.value })} /></label>
        </div>
        <label style={{ display: 'block' }}>Lý do tạm ứng<input style={{ width: '100%' }} value={form.purpose} onChange={e => setForm({ ...form, purpose: e.target.value })} /></label>
        <HoldingsNote list={holdings} />
        {employees.length === 0 && <p className="muted">Chưa có đối tượng nào có vai trò Nhân viên (thêm ở Danh mục đối tượng).</p>}
      </Modal>}

      {decide && <Modal title={`Duyệt đề nghị ${decide.row.number}`} onClose={() => setDecide(null)} busy={busy}
        footer={<><ModalClose disabled={busy} /><button disabled={busy} onClick={() => doDecide(false)}>Từ chối</button><button className="primary" disabled={busy} onClick={() => doDecide(true)}>Duyệt</button></>}>
        <p>{decide.row.employeeName} xin tạm ứng <b>{formatMoney(decide.row.amount)}</b>: {decide.row.purpose}. Hạn quyết toán {formatDate(decide.row.dueDate)}.</p>
        <HoldingsNote list={decide.holdings} />
        <PhotosToggle entityType="advance" entityId={decide.row.id} count={files[decide.row.id] ?? 0} onChange={() => { void loadFiles() }} />
        <label style={{ display: 'block' }}>Ghi chú duyệt{decide.holdings.some(h => h.overdueDays > 0) ? ' (bắt buộc: lý do vẫn duyệt khi còn khoản quá hạn)' : ' (bắt buộc khi từ chối)'}<input style={{ width: '100%' }} value={decide.note} onChange={e => setDecide({ ...decide, note: e.target.value })} /></label>
      </Modal>}

      {pay && <Modal title={`${pay.extra ? 'Chi bổ sung' : 'Chi tạm ứng'} ${pay.row.number}`} onClose={() => setPay(null)} busy={busy} dirty={payDirty}
        footer={<><ModalClose disabled={busy} /><button className="primary" disabled={busy || !pay.cash} onClick={doPay}>{pay.viaOrder && isBank(pay.cash) ? 'Lập ủy nhiệm chi' : 'Lập chứng từ chi'}</button></>}>
        <p>{pay.row.employeeName} nhận <b>{formatMoney(pay.extra ? pay.row.owed : pay.row.amount)}</b>. Tiền mặt lập phiếu chi 02-TT (lên sổ quỹ), tài khoản ngân hàng lập báo nợ hoặc ủy nhiệm chi.</p>
        <div className="form-row"><label>Tài khoản tiền chi<AccountSelect accounts={cashAccounts} value={pay.cash} onChange={id => setPay({ ...pay, cash: id })} /></label>
          <label>Ngày chi<input type="date" value={pay.date} onChange={e => setPay({ ...pay, date: e.target.value })} /></label>
          {isBank(pay.cash) && <label><input type="checkbox" checked={pay.viaOrder} onChange={e => setPay({ ...pay, viaOrder: e.target.checked })} /> Chuyển khoản bằng ủy nhiệm chi</label>}</div>
      </Modal>}

      {settle && <Modal title={`Quyết toán đợt ${settle.row.rounds + 1}: ${settle.row.number}, ${settle.row.employeeName}`} onClose={() => setSettle(null)} busy={busy} dirty={settleDirty}
        footer={<><ModalClose disabled={busy} /><button className="primary" disabled={busy} onClick={doSettle}>Lập đợt quyết toán</button></>}>
        <p>Nhân viên đang giữ <b>{formatMoney(available)}</b> của khoản tạm ứng này. Liệt kê các khoản đã chi; dòng có hóa đơn GTGT ghi tiền trước thuế và tiền thuế riêng. Nộp lại toàn bộ thì không cần dòng chi.</p>
        <div className="scroll"><table className="grid">
          <thead><tr><th>Loại</th><th>Tài khoản</th><th className="num">Số tiền</th><th>Nội dung</th><th>Số chứng từ</th><th>Ngày</th><th /></tr></thead>
          <tbody>{settle.lines.map((l, i) => {
            const set = (p: Partial<SettleLine>) => setSettle({ ...settle, lines: settle.lines.map((x, j) => (j === i ? { ...x, ...p } : x)) })
            const duesQuery = supplierQuery(l, settle.date), duesLoad = openItems.get(duesQuery), dues = readyItems(duesLoad)
            return [<tr key={i}>
              <td><select aria-label="Loại dòng" value={l.kind} onChange={e => set({ ...blankLine(), kind: e.target.value as SettleLine['kind'] })}><option value="Expense">Chi phí</option><option value="SupplierPayment">Trả nhà cung cấp</option></select></td>
              <td><AccountSelect accounts={accounts} ariaLabel={l.kind === 'Expense' ? 'TK chi phí' : 'TK phải trả'} value={l.accountId} onChange={id => set({ accountId: id, settleLineId: '' })}
                filter={l.kind === 'Expense' ? a => !a.requiresPartner && a.openItemNature === 'None' && a.cashKind === 'None' : a => a.requiresPartner && a.openItemNature === 'Payable'} /></td>
              <td><MoneyInput aria-label={l.invoice ? 'Tiền trước thuế' : 'Số tiền'} size={12} value={l.amount} onChange={e => set({ amount: e.target.value })} /></td>
              <td><input aria-label="Nội dung" value={l.description} onChange={e => set({ description: e.target.value })} /></td>
              <td><input aria-label="Số chứng từ" size={10} value={l.documentNo} onChange={e => set({ documentNo: e.target.value })} /></td>
              <td><input type="date" aria-label="Ngày chứng từ" value={l.documentDate} onChange={e => set({ documentDate: e.target.value })} /></td>
              <td><button aria-label="Xóa dòng" onClick={() => setSettle({ ...settle, lines: settle.lines.filter((_, j) => j !== i) })}>✕</button></td></tr>,
            <tr key={`${i}x`}><td /><td colSpan={6}>{l.kind === 'Expense' ? <>
              <label><input type="checkbox" checked={l.invoice} onChange={e => set({ invoice: e.target.checked })} /> Có hóa đơn GTGT đầu vào</label>
              {l.invoice && <div className="form-row">
                <label>Người bán trong danh mục<PartnerSelect partners={suppliers} value={l.partnerId} onChange={id => { const p = suppliers.find(x => x.id === id); set({ partnerId: id, ...(p ? { sellerName: p.name, sellerTaxCode: p.taxCode ?? '' } : {}) }) }} /></label>
                <label>Người bán<input aria-label="Người bán" value={l.sellerName} onChange={e => set({ sellerName: e.target.value })} /></label>
                <label>MST người bán<input aria-label="MST người bán" size={14} value={l.sellerTaxCode} onChange={e => set({ sellerTaxCode: e.target.value })} /></label>
                <label>Ký hiệu<input aria-label="Ký hiệu hóa đơn" size={9} value={l.series} onChange={e => set({ series: e.target.value })} /></label>
                <label>Thuế suất %<QtyInput aria-label="Thuế suất" size={4} value={l.vatRate} onChange={e => set({ vatRate: e.target.value })} /></label>
                <label>Tiền thuế<MoneyInput aria-label="Tiền thuế" size={10} value={l.vatAmount} onChange={e => set({ vatAmount: e.target.value })} /></label>
                <label>TK thuế<AccountSelect accounts={accounts} ariaLabel="TK thuế" value={l.vatAccountId || (roles.VAT_INPUT ?? '')} onChange={id => set({ vatAccountId: id })} filter={a => a.openItemNature === 'None' && a.cashKind === 'None'} /></label>
                {l.vatRate && parseMoney(l.amount) && !l.vatAmount && <button type="button" onClick={() => { const a = parseMoney(l.amount), r = parseMoney(l.vatRate), v = a && r ? shareOf(a, r, '100') : null; if (v) set({ vatAmount: v }) }}>Tính thuế</button>}
              </div>}</> : <div className="form-row">
                <label>Nhà cung cấp<PartnerSelect partners={suppliers} value={l.partnerId} onChange={id => set({ partnerId: id, settleLineId: '' })} /></label>
                <label>Tất toán khoản phải trả<select aria-label="Khoản phải trả" value={l.settleLineId} disabled={duesLoad?.status !== 'ready'} onChange={e => { const it = dues.find(x => x.journalLineId === e.target.value); set({ settleLineId: e.target.value, ...(it && !l.amount ? { amount: it.open } : {}) }) }}>
                  <option value="">(không chọn)</option>{dues.map(it => <option key={it.journalLineId} value={it.journalLineId}>{it.voucherNumber} · {formatDate(it.postingDate)} · còn {formatMoney(it.open)}</option>)}</select></label>
                <OpenItemState load={duesLoad} what="khoản phải trả" day={formatDate(settle.date)} onRetry={() => openItems.retry(duesQuery)} /></div>}
            </td></tr>]
          })}</tbody>
        </table></div>
        <button onClick={() => setSettle({ ...settle, lines: [...settle.lines, blankLine()] })}>+ Thêm dòng</button>
        <p>Đợt này chi <b>{formatMoney(spent)}</b> · {diff === '0' ? 'Khớp số đang giữ.' : diff.startsWith('-') ? <>Chi vượt <b>{formatMoney(neg(diff))}</b>.</> : <>Còn <b>{formatMoney(diff)}</b> chưa chi.</>}</p>
        {diff !== '0' && <fieldset><legend>Phần chênh lệch</legend>{choices.map(h => <label key={h} style={{ marginRight: 12 }}><input type="radio" name="handling" checked={handling === h} onChange={() => setSettle({ ...settle, handling: h })} /> {HANDLING_VI[h]}</label>)}</fieldset>}
        {(handling === 'REFUND_NOW' || handling === 'EXTRA_NOW') && <div className="form-row"><label>Tài khoản tiền ({handling === 'REFUND_NOW' ? 'nhận lại' : 'chi bổ sung'})<AccountSelect accounts={cashAccounts} value={settle.cash} onChange={id => setSettle({ ...settle, cash: id })} /></label>
          {handling === 'EXTRA_NOW' && isBank(settle.cash) && <label><input type="checkbox" checked={settle.viaOrder} onChange={e => setSettle({ ...settle, viaOrder: e.target.checked })} /> Chuyển khoản bằng ủy nhiệm chi</label>}</div>}
        {handling === 'KEEP' && <p className="muted">Số còn lại vẫn trên TK tạm ứng của nhân viên, chuyển sang mục I.1 của đợt quyết toán sau.</p>}
        {handling === 'PAYROLL' && <><label>Trừ vào khoản lương phải trả<select aria-label="Khoản lương phải trả" value={settle.payrollLineId} disabled={wagesLoad?.status !== 'ready'} onChange={e => setSettle({ ...settle, payrollLineId: e.target.value })}>
          <option value="">(chọn khoản lương)</option>{wages.map(it => <option key={it.journalLineId} value={it.journalLineId}>{it.voucherNumber} · {formatDate(it.postingDate)} · còn {formatMoney(it.open)}</option>)}</select></label>
          {!roles.PAYROLL_PAYABLE && <p className="msg error" role="status">Chưa gán vai trò tài khoản phải trả người lao động (PAYROLL_PAYABLE) ở Thiết lập, tab Vai trò tài khoản.</p>}
          <p><OpenItemState load={wagesLoad} what="khoản lương phải trả" day={formatDate(settle.date)} onRetry={() => openItems.retry(payrollQuery)}
            empty={`Nhân viên chưa có khoản lương phải trả còn mở tại ngày ${formatDate(settle.date)}. Ghi sổ bảng lương trước, hoặc chọn nộp lại tiền, giữ lại trên TK tạm ứng.`} /></p>
          <p className="muted">Ghi Nợ TK phải trả người lao động / Có TK tạm ứng, trừ thẳng vào khoản lương đã chọn: số chờ trả của khoản đó giảm ngay khi ghi sổ.</p></>}
        {(handling === 'EXTRA_NOW' || handling === 'EXTRA_LATER') && <p className="muted">Phần chi vượt ghi Có TK phải trả nhân viên phần chi vượt (khai ở Thiết lập, tab Vai trò tài khoản), TK tạm ứng về 0.{handling === 'EXTRA_LATER' ? ' Sau đó bấm Chi bổ sung để lập phiếu chi hoặc ủy nhiệm chi.' : ''}</p>}
        <div className="form-row"><label>Ngày quyết toán<input type="date" value={settle.date} onChange={e => setSettle(clearPicks({ ...settle, date: e.target.value }))} /></label>
          <label>Ghi chú<input value={settle.note} onChange={e => setSettle({ ...settle, note: e.target.value })} /></label></div>
      </Modal>}

      {view && <AdvanceDetail view={view} files={files} onFiles={() => { void loadFiles() }} onClose={() => setView(null)} />}
    </>
  )
}

/** Giấy đề nghị là chứng từ xin duyệt: chỉ đóng dấu khi đã bị từ chối hoặc hủy. */
const REQUEST_STAMP: Partial<Record<AStatus, string>> = { Rejected: 'BỊ TỪ CHỐI', Cancelled: 'ĐÃ HỦY' }
const roundStamp = (r: Round) => !r.live ? 'ĐÃ ĐẢO' : (r.voucherId && r.voucherState !== 'Posted') || (r.cashVoucherId && r.cashVoucherState !== 'Posted') ? 'CHƯA GHI SỔ QUYẾT TOÁN' : undefined

function AdvanceDetail({ view, files, onFiles, onClose }: { view: View; files: Record<string, number>; onFiles: () => void; onClose: () => void }) {
  const r = view.row
  return (
    <Modal title={`Tạm ứng ${r.number}`} onClose={onClose} footer={<><FormButtons printLabel="In giấy đề nghị" excelLabel="Excel giấy đề nghị" label={`Giấy đề nghị tạm ứng ${r.number}`} fileName={`${r.number}_de_nghi`} load={async () => { const data = await loadFormPrint('03-TT', r.requestDate); return { data, form: advanceRequestForm(view, data, REQUEST_STAMP[r.status]) } }} /><button onClick={onClose}>Đóng</button></>}>
      <p><b>{r.employeeCode} – {r.employeeName}</b>{r.department ? ` · ${r.department}` : ''} · {formatMoney(r.amount)} · {stateText(r)}</p>
      <p>Lý do: {r.purpose} · Hạn quyết toán {formatDate(r.dueDate)}{view.decisionNote ? ` · Ghi chú duyệt: ${view.decisionNote}` : ''}</p>
      {view.overdueOverride && <p className="msg">Duyệt khi nhân viên còn khoản quá hạn, lý do: {view.overdueOverride}</p>}
      <p>Đã chi {formatMoney(r.paid)}{r.refunded !== '0' ? ` · đã nộp lại ${formatMoney(r.refunded)}` : ''}{r.payroll !== '0' ? ` · trừ lương ${formatMoney(r.payroll)}` : ''}{r.extraPaid !== '0' ? ` · chi bổ sung ${formatMoney(r.extraPaid)}` : ''} · còn {formatMoney(r.outstanding)}</p>
      {view.payments.length > 0 && <p>Chứng từ chi: {view.payments.map(p => `${p.number} (${formatDate(p.date)}, ${formatMoney(p.amount)})`).join('; ')}{r.paymentOrderNumber ? ` · ủy nhiệm chi ${r.paymentOrderNumber}` : ''}</p>}
      <HoldingsNote list={view.holdings} />
      <PhotosToggle entityType="advance" entityId={r.id} count={files[r.id] ?? 0} onChange={onFiles} />
      {view.rounds.length > 0 && <div className="scroll"><table className="grid"><thead><tr><th>Đợt</th><th>Ngày</th><th className="num">Đã chi</th><th>Phần chênh lệch</th><th>Chứng từ</th><th /></tr></thead>
        <tbody>{view.rounds.map(x => <tr key={x.id} style={x.live ? undefined : { textDecoration: 'line-through' }}><td>{x.roundNo}{x.isFinal ? ' (cuối)' : ''}</td><td>{formatDate(x.date)}</td><td className="num">{formatMoney(x.spent)}</td>
          <td>{HANDLING_VI[x.handling] ?? x.handling}{[x.refund, x.payroll, x.extra].find(v => v !== '0') ? ` ${formatMoney([x.refund, x.payroll, x.extra].find(v => v !== '0')!)}` : ''}</td>
          <td>{[x.voucherNumber, x.cashVoucherNumber, x.paymentOrderNumber && `UNC ${x.paymentOrderNumber}`].filter(Boolean).join(', ')}</td>
          <td style={{ whiteSpace: 'nowrap' }}><FormButtons printLabel="In 04-TT" excelLabel="Excel 04-TT" label={`Giấy thanh toán tạm ứng ${r.number} đợt ${x.roundNo}`} fileName={`${r.number}_thanh_toan_dot_${x.roundNo}`}
            load={async () => { const data = await loadFormPrint('04-TT', x.date); return { data, form: advanceSettleForm(view, data, roundStamp(x), x.roundNo) } }} />
            <PhotosToggle entityType="advance_settlement" entityId={x.id} count={files[x.id] ?? 0} onChange={onFiles} /></td></tr>)}</tbody></table></div>}
      {view.lines.length > 0 && <div className="scroll"><table className="grid"><thead><tr><th>Đợt</th><th>TK</th><th>Nội dung</th><th>Chứng từ, hóa đơn</th><th className="num">Số tiền</th><th className="num">Thuế GTGT</th></tr></thead>
        <tbody>{view.lines.map(l => <tr key={l.lineNo}><td>{l.round ?? 1}</td><td>{l.expenseAccountCode}{l.partnerCode ? ` · ${l.partnerCode}` : ''}</td><td>{l.description}</td>
          <td>{l.invoiceSeries ? `${l.invoiceSeries} ` : ''}{l.documentNo}{l.documentDate ? ` · ${formatDate(l.documentDate)}` : ''}{l.sellerTaxCode ? ` · MST ${l.sellerTaxCode}` : ''}</td>
          <td className="num">{formatMoney(l.amount)}</td><td className="num">{l.vatAmount === '0' ? '' : formatMoney(l.vatAmount)}</td></tr>)}</tbody></table></div>}
    </Modal>
  )
}

// ====================================================================== kiểm kê quỹ

interface CRow { id: string; number: string; cashAccountId: string; cashAccountCode: string; countDate: string; status: 'Draft' | 'Confirmed' | 'Cancelled'; countedTotal: string; currency: string | null; bookValue: string | null; bookBalance: string | null; difference: string | null; adjustmentVoucherNumber: string | null; adjustmentPending: boolean; note: string | null }
interface CView { row: CRow; participants: string | null; cancelReason: string | null; lines: { denomination: string; quantity: number; amount: string }[]; createdByName: string | null; confirmedByName: string | null }
const DENOMS = ['500000', '200000', '100000', '50000', '20000', '10000', '5000', '2000', '1000', '500']
/** Mệnh giá tiền giấy đang lưu hành của từng loại ngoại tệ; loại khác nhập thêm mệnh giá ở dòng trống. */
const FOREIGN_DENOMS: Record<string, string[]> = { USD: ['100', '50', '20', '10', '5', '2', '1'], EUR: ['500', '200', '100', '50', '20', '10', '5'], CNY: ['100', '50', '20', '10', '5', '1'], JPY: ['10000', '5000', '2000', '1000'] }
const denomsOf = (currency: string) => (currency ? FOREIGN_DENOMS[currency] ?? [] : DENOMS)
const CSTATUS_VI = { Draft: 'Nháp (chờ xác nhận)', Confirmed: 'Đã xác nhận', Cancelled: 'Đã hủy' } as const
const mul = (denom: string, qty: string) => mulMoney([denom, String(parseWholeNumber(qty) ?? 0)], 4) ?? '0'

/** Tiền thừa bằng ngoại tệ chưa có giá trị trên sổ nên phải nhập tỷ giá; tiền thiếu dùng tỷ giá bình quân của quỹ. */
const needRate = (r: CRow) => !!r.currency && !!r.difference && !r.difference.startsWith('-')
const adjustRate = (text: string, currency: string) => { const r = parseRate(text); if (!r || r === '0') throw new Error(`Nhập tỷ giá ghi sổ của ${currency}.`); return r }

/** Kiểm kê quỹ tiền mặt: đếm theo mệnh giá, xác nhận (người khác) chốt số dư sổ quỹ và chênh lệch, lập chứng từ xử lý chênh lệch, in biên bản. */
export function CashCountView() {
  const { accounts } = useCatalog()
  const cash = accounts.filter(a => a.cashKind === 'Cash')
  const [rows, setRows] = useState<CRow[]>([])
  const [f, pf, cf] = useFilterState('cashcount')
  const [form, setForm] = useState<{ cash: string; date: string; currency: string; other: string; qty: Record<string, string>; note: string; people: string } | null>(() => (wantsNew() ? blankCount() : null))
  const [view, setView] = useState<CView | null>(null)
  const [adjust, setAdjust] = useState<{ row: CRow; date: string; rate: string } | null>(null)
  const [info, setInfo] = useState<Info>(null)
  const { busy, error, run, setError } = useAction()
  const dirty = useOpenGuard(form, form ? 'new' : null)
  const load = useCallback(() => run(async () => setRows(await get<CRow[]>(`/cash-counts?from=${f.from}&to=${f.to}`))), [run, f.from, f.to])
  useEffect(() => { load() }, [load])
  const act = (msg: string, fn: () => Promise<unknown>) => run(async () => { await fn(); setInfo(msg); await load(); setView(null) })
  const shown = rows.filter(r => (!f.chip || (f.chip === 'diff' ? !!r.difference && r.difference !== '0' : r.status === f.chip)) && matchesQuery(`${r.number} ${r.cashAccountCode} ${r.note ?? ''}`, null, f.q))
  // Mệnh giá không có trong danh sách (tiền xu, mệnh giá cũ): một dòng tự nhập.
  const odd = form ? parseMoney(form.other) : null, denoms = form ? [...denomsOf(form.currency), ...(odd && odd !== '0' && !denomsOf(form.currency).includes(odd) ? [odd] : [])] : []
  const total = form ? addMoney(denoms.map(d => mul(d, form.qty[d] ?? ''))) : '0'
  const save = () => run(async () => {
    if (!form) return
    const c = form.cash || cash[0]?.id
    if (!c) { setError(new Error('Chọn tài khoản quỹ.')); return }
    if (form.other.trim() && !odd) { setError(new Error('Mệnh giá khác không hợp lệ.')); return }
    const wrong = denoms.find(d => form.qty[d]?.trim() && parseWholeNumber(form.qty[d]) == null)
    if (wrong) { setError(new Error(`Số tờ mệnh giá ${formatMoney(wrong)} phải là số nguyên (chỉ gồm chữ số).`)); return }
    const lines = denoms.map(d => ({ denomination: d, quantity: parseWholeNumber(form.qty[d] ?? '') ?? 0 })).filter(l => l.quantity > 0)
    if (lines.length === 0) { setError(new Error('Nhập số tờ ít nhất một mệnh giá.')); return }
    await post('/cash-counts', { cashAccountId: c, countDate: form.date, currency: form.currency || null, lines, note: form.note || null, participants: form.people || null })
    setForm(null); setInfo(`Đã lập biên bản kiểm kê quỹ (nháp) — ${who()} xác nhận để chốt số dư sổ quỹ.`); await load()
  })

  return (
    <>
      <div className="toolbar"><h2>Kiểm kê quỹ tiền mặt</h2>
        <button onClick={() => load()} disabled={busy}>Tải lại</button>
        <button className="primary" onClick={() => setForm(blankCount())}>Lập biên bản kiểm kê</button></div>
      <ErrorBox error={error} />
      {!error && <DoneMsg done={info} />}
      <SmartFilter label="Kiểm kê quỹ" state={f} patch={pf} clear={cf} dateLabel="ngày kiểm kê" shown={shown.length} total={rows.length} placeholder="Tìm số biên bản, tài khoản, ghi chú"
        chips={[{ key: 'Draft', label: 'Chờ xác nhận', count: rows.filter(r => r.status === 'Draft').length }, { key: 'Confirmed', label: 'Đã xác nhận', count: rows.filter(r => r.status === 'Confirmed').length },
          { key: 'diff', label: 'Có chênh lệch', count: rows.filter(r => r.difference && r.difference !== '0').length }]} />
      <div className="scroll"><table className="grid">
        <thead><tr><th>Số</th><th>Ngày</th><th>Quỹ</th><th className="num">Kiểm đếm</th><th className="num">Sổ quỹ</th><th className="num">Chênh lệch</th><th>Trạng thái</th><th /></tr></thead>
        <tbody>{shown.map(r => <tr key={r.id}><td>{r.number}</td><td>{formatDate(r.countDate)}</td><td>{r.cashAccountCode}</td><td className="num">{formatMoney(r.countedTotal)}{r.currency && ` ${r.currency}`}</td>
          <td className="num">{r.bookBalance == null ? '' : formatMoney(r.bookBalance)}</td>
          <td className="num" style={{ color: r.difference && r.difference !== '0' ? 'var(--danger, #c0392b)' : undefined }}>{r.difference == null ? '' : r.difference === '0' ? 'Khớp' : `${r.difference.startsWith('-') ? 'Thiếu ' : 'Thừa '}${formatMoney(r.difference.replace('-', ''))}`}</td>
          <td>{CSTATUS_VI[r.status]}{r.adjustmentVoucherNumber ? ` · xử lý ${r.adjustmentVoucherNumber}${r.adjustmentPending ? ' (chờ ghi sổ)' : ''}` : ''}</td>
          <td style={{ whiteSpace: 'nowrap' }}>
            {r.status === 'Draft' && <button className="primary" disabled={busy} onClick={() => act('Đã xác nhận biên bản; số dư sổ quỹ đã chốt.', () => post(`/cash-counts/${r.id}/confirm`))}>Xác nhận</button>}
            {r.status === 'Confirmed' && r.difference && r.difference !== '0' && !r.adjustmentVoucherNumber && <button disabled={busy} onClick={() => setAdjust({ row: r, date: r.countDate, rate: '' })}>Xử lý chênh lệch</button>}
            {r.status !== 'Cancelled' && !r.adjustmentVoucherNumber && <button disabled={busy} onClick={async () => { const n = await askText('Lý do hủy biên bản:'); if (n?.trim()) act('Đã hủy biên bản.', () => post(`/cash-counts/${r.id}/cancel`, { reason: n.trim() })) }}>Hủy</button>}
            <button onClick={() => run(async () => setView(await get<CView>(`/cash-counts/${r.id}`)))}>Xem / In</button></td></tr>)}
          {shown.length === 0 && <tr><td colSpan={8} className="muted">Chưa có biên bản kiểm kê quỹ trong khoảng ngày.</td></tr>}</tbody>
      </table></div>

      {form && <Modal title="Biên bản kiểm kê quỹ" onClose={() => setForm(null)} busy={busy} dirty={dirty}
        footer={<><ModalClose disabled={busy} /><button className="primary" disabled={busy} onClick={save}>Lưu biên bản</button></>}>
        <div className="form-row"><label>Quỹ<AccountSelect accounts={cash} value={form.cash || cash[0]?.id || ''} onChange={id => setForm({ ...form, cash: id })} /></label>
          <label>Loại tiền<CurrencySelect value={form.currency} onChange={currency => setForm({ ...form, currency, qty: {}, other: '' })} /></label>
          <label>Ngày kiểm kê<input type="date" value={form.date} onChange={e => setForm({ ...form, date: e.target.value })} /></label></div>
        <table className="grid"><thead><tr><th className="num">Mệnh giá</th><th className="num">Số tờ</th><th className="num">Thành tiền</th></tr></thead>
          <tbody>{denoms.map(d => <tr key={d}><td className="num">{formatMoney(d)}</td>
            <td className="num"><input className="num" aria-label={`Số tờ ${formatMoney(d)}`} inputMode="numeric" size={6} value={form.qty[d] ?? ''} onChange={e => setForm({ ...form, qty: { ...form.qty, [d]: e.target.value } })} /></td>
            <td className="num">{formatMoney(mul(d, form.qty[d] ?? ''))}</td></tr>)}</tbody>
          <tfoot><tr><td colSpan={2}><b>Tổng kiểm đếm{form.currency && ` (${form.currency})`}</b></td><td className="num"><b>{formatMoney(total)}</b></td></tr></tfoot></table>
        <label>Mệnh giá khác<MoneyInput size={10} value={form.other} onChange={e => setForm({ ...form, other: e.target.value })} /></label>
        <label style={{ display: 'block' }}>Thành phần kiểm kê<input style={{ width: '100%' }} value={form.people} placeholder="Thủ quỹ, kế toán trưởng, …" onChange={e => setForm({ ...form, people: e.target.value })} /></label>
        <label style={{ display: 'block' }}>Ghi chú<input style={{ width: '100%' }} value={form.note} onChange={e => setForm({ ...form, note: e.target.value })} /></label>
      </Modal>}

      {adjust && <Modal title={`Xử lý chênh lệch ${adjust.row.number}`} onClose={() => setAdjust(null)} busy={busy}
        footer={<><ModalClose disabled={busy} /><button className="primary" disabled={busy} onClick={() => run(async () => {
          const v = await post<{ id: string; number: string }>(`/cash-counts/${adjust.row.id}/adjust`, { date: adjust.date, exchangeRate: needRate(adjust.row) ? adjustRate(adjust.rate, adjust.row.currency!) : null })
          setAdjust(null); setInfo({ text: `Đã lập chứng từ xử lý chênh lệch ${v.number} (nháp) — duyệt và ghi sổ ở màn Chứng từ.`, links: [voucherLink(v.id, v.number)] }); await load()
        })}>Lập chứng từ</button></>}>
        <p>Chênh lệch: <b>{adjust.row.difference?.startsWith('-') ? 'thiếu' : 'thừa'} {formatMoney((adjust.row.difference ?? '0').replace('-', ''))}{adjust.row.currency && ` ${adjust.row.currency}`}</b>. {adjust.row.currency && (needRate(adjust.row) ? 'Tiền thừa ghi theo tỷ giá nhập dưới đây. ' : 'Tiền thiếu ghi giảm theo tỷ giá bình quân gia quyền của quỹ. ')}Hạch toán qua vai trò tài khoản CASH_SHORTAGE (thiếu) / CASH_SURPLUS (thừa) — cần ánh xạ ở Thiết lập › Vai trò tài khoản.</p>
        <label>Ngày hạch toán<input type="date" value={adjust.date} onChange={e => setAdjust({ ...adjust, date: e.target.value })} /></label>
        {needRate(adjust.row) && <label>Tỷ giá ghi sổ ({adjust.row.currency})<QtyInput className="num" size={10} value={adjust.rate} onChange={e => setAdjust({ ...adjust, rate: e.target.value })} /></label>}
      </Modal>}

      {view && <CashCountDetail view={view} onClose={() => setView(null)} />}
    </>
  )
}

function CashCountDetail({ view, onClose }: { view: CView; onClose: () => void }) {
  const r = view.row
  const diff = r.difference
  return (
    <Modal title={`Biên bản ${r.number}`} onClose={onClose} footer={<><FormButtons printLabel="In biên bản" label={`Bảng kiểm kê quỹ ${r.number}`} fileName={r.number} load={async () => { const data = await loadFormPrint(r.currency ? '08b-TT' : '08a-TT', r.countDate); return { data, form: cashCountForm(view, data, r.status === 'Confirmed' ? undefined : CSTATUS_VI[r.status].toUpperCase()) } }} /><button onClick={onClose}>Đóng</button></>}>
      <p>Quỹ <b>{r.cashAccountCode}</b>{r.currency && ` (${r.currency})`} ngày {formatDate(r.countDate)} · {CSTATUS_VI[r.status]}{view.cancelReason ? ` · Lý do hủy: ${view.cancelReason}` : ''}</p>
      <table className="grid"><thead><tr><th className="num">Mệnh giá</th><th className="num">Số tờ</th><th className="num">Thành tiền</th></tr></thead>
        <tbody>{view.lines.map(l => <tr key={l.denomination}><td className="num">{formatMoney(l.denomination)}</td><td className="num">{l.quantity}</td><td className="num">{formatMoney(l.amount)}</td></tr>)}</tbody>
        <tfoot><tr><td colSpan={2}><b>Tổng kiểm đếm</b></td><td className="num"><b>{formatMoney(r.countedTotal)}</b></td></tr></tfoot></table>
      {r.bookBalance != null && <p>Số dư sổ quỹ: <b>{formatMoney(r.bookBalance)}{r.currency && ` ${r.currency}`}</b>{r.currency && r.bookValue != null && ` (giá trị ghi sổ ${formatMoney(r.bookValue)} VND)`} · Chênh lệch: <b>{diff === '0' ? 'khớp' : `${diff?.startsWith('-') ? 'thiếu' : 'thừa'} ${formatMoney((diff ?? '0').replace('-', ''))}`}</b></p>}
    </Modal>
  )
}
