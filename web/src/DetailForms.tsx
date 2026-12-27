import { useCallback, useEffect, useState } from 'react'
import { choices } from './active'
import { get } from './api'
import { capitalBook, constructionBook, costCardBook, costDetailBook, detailForms, salesDetailBook, vatPayableBook, vatReliefBook, type Book, type BookHead, type CapitalBook, type ConstructionBook, type ConstructionProject, type CostBook, type CostCard, type DetailForm, type SalesBook, type VatPayableBook, type VatReliefBook } from './bookform'
import { BookExport, BookTable, DoneMsg, ErrorBox } from './common'
import { ConstructionSetup } from './Construction'
import { useFresh } from './fresh'
import { useAction, useCatalog } from './hooks'
import { ItemSelect } from './ItemSelect'
import { formatDate, formatMoney, today } from './money'
import { navStore } from './nav'
import { intentTab } from './opentarget'
import { useRemembered } from './remember'
import { usePermission } from './perms'
import { addRelief, reliefWord, voidRelief } from './vatrelief'

interface Item { id: string; code: string; name: string; unit: string; isActive: boolean }
interface Run { id: string; costObjectId: string; periodStart: string; periodEnd: string; status: string }
interface Shown { form: DetailForm; head: BookHead; book: Book; vouchers: (string | null)[]; notes: string[]; cost?: CostBook; relief?: VatReliefBook }
const FORMS = Object.keys(detailForms) as DetailForm[], COST_ACCOUNT = /^(621|622|623|627|154|631|641|642|242|335|632)/

