import { useCallback, useEffect, useState } from 'react'
import { get, put } from './api'
import { BookExport, BookTable, ErrorBox, Modal, ModalClose } from './common'
import { assetCardBook, fixedAssetBook, locationBook, type AssetCard, type AssetProfile, type BookHead, type FixedAssetBook, type LocationBook } from './bookform'
import { useFresh } from './fresh'
import { useAction } from './hooks'
import { formatMoney, optionalDays, parseMoney, parseWholeNumber, today } from './money'
import { MoneyInput } from './MoneyInput'
import { QtyInput } from './QtyInput'
import { useUnsavedWhenChanged } from './unsaved'

/** Sổ tài sản cố định (S21) hoặc sổ theo dõi tại nơi sử dụng (S22), từ đầu năm tài chính đến ngày xem. */
export function AssetYearBook({ form, asOf }: { form: 'S21-DN' | 'S22-DN'; asOf: string }) {
  const { value: data, ready, load } = useFresh<{ fixed: FixedAssetBook | null; places: LocationBook | null; head: BookHead }>(`${form}|${asOf}`)
  const { error, run } = useAction()
  const [chosen, setChosen] = useState('')
  const fetchBook = useCallback(() => run(() => load(async () => {
    const head = get<BookHead>(`/reports/book-head?asOf=${asOf}`)
    if (form === 'S21-DN') return { fixed: await get<FixedAssetBook>(`/assets/book/fixed?asOf=${asOf}`), places: null, head: await head }
    return { fixed: null, places: await get<LocationBook>(`/assets/book/locations?asOf=${asOf}`), head: await head }
  })), [run, load, form, asOf])
  useEffect(() => { fetchBook() }, [fetchBook])
  const options = data?.fixed ? [...new Map(data.fixed.rows.map(r => [r.accountId, `${r.accountCode} – ${r.accountName}`]))] : [...new Set((data?.places?.rows ?? []).map(r => r.department))].map(d => [d, d])
  const pick = options.some(([k]) => k === chosen) ? chosen : options[0]?.[0] ?? ''
  const book = !pick ? null : data?.fixed ? fixedAssetBook(data.fixed, pick) : data?.places ? locationBook(data.places, pick) : null
  return <>
    <div className="toolbar">
      <label>{form === 'S21-DN' ? 'Loại tài sản' : 'Nơi sử dụng'}<select value={pick} onChange={e => setChosen(e.target.value)}>{options.map(([k, name]) => <option key={k} value={k}>{name}</option>)}</select></label>
      <button onClick={() => fetchBook()}>Tải lại</button>
      {book && <BookExport book={book} regime={data?.head.regime} fileName={`${form.replace('-DN', '')}_${asOf}`} sheet={form} disabled={!ready} />}
    </div>
    <ErrorBox error={error} />
    {book && <BookTable book={book} />}
    {ready && !book && <p className="muted">{form === 'S21-DN' ? 'Năm này chưa có tài sản cố định nào trên sổ.' : `Chưa có tài sản, dụng cụ nào được bàn giao cho nơi sử dụng${data?.places?.unassigned ? `; ${data.places.unassigned} thẻ đang dùng chưa bàn giao` : ''}. Bàn giao ở phần Bàn giao, sử dụng bên dưới danh mục thẻ.`}</p>}
  </>
}

/** Thẻ tài sản cố định (S23): xem, in, xuất. */
export function AssetCardPanel({ assetId, code, onClose }: { assetId: string; code: string; onClose: () => void }) {
  const [asOf, setAsOf] = useState(today())
  const { value: data, ready, load } = useFresh<{ card: AssetCard; head: BookHead }>(`${assetId}|${asOf}`)
  const { error, run } = useAction()
  useEffect(() => { run(() => load(async () => { const head = get<BookHead>(`/reports/book-head?asOf=${asOf}`); return { card: await get<AssetCard>(`/assets/${assetId}/card?asOf=${asOf}`), head: await head } })) }, [run, load, assetId, asOf])
  const book = data ? assetCardBook(data.card) : null
  return <section className="panel" aria-label={`Thẻ tài sản ${code}`}>
    <div className="toolbar"><h3>Thẻ tài sản cố định {code}</h3><label>Đến ngày<input type="date" value={asOf} onChange={e => setAsOf(e.target.value)} /></label>
      {book && <BookExport book={book} regime={data?.head.regime} fileName={`S23_${code}_${asOf}`} sheet="S23-DN" disabled={!ready} />}
      <button onClick={onClose}>Đóng</button></div>
    <ErrorBox error={error} />
    {book && <>{book.lines.slice(2).map(x => <div key={x}>{x}</div>)}<BookTable book={book} /></>}
  </section>
}

