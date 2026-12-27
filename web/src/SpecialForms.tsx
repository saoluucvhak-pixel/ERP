import { useEffect, useState } from 'react'
import { get } from './api'
import { SPECIAL, specialBook, type BookHead, type SpecialForm, type SpecialKey } from './bookform'
import { BookExport, BookTable, ErrorBox } from './common'
import { useFresh } from './fresh'
import { useAction, useCatalog } from './hooks'
import { monthStart, today } from './money'
import { navStore } from './nav'
import { intentTab } from './opentarget'
import { useRemembered } from './remember'

/** Sổ nhật ký thu tiền, chi tiền, mua hàng, bán hàng theo mẫu S03a1 đến S03a4. */
export function SpecialFormsView() {
  const { accounts } = useCatalog()
  const fresh = (journal: SpecialKey) => ({ journal, from: monthStart(), to: today(), accountId: '', columns: [] as string[] })
  const [asked] = useState(() => intentTab<SpecialKey | ''>(['CashReceipts', 'CashPayments', 'Purchases', 'Sales', ''], ''))
  const [w, setW] = useRemembered('specialforms', () => fresh('CashReceipts'), asked ? fresh(asked) : undefined)
  const key = `${w.journal}|${w.from}|${w.to}|${w.accountId}|${w.columns.join(',')}`
  const { value: data, ready, load } = useFresh<{ form: SpecialForm; head: BookHead }>(key)
  const [picking, setPicking] = useState(false)
  const { busy, error, run } = useAction()
  const money = w.journal === 'CashReceipts' || w.journal === 'CashPayments', valid = w.from >= '1900' && w.from <= w.to
  useEffect(() => { if (!valid) return
    const [journal, from, to, accountId, columns] = key.split('|')
    void run(() => load(async () => { const extra = (accountId && `&accountId=${accountId}`) + (columns && `&columns=${columns}`), head = get<BookHead>(`/reports/book-head?asOf=${to}`); return { form: await get<SpecialForm>(`/reports/special-journal-form?journal=${journal}&from=${from}&to=${to}${extra}`), head: await head } })) }, [run, load, key, valid])
  const form = data?.form, book = form && specialBook(form)
  const slots = form ? SPECIAL[form.journal].slots - (form.journal === 'Sales' ? 1 : 0) : 0, canPick = !!form?.hasOther && form.choices.length > 0
  const pick = (i: number, id: string) => { const next = form!.columns.map(c => c.accountId); if (id) next[i] = id; else next.splice(i, 1); setW(x => ({ ...x, columns: [...new Set(next.filter(Boolean))] })) }
  return <>
    <div className="toolbar">
      <label>Sổ<select value={w.journal} onChange={e => setW(x => ({ ...x, journal: e.target.value as SpecialKey, accountId: '', columns: [] }))}>{Object.entries(SPECIAL).map(([k, s]) => <option key={k} value={k}>{s.title.replace('Sổ Nhật ký ', 'Nhật ký ')} ({s.no})</option>)}</select></label>
      <label>Từ ngày<input type="date" value={w.from} onChange={e => setW(x => ({ ...x, from: e.target.value }))} /></label>
      <label>Đến ngày<input type="date" value={w.to} onChange={e => setW(x => ({ ...x, to: e.target.value }))} /></label>
      {money && <label>Tài khoản tiền<select value={w.accountId} onChange={e => setW(x => ({ ...x, accountId: e.target.value, columns: [] }))}><option value="">Tất cả tiền mặt, tiền gửi</option>
        {accounts.filter(a => a.isActive && a.isPostable && (a.cashKind === 'Cash' || a.cashKind === 'Bank')).map(a => <option key={a.id} value={a.id}>{a.code} – {a.name}</option>)}</select></label>}
      {canPick && <button onClick={() => setPicking(p => !p)}>Chọn cột tài khoản</button>}
      {book && <BookExport book={book} regime={data.head.regime} fileName={`${book.title.normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/ /g, '_')}_${w.from}_${w.to}`} sheet={book.no!} disabled={!ready} />}
    </div>
    <ErrorBox error={error} />
    {canPick && picking && <div className="toolbar">{Array.from({ length: slots }, (_, i) => <label key={i}>Cột tài khoản {i + 1}<select value={form.columns[i]?.accountId ?? ''} disabled={i > form.columns.length} onChange={e => pick(i, e.target.value)}><option value="">— để trống —</option>
      {form.choices.map(c => <option key={c.accountId} value={c.accountId}>{c.code} – {c.name}</option>)}</select></label>)}
      {w.columns.length > 0 && <button onClick={() => setW(x => ({ ...x, columns: [] }))}>Chọn tự động</button>}</div>}
    {!book && busy && <p className="muted">Đang tải số liệu…</p>}
    {book && form.rows.length === 0 && <p className="muted">Không có bút toán của sổ này trong khoảng ngày.</p>}
    {book && <BookTable book={book} onRow={i => navStore.go?.('vouchers', undefined, { open: { type: 'voucher', id: form.rows[i].voucherId } })} />}
    {book && <p className="muted">Mỗi bút toán chỉ ghi ở một sổ, theo thứ tự thu tiền, chi tiền, bán hàng, mua hàng. Sổ Nhật ký chung in từ phần mềm đã gồm mọi nghiệp vụ, kể cả nghiệp vụ ở các sổ này.</p>}
  </>
}
