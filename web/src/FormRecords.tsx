import { useCallback, useEffect, useState } from 'react'
import { get, post } from './api'
import { askConfirm, askText } from './ask'
import { DoneMsg, ErrorBox } from './common'
import { voucherLink, type Info } from './done'
import { ConsignmentBooking, ConsignmentGoodsPanel } from './ConsignmentBooking'
import { useFilterState } from './filterstate'
import { matchesQuery } from './filter'
import type { FormDefinition } from './formcalc'
import { FormButtons } from './FormPrint'
import { RecordEditor } from './FormRecordEditor'
import { useAction } from './hooks'
import { STATUS_VI } from './labels'
import { formatDate, formatMoney, today } from './money'
import { navStore } from './nav'
import { intentTab, wantsNew } from './opentarget'
import { hasPermission } from './perms'
import { periodText, RECORD_STATUS, type RecordRow, type RecordView } from './recordforms'
import type { FormSetup } from './recordinput'
import { loadRecord } from './recordload'
import { RevaluationBooking } from './RevaluationBooking'
import { SmartFilter } from './SmartFilter'
import { confirmLeave } from './unsaved'

/** Các nhóm mẫu, mỗi nhóm một màn của phân hệ tương ứng. */
const AREAS: Record<string, { title: string; forms: string[] }> = {
  payroll: { title: 'Thưởng, làm thêm giờ, thuê ngoài, giao khoán', forms: ['02-LĐTL', '03-LĐTL', '04-LĐTL', '05-LĐTL', '06-LĐTL'] },
  money: { title: 'Kiểm kê quỹ ngoại tệ, bảng kê vàng tiền tệ', forms: ['08b-TT', '07-TT'] },
  stock: { title: 'Bảng kê mua hàng, vật tư còn lại cuối kỳ', forms: ['06-VT', '04-VT'] },
  asset: { title: 'Biên bản đánh giá lại TSCĐ', forms: ['04-TSCĐ'] },
  sales: { title: 'Hàng đại lý, ký gửi, thẻ quầy hàng', forms: ['01-BH', '02-BH'] },
}
interface Open { key: number; def: FormDefinition; record?: RecordView; copy?: boolean }