interface PartDraft { name: string; unit: string; quantity: string; value: string }
interface Draft { specs: string; origin: string; madeYear: string; capacity: string; handoverNo: string; handoverDate: string; suspendedOn: string; suspendReason: string; warrantyUntil: string; warrantyProvider: string; warrantyNote: string; taxCap: string; taxMonths: string; parts: PartDraft[] }
const draftOf = (p: AssetProfile): Draft => ({ specs: p.specs ?? '', origin: p.origin ?? '', madeYear: p.madeYear ? `${p.madeYear}` : '', capacity: p.capacity ?? '', handoverNo: p.handoverNo ?? '', handoverDate: p.handoverDate ?? '', suspendedOn: p.suspendedOn ?? '', suspendReason: p.suspendReason ?? '',
  warrantyUntil: p.warrantyUntil ?? '', warrantyProvider: p.warrantyProvider ?? '', warrantyNote: p.warrantyNote ?? '', taxCap: p.taxOriginalCostCap ? formatMoney(p.taxOriginalCostCap) : '', taxMonths: p.taxUsefulLifeMonths ? `${p.taxUsefulLifeMonths}` : '',
  parts: (p.accessories ?? []).map(x => ({ name: x.name, unit: x.unit ?? '', quantity: x.quantity ? formatMoney(x.quantity) : '', value: x.value ? formatMoney(x.value) : '' })) })
const optional = (v: string, label: string) => { if (!v.trim()) return null; const n = parseMoney(v); if (n == null) throw new Error(`${label} không hợp lệ.`); return n }

