import { ItemSelect } from './ItemSelect'
import { useEffect, useState } from 'react'
import { get, type Account } from './api'
import { journalBook, mainLedgerBook, type BookHead, type JournalBook, type MainLedger } from './bookform'
import { BookExport, BookTable, ErrorBox, ShowHint } from './common'
import { useFresh } from './fresh'
import { useAction, useCatalog } from './hooks'
import { TYPE_VI } from './labels'
import { formatDate, monthStart, today } from './money'
import { navStore } from './nav'

/** Sổ Nhật ký chung (S03a). Cột đối tượng và loại chứng từ chỉ có trên màn hình, không thuộc mẫu. */
export function GeneralJournalView() {
  const [from, setFrom] = useState(monthStart()), [to, setTo] = useState(today())
  const { value: data, ready, load } = useFresh<{ journal: JournalBook; head: BookHead }>(`${from}|${to}`)
  const { busy, error, run } = useAction()
  const show = () => run(() => load(async () => { const head = get<BookHead>(`/reports/book-head?asOf=${to}`); return { journal: await get<JournalBook>(`/reports/general-journal?from=${from}&to=${to}`), head: await head } }))
  const book = data && journalBook(data.journal), rows = data?.journal.rows ?? []
  return (
    <>
      <div className="toolbar">
        <h2>Sổ Nhật ký chung</h2>
        <label>Từ ngày<input type="date" value={from} onChange={e => setFrom(e.target.value)} /></label>
        <label>Đến ngày<input type="date" value={to} onChange={e => setTo(e.target.value)} /></label>
        <button className="primary" disabled={busy} onClick={show}>Xem</button>
        {book && <BookExport book={book} regime={data.head.regime} fileName={`So_nhat_ky_chung_${from}_${to}`} sheet="S03a-DN" disabled={!ready} />}
      </div>
      <ErrorBox error={error} />
      <ShowHint shown={book || busy || error} />
      {book && rows.length === 0 && <p className="muted">Không có bút toán trong khoảng ngày.</p>}
      {book && <BookTable book={book} extra={[{ header: 'Đối tượng', cell: i => rows[i].partnerCode }, { header: 'Loại chứng từ', cell: i => TYPE_VI[rows[i].voucherType] ?? rows[i].voucherType }]} />}
      {book && <p className="muted">Số thứ tự dòng đếm từ ngày {formatDate(data.journal.yearStart)}; Sổ Cái dẫn về số này. Ghi sổ thêm chứng từ ở ngày trước thì số thứ tự các dòng sau thay đổi, nên in sổ khi kỳ đã khóa.</p>}
    </>
  )
}

/** Tài khoản xếp theo cây, tài khoản con thụt vào dưới tài khoản cha. */
function accountTree(accounts: Account[], keep: string) {
  const byId = new Map(accounts.map(a => [a.id, a]))
  const depth = (a: Account) => { let n = 0, p = a.parentId; while (p && byId.has(p)) { n++; p = byId.get(p)!.parentId } return n }
  return accounts.filter(a => a.isActive || a.id === keep).map(a => ({ id: a.id, code: a.code, name: a.name, label: `${'\u00a0\u00a0'.repeat(depth(a))}${a.code} – ${a.name}` }))
}

/** Sổ Cái (S03b) của một tài khoản bất kỳ; tài khoản tổng hợp gồm cả các tài khoản con. */
export function MainLedgerView() {
  const { accounts } = useCatalog()
  const [jump] = useState(() => navStore.intent?.ledger)
  const [accountId, setAccountId] = useState(jump?.accountId ?? '')
  const [from, setFrom] = useState(jump?.from ?? monthStart()), [to, setTo] = useState(jump?.to ?? today())
  const { value: data, ready, load } = useFresh<{ ledger: MainLedger; head: BookHead }>(`${accountId}|${from}|${to}`)
  const { busy, error, run } = useAction()
  const show = () => run(() => load(async () => { const head = get<BookHead>(`/reports/book-head?asOf=${to}`); return { ledger: await get<MainLedger>(`/reports/main-ledger?accountId=${accountId}&from=${from}&to=${to}`), head: await head } }))
  // oxlint-disable-next-line react-hooks/exhaustive-deps -- mở từ dòng tài khoản tổng hợp của bảng cân đối: hiện sổ ngay, một lần
  useEffect(() => { if (jump) show() }, [])
  const book = data && mainLedgerBook(data.ledger)
  return (
    <>
      <div className="toolbar">
        <h2>Sổ Cái</h2>
        <label>Tài khoản<ItemSelect items={accountTree(accounts, accountId)} value={accountId} onChange={setAccountId} /></label>
        <label>Từ ngày<input type="date" value={from} onChange={e => setFrom(e.target.value)} /></label>
        <label>Đến ngày<input type="date" value={to} onChange={e => setTo(e.target.value)} /></label>
        <button className="primary" disabled={busy || !accountId} onClick={show}>Xem</button>
        {book && <BookExport book={book} regime={data.head.regime} fileName={`So_cai_${data.ledger.accountCode}_${from}_${to}`} sheet="S03b-DN" disabled={!ready} />}
      </div>
      <ErrorBox error={error} />
      <ShowHint shown={book || busy || error} need={!accountId && 'tài khoản'} />
      {book && <BookTable book={book} />}
      {book && <p className="muted">Lũy kế từ đầu quý tính từ ngày {formatDate(data.ledger.quarterStart)}. Muốn có số dư cuối từng tháng thì xem từng tháng. Cột trang số của Nhật ký chung để trống, ghi tay sau khi in Nhật ký chung.</p>}
    </>
  )
}
