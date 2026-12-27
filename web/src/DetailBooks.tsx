import { useEffect, useState } from 'react'
import { accountTree } from './accounttree'
import { get } from './api'
import { capitalBook, constructionBook, costCardBook, expenseBook, salesBook, type Book, type BookHead, type CapitalBook, type ConstructionBook, type CostCard, type ExpenseBook, type SalesBook } from './bookform'
import { BookExport, BookTable, ErrorBox } from './common'
import { useFresh } from './fresh'
import { useAction, useCatalog } from './hooks'
import { ItemSelect } from './ItemSelect'
import { monthStart, today } from './money'
import { navStore } from './nav'
import { intentTab } from './opentarget'
import { useRemembered } from './remember'

const BOOKS = { 'S35-DN': 'Sổ chi tiết bán hàng', 'S36-DN': 'Sổ chi phí sản xuất, kinh doanh', 'S37-DN': 'Thẻ tính giá thành sản phẩm, dịch vụ', 'S51-DN': 'Sổ theo dõi vốn đầu tư của chủ sở hữu', 'S52-DN': 'Sổ chi phí đầu tư xây dựng' } as const
type Form = keyof typeof BOOKS
interface CostObject { id: string; code: string; name: string }
type Loaded = { form: 'S35-DN'; d: SalesBook } | { form: 'S36-DN'; d: ExpenseBook } | { form: 'S37-DN'; d: CostCard } | { form: 'S51-DN'; d: CapitalBook } | { form: 'S52-DN'; d: ConstructionBook }

function read(form: Form, from: string, to: string, account: string, item: string, object: string, byCounter: boolean): Promise<Loaded> {
  const days = `from=${from}&to=${to}`
  switch (form) {
    case 'S35-DN': return get<SalesBook>(`/reports/sales-book?${days}${item && `&itemId=${item}`}`).then(d => ({ form, d }))
    case 'S36-DN': return get<ExpenseBook>(`/reports/expense-book?accountId=${account}&${days}&byCounter=${byCounter}`).then(d => ({ form, d }))
    case 'S37-DN': return get<CostCard>(`/reports/cost-card?costObjectId=${object}&${days}`).then(d => ({ form, d }))
    case 'S51-DN': return get<CapitalBook>(`/reports/capital-book?${days}`).then(d => ({ form, d }))
    case 'S52-DN': return get<ConstructionBook>(`/reports/construction-book?accountId=${account}&${days}`).then(d => ({ form, d }))
  }
}