/** Khai các mục ghi trên sổ và thẻ TSCĐ. Không ảnh hưởng nguyên giá hay khấu hao. */
export function AssetProfileEditor({ asset, onClose }: { asset: { id: string; code: string; name: string; class: 'FixedAsset' | 'Tool' }; onClose: (saved?: string) => void }) {
  const [start, setStart] = useState<Draft | null>(null)
  const [draft, setDraft] = useState<Draft | null>(null)
  const { busy, error, run } = useAction()
  useEffect(() => {
    let live = true   // lần tải đã bỏ về muộn không được đè lên phần người dùng vừa gõ
    void run(async () => { const d = draftOf((await get<AssetCard>(`/assets/${asset.id}/card?asOf=${today()}`)).profile); if (live) { setStart(d); setDraft(d) } })
    return () => { live = false }
  }, [run, asset.id])
  const dirty = JSON.stringify(start) !== JSON.stringify(draft), fixed = asset.class === 'FixedAsset'
  const set = (patch: Partial<Draft>) => setDraft(d => d && { ...d, ...patch })
  const part = (i: number, patch: Partial<PartDraft>) => setDraft(d => d && { ...d, parts: d.parts.map((x, k) => (k === i ? { ...x, ...patch } : x)) })
  const text = (label: string, key: 'specs' | 'origin' | 'capacity' | 'handoverNo' | 'suspendReason' | 'warrantyProvider' | 'warrantyNote', hint?: string) => draft && <label>{label}<input value={draft[key]} placeholder={hint} onChange={e => set({ [key]: e.target.value })} /></label>
  const save = () => run(async () => {
    if (!draft) return
    const year = draft.madeYear.trim() ? parseWholeNumber(draft.madeYear) : null
    if (draft.madeYear.trim() && year == null) throw new Error('Năm sản xuất không hợp lệ.')
    await put(`/assets/${asset.id}/profile`, { specs: draft.specs || null, origin: draft.origin || null, madeYear: year, capacity: draft.capacity || null, handoverNo: draft.handoverNo || null, handoverDate: draft.handoverDate || null, suspendedOn: draft.suspendedOn || null, suspendReason: draft.suspendReason || null,
      warrantyUntil: draft.warrantyUntil || null, warrantyProvider: draft.warrantyProvider || null, warrantyNote: draft.warrantyNote || null, taxOriginalCostCap: optional(draft.taxCap, 'Nguyên giá tối đa khi tính thuế'), taxUsefulLifeMonths: optionalDays(draft.taxMonths, 'Số tháng khấu hao tối thiểu khi tính thuế'),
      accessories: draft.parts.map(x => ({ name: x.name, unit: x.unit || null, quantity: optional(x.quantity, 'Số lượng phụ tùng'), value: optional(x.value, 'Giá trị phụ tùng') })) })
    onClose(`Đã lưu thông tin ghi trên sổ của ${asset.code}.`)
  }, { exclusive: true })
  return <Modal title={`Thông tin ghi trên sổ, thẻ: ${asset.code} – ${asset.name}`} onClose={() => onClose()} busy={busy} dirty={dirty} footer={<><button className="primary" disabled={busy || !draft || !dirty} onClick={save}>Lưu</button><ModalClose disabled={busy} /></>}>
    <p className="muted">Các mục này in trên sổ và thẻ tài sản, không đổi nguyên giá hay khấu hao. Mục để trống thì bản in chừa chỗ ghi tay.</p>
    <ErrorBox error={error} />
    {draft && <div className="form-grid">
      {text('Ký mã hiệu, quy cách', 'specs')}
      {fixed && <>{text('Nước sản xuất', 'origin')}
        <label>Năm sản xuất<input inputMode="numeric" value={draft.madeYear} onChange={e => set({ madeYear: e.target.value })} /></label>
        {text('Công suất, diện tích thiết kế', 'capacity')}
        {text('Số biên bản giao nhận', 'handoverNo')}
        <label>Ngày biên bản<input type="date" value={draft.handoverDate} onChange={e => set({ handoverDate: e.target.value })} /></label>
        <label>Ngày đình chỉ sử dụng<input type="date" value={draft.suspendedOn} onChange={e => set({ suspendedOn: e.target.value })} /></label>
        {text('Lý do đình chỉ', 'suspendReason')}
        <label title="Để trống nếu tính thuế theo đúng nguyên giá">Nguyên giá tối đa được trừ khi tính thuế TNDN<MoneyInput aria-label="Nguyên giá tối đa khi tính thuế" value={draft.taxCap} onChange={e => set({ taxCap: e.target.value })} /></label>
        <label title="Để trống nếu tính thuế theo đúng thời gian khấu hao trên sổ">Số tháng khấu hao tối thiểu khi tính thuế<input inputMode="numeric" value={draft.taxMonths} onChange={e => set({ taxMonths: e.target.value })} /></label></>}
      <label>Bảo hành đến hết ngày<input type="date" value={draft.warrantyUntil} onChange={e => set({ warrantyUntil: e.target.value })} /></label>
      {text('Đơn vị bảo hành', 'warrantyProvider')}
      {text('Điều kiện, ghi chú bảo hành', 'warrantyNote')}
    </div>}
    {draft && fixed && <>
      <h4>Dụng cụ, phụ tùng kèm theo</h4>
      {draft.parts.map((x, i) => <div key={i} className="form-row">
        <label>Tên, quy cách<input value={x.name} onChange={e => part(i, { name: e.target.value })} /></label>
        <label>Đơn vị<input value={x.unit} size={6} onChange={e => part(i, { unit: e.target.value })} /></label>
        <label>Số lượng<QtyInput className="num" size={8} value={x.quantity} onChange={e => part(i, { quantity: e.target.value })} /></label>
        <label>Giá trị<MoneyInput size={14} value={x.value} onChange={e => part(i, { value: e.target.value })} /></label>
        <button type="button" onClick={() => set({ parts: draft.parts.filter((_, k) => k !== i) })}>Bỏ dòng</button>
      </div>)}
      <button type="button" onClick={() => set({ parts: [...draft.parts, { name: '', unit: '', quantity: '', value: '' }] })}>Thêm phụ tùng</button>
    </>}
  </Modal>
}

/** Một lần bàn giao, điều chuyển: bộ phận, người giữ, ngày và số biên bản để ghi vào sổ S22. */
export function AssignForm({ asset, busy, onSave, onClose }: { asset: { assetId: string; code: string; department: string; custodian: string; location: string }; busy: boolean; onSave: (body: object) => void; onClose: () => void }) {
  const [f, setF] = useState({ department: asset.department, custodian: asset.custodian, location: asset.location, date: today(), documentNo: '', note: '' })
  useUnsavedWhenChanged(f)
  const text = (label: string, key: 'department' | 'custodian' | 'location' | 'documentNo' | 'note') => <label>{label}<input value={f[key]} onChange={e => setF({ ...f, [key]: e.target.value })} /></label>
  return <div className="form-row">
    <strong>{asset.code}</strong>
    {text('Bộ phận', 'department')}{text('Người giữ', 'custodian')}{text('Vị trí', 'location')}
    <label>Ngày<input type="date" value={f.date} onChange={e => setF({ ...f, date: e.target.value })} /></label>
    {text('Số biên bản', 'documentNo')}{text('Ghi chú', 'note')}
    <button className="primary" disabled={busy || !f.department.trim() || !f.date} onClick={() => onSave({ department: f.department, custodian: f.custodian || null, location: f.location || null, date: f.date, note: f.note || null, documentNo: f.documentNo || null })}>Lưu</button>
    <button onClick={onClose}>Đóng</button></div>
}