/** Danh sách và biểu mẫu của các chứng từ chỉ ghi nhận số liệu theo Phụ lục I: lập nháp, chốt, hủy, in, xuất Excel. Riêng biên bản đánh giá lại TSCĐ đã chốt thì lập được chứng từ kế toán nháp. */
export function FormRecordsView({ area }: { area: string }) {
  const { title, forms } = AREAS[area]
  const [setup, setSetup] = useState<FormSetup | null>(null), [rows, setRows] = useState<RecordRow[] | null>(null)
  const [f, pf, cf] = useFilterState(`records-${area}`)
  const [form, setForm] = useState(() => intentTab(forms, forms[0])), [asked] = useState(() => (wantsNew() ? intentTab(forms, forms[0]) : null))
  const [open, setOpen] = useState<Open | null>(null), [info, setInfo] = useState<Info>(null), [booking, setBooking] = useState<RecordRow | null>(null), [agency, setAgency] = useState<RecordRow | null>(null), [goods, setGoods] = useState(false)
  const { busy, error, run } = useAction()

  const load = useCallback(() => run(async () => setRows(await get<RecordRow[]>(`/form-records?area=${area}&from=${f.from || '1900-01-01'}&to=${f.to || '2200-12-31'}`))), [run, area, f.from, f.to])
  useEffect(() => { void load() }, [load])
  useEffect(() => { void run(async () => {
    const s = await get<FormSetup>(`/form-records/catalog?area=${area}`), first = s.forms.find(x => x.no === asked)
    setSetup(s)
    if (first && hasPermission(first.write)) setOpen({ key: 1, def: first })
  }) }, [run, area, asked])

  const defOf = (no: string) => setup?.forms.find(x => x.no === no), mayWrite = !!setup?.forms.some(x => hasPermission(x.write))
  const show = async (def: FormDefinition | undefined, id?: string, copy?: boolean) => {
    if (!def || (open && !await confirmLeave())) return
    await run(async () => { const record = id ? await get<RecordView>(`/form-records/${id}`) : undefined; setInfo(null); setOpen(o => ({ key: (o?.key ?? 0) + 1, def, record, copy })) })
  }
  const mayBook = (r: RecordRow) => r.form === '04-TSCĐ' && r.status === 'Confirmed' && !r.booking && hasPermission('asset.manage') && hasPermission('voucher.create')
  const mayAgency = (r: RecordRow) => r.form === '01-BH' && r.status === 'Confirmed' && hasPermission('invoice.document')
  const changed = (message: string, row: RecordRow, close: boolean) => {
    const hidden = (f.from && row.recordDate < f.from) || (f.to && row.recordDate > f.to)
    setInfo(message + (hidden ? ` Ngày lập ${formatDate(row.recordDate)} nằm ngoài khoảng ngày đang xem của danh sách.` : ''))
    if (close) setOpen(null)
    if (close && mayBook(row)) setBooking(row)
    if (close && mayAgency(row)) setAgency(row)
    void load()
  }
  const act = (message: string, fn: () => Promise<unknown>) => run(async () => { await fn(); setInfo(message); await load() }, { exclusive: true })
  const list = rows ?? [], shown = list.filter(r => (!f.chip || r.status === f.chip) && (!f.sel.form || r.form === f.sel.form) && matchesQuery(`${r.number} ${r.form} ${r.department ?? ''} ${r.partnerName ?? ''}`, null, f.q))
  const count = (status: string) => list.filter(r => r.status === status).length

  return <>
    <div className="toolbar"><h2>{title}</h2><button disabled={busy} onClick={() => load()}>Tải lại</button>
      {mayWrite && <>{forms.length > 1 && <select aria-label="Mẫu cần lập" value={form} onChange={e => setForm(e.target.value)}>{forms.map(no => <option key={no} value={no}>{no}: {defOf(no)?.name}</option>)}</select>}
        <button className="primary" disabled={busy || !setup} onClick={() => show(defOf(form))}>Lập mới</button></>}
      {area === 'sales' && <button aria-expanded={goods} onClick={() => setGoods(g => !g)}>Hàng đang gửi đại lý</button>}</div>
    <p className="muted">{area === 'asset' ? 'Chốt biên bản rồi chọn lý do đánh giá lại để lập chứng từ kế toán nháp. Thẻ tài sản và khấu hao chỉ đổi khi chứng từ được duyệt và ghi sổ.' : area === 'sales' ? 'Chốt bảng 01-BH rồi bấm Hạch toán để lập hóa đơn, chứng từ nháp cho bên giao hoặc bên nhận bán. Thẻ quầy hàng 02-BH chỉ ghi nhận số liệu.' : 'Các mẫu ở màn này chỉ ghi nhận số liệu để in và lưu; không tự lập hay sửa bút toán, phiếu kho, thẻ tài sản.'}</p>
    <ErrorBox error={error} />
    {!error && <DoneMsg done={info} />}
    {open && setup && <RecordEditor key={open.key} def={open.def} setup={setup} record={open.record} copy={open.copy} onChanged={changed} onClose={async () => { if (await confirmLeave()) setOpen(null) }} />}
    {booking && <RevaluationBooking key={booking.id} record={booking} onClose={() => setBooking(null)} onDone={done => { setBooking(null); setInfo(done); void load() }} />}
    {agency && <ConsignmentBooking key={agency.id} record={agency} onClose={() => { setAgency(null); void load() }} />}
    {goods && <ConsignmentGoodsPanel asOf={f.to || today()} />}
    <SmartFilter label={title} state={f} patch={pf} clear={cf} dateLabel="ngày lập" shown={shown.length} total={list.length} placeholder="Tìm số, bộ phận, đối tượng"
      selects={forms.length > 1 ? [{ key: 'form', label: 'Mẫu', options: forms.map(no => ({ value: no, label: `${no}: ${defOf(no)?.name ?? ''}` })) }] : []} chips={(['Draft', 'Confirmed', 'Voided'] as const).map(k => ({ key: k, label: RECORD_STATUS[k], count: count(k) }))} />
    <div className="scroll"><table className="grid"><thead><tr><th>Số</th><th>Mẫu</th><th>Ngày lập</th><th>Kỳ</th><th>Bộ phận, đối tượng</th><th className="num">Số tiền</th><th>Trạng thái</th><th /></tr></thead>
      <tbody>{shown.map(r => { const def = defOf(r.form), write = !!def && hasPermission(def.write)
        return <tr key={r.id}><td>{r.number}</td><td>{r.form} {def?.name}</td><td>{formatDate(r.recordDate)}</td><td>{periodText(r.periodFrom, r.periodTo)}</td><td>{[r.department, r.partnerName].filter(Boolean).join(', ')}</td><td className="num">{r.total == null ? '' : formatMoney(r.total)}</td>
          <td title={r.voidReason ?? undefined}>{RECORD_STATUS[r.status]}{r.booking && <><br /><button className="link" onClick={() => { const l = voucherLink(r.booking!.voucherId); navStore.go?.(l.screen, undefined, l.intent) }}>{r.booking.number}</button> {STATUS_VI[r.booking.status] ?? r.booking.status}</>}</td>
          <td><button disabled={busy || !setup} onClick={() => show(def, r.id)}>{r.status === 'Draft' && write ? 'Sửa' : 'Xem'}</button>
            {write && r.status === 'Draft' && <button disabled={busy || open?.record?.row.id === r.id} onClick={async () => { if (await askConfirm(`Chốt ${r.number}?`, 'Chốt rồi thì không sửa được nữa; ghi sai thì phải hủy và lập bản mới.', 'Chốt')) act(`Đã chốt ${r.number}.`, () => post(`/form-records/${r.id}/confirm`, { rowVersion: r.rowVersion })) }}>Chốt</button>}
            {mayAgency(r) && <button disabled={busy} onClick={() => setAgency(r)}>Hạch toán</button>}
            {mayBook(r) && <button disabled={busy} onClick={() => setBooking(r)}>Lập chứng từ</button>}
            {write && r.booking && <button disabled={busy} onClick={async () => { const reason = await askText(`Lý do hủy hạch toán ${r.number} (${r.booking!.status === 'Posted' ? 'đảo' : 'hủy'} chứng từ ${r.booking!.number}):`); if (reason) act(`Đã hủy hạch toán ${r.number}.`, () => post(`/form-records/${r.id}/revaluation/undo`, { reason })) }}>Hủy hạch toán</button>}
            {write && area !== 'sales' && <button disabled={busy} onClick={() => show(def, r.id, true)}>Nhân bản</button>}
            {write && r.status !== 'Voided' && !r.booking && <button disabled={busy || open?.record?.row.id === r.id} onClick={async () => { const reason = await askText(`Lý do hủy ${r.number}:`); if (reason) act(`Đã hủy ${r.number}.`, () => post(`/form-records/${r.id}/void`, { reason, rowVersion: r.rowVersion })) }}>Hủy</button>}
            <FormButtons sensitive={def?.sensitive} label={`${def?.name ?? r.form} ${r.number}`} fileName={r.number} load={() => loadRecord(r.id)} /></td></tr> })}
        {rows && !error && shown.length === 0 && <tr><td colSpan={8} className="muted">Chưa có chứng từ trong khoảng ngày.</td></tr>}</tbody></table></div>
  </>
}