/** Các sổ chi tiết chia cột theo Phụ lục III: bán hàng, chi phí, giá thành, vốn chủ sở hữu, đầu tư xây dựng. */
export function DetailBooksView() {
  const { accounts } = useCatalog()
  const [asked] = useState(() => intentTab<Form | ''>(['S35-DN', 'S36-DN', 'S37-DN', 'S51-DN', 'S52-DN', ''], ''))
  const [w, setW] = useRemembered('detailbooks', () => ({ from: monthStart(), to: today(), expense: '', building: '', item: '', object: '', byCounter: false, workshop: '' }))
  const [form, setForm] = useRemembered<Form>('detailbooks.form', () => 'S35-DN', asked || undefined)
  const [objects, setObjects] = useState<CostObject[] | null>(null)
  const account = form === 'S36-DN' ? w.expense : form === 'S52-DN' ? w.building : ''
  const key = [form, w.from, w.to, account, form === 'S35-DN' ? w.item : '', form === 'S37-DN' ? w.object : '', form === 'S36-DN' && w.byCounter ? '1' : ''].join('|')
  const { value: data, ready, load } = useFresh<Loaded & { head: BookHead }>(key)
  const [products, setProducts] = useState<SalesBook['items']>([])
  const { busy, error, run } = useAction()
  const missing = form === 'S36-DN' && !w.expense ? 'Chọn tài khoản chi phí để xem sổ.' : form === 'S52-DN' && !w.building ? 'Chọn tài khoản 241 của dự án, công trình để xem sổ.' : form === 'S37-DN' && !w.object ? 'Chọn đối tượng tính giá thành để xem thẻ.' : ''
  const valid = w.from >= '1900' && w.from <= w.to && !missing
  useEffect(() => { if (form === 'S37-DN' && !objects) void run(async () => setObjects(await get<CostObject[]>('/production/cost-objects'))) }, [form, objects, run])
  useEffect(() => { if (!valid) return
    const [f, from, to, acc, item, object, counter] = key.split('|')
    void run(() => load(async () => {
      const head = get<BookHead>(`/reports/book-head?asOf=${to}`), book = await read(f as Form, from, to, acc, item, object, counter === '1')
      if (book.form === 'S35-DN') setProducts(book.d.items)
      return { ...book, head: await head }
    })) }, [run, load, key, valid])

  const set = (more: Partial<typeof w>) => setW(x => ({ ...x, ...more }))
  const product = products.find(p => p.itemId === w.item)
  const book: Book | null = !data ? null : data.form === 'S35-DN' ? salesBook(data.d, product ? `${product.code} – ${product.name}` : '') : data.form === 'S36-DN' ? expenseBook(data.d, w.workshop)
    : data.form === 'S37-DN' ? costCardBook(data.d) : data.form === 'S51-DN' ? capitalBook(data.d) : constructionBook(data.d)
  const rows = data && data.form !== 'S37-DN' ? data.d.rows : []
  return <>
    <div className="toolbar">
      <h2>Sổ chi phí, vốn, bán hàng</h2>
      <label>Sổ<select value={form} onChange={e => setForm(e.target.value as Form)}>{Object.entries(BOOKS).map(([k, name]) => <option key={k} value={k}>{name} ({k})</option>)}</select></label>
      <label>Từ ngày<input type="date" value={w.from} onChange={e => set({ from: e.target.value })} /></label>
      <label>Đến ngày<input type="date" value={w.to} onChange={e => set({ to: e.target.value })} /></label>
      {form === 'S35-DN' && <label>Mặt hàng<ItemSelect items={products.map(p => ({ id: p.itemId, code: p.code, name: p.name }))} value={w.item} onChange={item => set({ item })} empty="Tất cả mặt hàng có bán" /></label>}
      {form === 'S36-DN' && <label>Tài khoản<ItemSelect items={accountTree(accounts, w.expense)} value={w.expense} onChange={expense => set({ expense })} /></label>}
      {form === 'S52-DN' && <label>Tài khoản<ItemSelect items={accountTree(accounts, w.building)} value={w.building} onChange={building => set({ building })} /></label>}
      {form === 'S37-DN' && <label>Đối tượng giá thành<ItemSelect items={objects ?? []} value={w.object} onChange={object => set({ object })} /></label>}
      {form === 'S36-DN' && <label>Chia cột<select value={w.byCounter ? 'counter' : 'sub'} onChange={e => set({ byCounter: e.target.value === 'counter' })}><option value="sub">Theo tài khoản chi tiết</option><option value="counter">Theo tài khoản đối ứng</option></select></label>}
      {form === 'S36-DN' && <label>Tên phân xưởng<input value={w.workshop} placeholder="để trống nếu không có" onChange={e => set({ workshop: e.target.value })} /></label>}
      {book && <BookExport book={book} regime={data!.head.regime} fileName={`${book.no}_${w.from}_${w.to}`} sheet={book.no!} disabled={!ready} />}
    </div>
    <ErrorBox error={error} />
    {missing && <p className="muted">{missing}</p>}
    {!book && busy && !missing && <p className="muted">Đang tải số liệu…</p>}
    {book && data!.form !== 'S37-DN' && rows.length === 0 && <p className="muted">Không có bút toán trong khoảng ngày.</p>}
    {book && <BookTable book={book} onRow={i => { const r = rows[i]; if (r) navStore.go?.('vouchers', undefined, { open: { type: 'voucher', id: r.voucherId } }) }} />}
  </>
}