/** Bán hàng, chi phí, giá thành, vốn, xây dựng, thuế GTGT theo mẫu S35 đến S37, S51, S52, S61 đến S63. */
export function DetailFormsView() {
  const { accounts } = useCatalog()
  const fresh = (form: DetailForm) => ({ form, from: `${today().slice(0, 4)}-01-01`, to: today(), itemId: '', accountId: '', vatAccountId: '', split: 'Auto', columns: [] as string[], runId: '', wip: 'None', projectId: '' })
  const [asked] = useState(() => intentTab<DetailForm | ''>([...FORMS, ''], ''))
  const [w, setW] = useRemembered('detailforms', () => fresh('S35-DN'), asked ? fresh(asked) : undefined)
  const [items, setItems] = useState<Item[]>([]), [runs, setRuns] = useState<Run[]>([]), [objects, setObjects] = useState<{ id: string; code: string; name: string }[]>([]), [projects, setProjects] = useState<ConstructionProject[]>([])
  const [picking, setPicking] = useState(false), [version, setVersion] = useState(0), [info, setInfo] = useState<string | null>(null)
  const lists = useAction(), { busy, error, run } = useAction(), { form } = w, listsRun = lists.run
  const loadLists = useCallback(() => listsRun(async () => {
    if (form === 'S35-DN') setItems(await get<Item[]>('/items'))
    if (form === 'S37-DN') { const [r, o] = await Promise.all([get<Run[]>('/production/cost-runs'), get<{ id: string; code: string; name: string }[]>('/production/cost-objects')]); setRuns(r.filter(x => x.status === 'Active')); setObjects(o) }
    if (form === 'S52-DN') setProjects(await get<ConstructionProject[]>('/books/construction/projects'))
  }), [listsRun, form])
  useEffect(() => { void loadLists() }, [loadLists])
  const runId = runs.some(r => r.id === w.runId) ? w.runId : runs[0]?.id ?? '', projectId = projects.some(p => p.id === w.projectId) ? w.projectId : projects[0]?.id ?? ''
  const ready = form === 'S37-DN' ? !!runId : w.from >= '1900' && w.from <= w.to && (form === 'S35-DN' ? !!w.itemId : form === 'S36-DN' ? !!w.accountId : form === 'S52-DN' ? !!projectId : true)
  const key = JSON.stringify([form, w.from, w.to, form === 'S35-DN' ? w.itemId : '', form === 'S36-DN' ? [w.accountId, w.split, w.columns] : '', form === 'S37-DN' ? [runId, w.wip] : '', form === 'S52-DN' ? projectId : '', form === 'S61-DN' ? w.vatAccountId : '', version])
  const { value: data, ready: loaded, load } = useFresh<Shown>(key)
  const end = form === 'S37-DN' ? runs.find(r => r.id === runId)?.periodEnd ?? w.to : w.to
  const fetchBook = useCallback(async (): Promise<Shown> => {
    const range = `from=${w.from}&to=${w.to}`, head = await get<BookHead>(`/reports/book-head?asOf=${end}`)
    const show = (book: Book, vouchers: (string | null)[] = [], notes: (string | false | null | undefined)[] = [], more: Partial<Shown> = {}): Shown => ({ form, head, book, vouchers, notes: notes.filter(n => typeof n === 'string'), ...more })
    const ids = (rows: { voucherId: string }[]) => rows.map(r => r.voucherId)
    if (form === 'S35-DN') { const d = await get<SalesBook>(`/books/sales?itemId=${w.itemId}&${range}`)
      return show(salesDetailBook(d), ids(d.rows), [d.whyNoCost && `Chưa có giá vốn, lãi gộp: ${d.whyNoCost}`, d.noItemRevenue !== '0' && `Trong khoảng ngày này có ${formatMoney(d.noItemRevenue)} doanh thu của các dòng hóa đơn không chọn vật tư, dịch vụ nên không nằm ở sổ của mặt hàng nào.`]) }
    if (form === 'S36-DN') { const query = (w.split === 'Auto' ? '' : `&split=${w.split}`) + (w.columns.length ? `&columns=${w.columns.join(',')}` : ''), d = await get<CostBook>(`/books/cost?accountId=${w.accountId}&${range}${query}`); return show(costDetailBook(d), ids(d.rows), [], { cost: d }) }
    if (form === 'S37-DN') { const d = await get<CostCard>(`/books/cost-card/${runId}?split=${w.wip}`); return show(costCardBook(d), [], d.notes) }
    if (form === 'S51-DN') { const d = await get<CapitalBook>(`/books/capital?${range}`); return show(capitalBook(d), ids(d.rows)) }
    if (form === 'S52-DN') { const d = await get<ConstructionBook>(`/books/construction/projects/${projectId}/book?${range}`)
      return show(constructionBook(d), ids(d.rows), [d.unassigned > 0 && `Còn ${d.unassigned} dòng của tài khoản 241 đến ngày ${formatDate(d.to)} chưa phân loại nên chưa nằm ở sổ của công trình nào.`]) }
    if (form === 'S61-DN') { const own = w.vatAccountId && `&accountId=${w.vatAccountId}`, d = await get<VatPayableBook>(`/books/vat-payable?${range}${own}`); return show(vatPayableBook(d), ids(d.rows), ['Doanh nghiệp tính thuế theo phương pháp khấu trừ không dùng mẫu này. Khoản giảm không phải nộp tiền (được miễn, khấu trừ) ghi số âm ở cột phải nộp.']) }
    const d = await get<VatReliefBook>(`/books/vat-relief?kind=${form === 'S62-DN' ? 'Refund' : 'Exemption'}&${range}`)
    return show(vatReliefBook(d), [], [d.ledgerRefund !== null && d.ledgerRefund !== d.totalSettled && `Tiền hoàn thuế trên sổ cái trong khoảng ngày này là ${formatMoney(d.ledgerRefund)}, khác số đã hoàn ở sổ này ${formatMoney(d.totalSettled)}.`], { relief: d })
  }, [form, w.from, w.to, w.itemId, w.accountId, w.vatAccountId, w.split, w.columns, w.wip, runId, projectId, end])
  useEffect(() => { if (ready) void run(() => load(fetchBook)) }, [run, load, fetchBook, key, ready])
  const changed = useCallback(() => { setVersion(v => v + 1); void loadLists() }, [loadLists])

  const canDraft = usePermission('voucher.create'), canTax = usePermission('tax.result'), canConfig = usePermission('config.manage'), canRelief = canDraft || canTax || canConfig, relief = form === 'S62-DN' ? 'Refund' as const : form === 'S63-DN' ? 'Exemption' as const : null
  const keep = (work: () => Promise<string | null>) => run(async () => { const text = await work(); if (text) { setInfo(text); changed() } }, { exclusive: true })

  const set = (patch: Partial<typeof w>) => setW(x => ({ ...x, ...patch })), book = data?.book, cost = data?.cost
  const accountOptions = (own: (code: string) => boolean) => { const live = accounts.filter(a => a.isActive), first = live.filter(a => own(a.code)), rest = live.filter(a => !own(a.code))
    return <>{first.map(a => <option key={a.id} value={a.id}>{a.code} – {a.name}</option>)}{rest.length > 0 && <optgroup label="Tài khoản khác">{rest.map(a => <option key={a.id} value={a.id}>{a.code} – {a.name}</option>)}</optgroup>}</> }
  const pick = (i: number, id: string) => { const next = cost!.columns.map(c => c.accountId); if (id) next[i] = id; else next.splice(i, 1); set({ columns: [...new Set(next.filter(Boolean))] }) }
  const missing = form === 'S35-DN' ? 'Chọn vật tư, hàng hóa hoặc dịch vụ để xem sổ.' : form === 'S36-DN' ? 'Chọn tài khoản chi phí để xem sổ.' : form === 'S37-DN' ? 'Chưa có lần tính giá thành nào còn hiệu lực. Tính ở Sản xuất → Giá thành cuối kỳ.' : 'Chưa có công trình. Thêm ở phần Công trình bên dưới.'
  return <>
    <div className="toolbar"><h2>Sổ chi tiết theo mẫu</h2></div>
    <div className="toolbar">
      <label>Sổ<select value={form} onChange={e => set({ form: e.target.value as DetailForm })}>{FORMS.map(f => <option key={f} value={f}>{detailForms[f]} ({f})</option>)}</select></label>
      {form !== 'S37-DN' && <><label>Từ ngày<input type="date" value={w.from} onChange={e => set({ from: e.target.value })} /></label>
        <label>Đến ngày<input type="date" value={w.to} onChange={e => set({ to: e.target.value })} /></label></>}
      {form === 'S35-DN' && <label>Vật tư, dịch vụ<ItemSelect items={choices(items, w.itemId)} value={w.itemId} onChange={itemId => set({ itemId })} width={280} /></label>}
      {form === 'S36-DN' && <><label>Tài khoản<select value={w.accountId} onChange={e => set({ accountId: e.target.value, split: 'Auto', columns: [] })}><option value="">— chọn —</option>{accountOptions(c => COST_ACCOUNT.test(c))}</select></label>
        <label>Chia cột theo<select value={w.split} onChange={e => set({ split: e.target.value, columns: [] })}><option value="Auto">Tự chọn</option><option value="Child">Tài khoản con</option><option value="Counter">Tài khoản đối ứng</option></select></label>
        {cost?.hasOther && <button onClick={() => setPicking(p => !p)}>Chọn cột tài khoản</button>}</>}
      {form === 'S37-DN' && runs.length > 0 && <><label>Lần tính giá thành<select value={runId} onChange={e => set({ runId: e.target.value })}>{runs.map(r => <option key={r.id} value={r.id}>{objects.find(o => o.id === r.costObjectId)?.code ?? ''} · {formatDate(r.periodStart)} – {formatDate(r.periodEnd)}</option>)}</select></label>
        <label>Chia dở dang<select value={w.wip} onChange={e => set({ wip: e.target.value })}><option value="None">Chỉ ghi tổng</option><option value="Material">Tính vào nguyên liệu, vật liệu</option><option value="Ratio">Theo tỷ lệ chi phí</option></select></label></>}
      {form === 'S52-DN' && projects.length > 0 && <label>Công trình<select value={projectId} onChange={e => set({ projectId: e.target.value })}>{projects.map(p => <option key={p.id} value={p.id}>{p.code} – {p.name}</option>)}</select></label>}
      {form === 'S61-DN' && <label>Tài khoản thuế<select value={w.vatAccountId} onChange={e => set({ vatAccountId: e.target.value })}><option value="">Theo thiết lập</option>{accountOptions(c => c.startsWith('3331'))}</select></label>}
      {relief && [false, true].map(settled => <button key={`${settled}`} disabled={!canRelief || busy} title={canRelief ? undefined : 'Cần quyền lập chứng từ, ghi kết quả thuế hoặc thiết lập hệ thống.'} onClick={() => keep(() => addRelief(relief, settled))}>Ghi số {settled ? 'đã' : 'được'} {reliefWord(relief)}</button>)}
      {book && data.form === form && <BookExport book={book} regime={data.head.regime} fileName={`${form.replace('-DN', '')}_${form === 'S37-DN' ? end : `${w.from}_${w.to}`}`} sheet={form} disabled={!loaded} />}
    </div>
    <DoneMsg done={info} />
    <ErrorBox error={error ?? lists.error} />
    {cost?.hasOther && picking && <div className="toolbar">{Array.from({ length: 6 }, (_, i) => <label key={i}>Cột tài khoản {i + 1}<select value={cost.columns[i]?.accountId ?? ''} disabled={i > cost.columns.length} onChange={e => pick(i, e.target.value)}><option value="">— để trống —</option>
      {cost.choices.map(c => <option key={c.accountId} value={c.accountId}>{c.code} – {c.name}</option>)}</select></label>)}
      {w.columns.length > 0 && <button onClick={() => set({ columns: [] })}>Chọn tự động</button>}</div>}
    {!ready && !lists.busy && w.from <= w.to && <p className="muted">{missing}</p>}
    {ready && !book && busy && <p className="muted">Đang tải số liệu…</p>}
    {data?.notes.map(n => <p key={n} className="muted">{n}</p>)}
    {book && <><p>{book.lines.filter(x => !x.includes('…')).map(x => <span key={x} style={{ display: 'block' }}>{x}</span>)}</p>
      <BookTable book={book} extra={relief && canRelief ? [{ header: '', cell: i => <button disabled={busy} onClick={() => keep(() => voidRelief(data.relief!.rows[i]))}>Hủy dòng</button> }] : []} onRow={data.vouchers.length ? i => { const id = data.vouchers[i]; if (id) navStore.go?.('vouchers', undefined, { open: { type: 'voucher', id } }) } : undefined} /></>}
    {form === 'S52-DN' && <ConstructionSetup projects={projects} from={w.from} to={w.to} onChanged={changed} />}
  </>
}
