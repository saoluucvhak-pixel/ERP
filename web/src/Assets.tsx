import { Suspense, lazy, useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { get, post, put } from './api'
import { askText } from './ask'
import { AccountSelect, ErrorBox, ExportButton, DoneMsg } from './common'
import { useAction, useCatalog } from './hooks'
import { navStore } from './nav'
import { type Info, doneOf, type DoneOf } from './done'
import { QrLabelsButton } from './AssetQr'
import { EntityGroupsButton } from './groupLib'
import { METHOD_CODE, useGroups } from './groupdata'
import type { CardRequest } from './AssetCycle'
import { useSourceRef } from './opentarget'
import { AssetJournal } from './AssetJournal'
import { AssetCardPanel, AssetProfileEditor, AssetYearBook } from './AssetBooks'
import { ExpenseSplitEditor } from './AssetExpenseSplit'
import { AllocationFields, AllocationInfoEditor } from './AssetAllocation'
import { allocationBody, cardKindOf, kindText, type AllocationDraft, type CardKind } from './allocation'
import { CARE_CHIPS, INSPECTION_VI, INSURANCE_VI, STATE_COLOR, WARRANTY_VI, careMatches, careNote, type CareRow } from './carestate'
import { loadPart } from './loadpart'
import { SmartFilter } from './SmartFilter'
import { useFilterState } from './filterstate'
import { matchesQuery, toNumber } from './filter'
import { addMoney, formatDate, formatMoney, formatMonth, parseMoney, today, optionalDays } from './money'
import { DisposalButtons } from './AssetPrint'
import { QtyInput } from './QtyInput'
import { MoneyInput } from './MoneyInput'
import { confirmDiscard, confirmLeave, useUnsavedWhenChanged } from './unsaved'
import { useFresh } from './fresh'
import { candidateView, pickedFrom } from './costcandidates'
import { Who } from './approval'
import { intentTab, wantsNew } from './opentarget'

const AssetImproveModal = lazy(() => loadPart(import('./AssetImprove')).then(m => ({ default: m.AssetImproveModal })))
const AssetSuspendModal = lazy(() => loadPart(import('./AssetSuspend')).then(m => ({ default: m.AssetSuspendModal })))

interface RegisterRow {
  method?: 'StraightLine' | 'TimeBased' | 'UnitsOfProduction' | 'DecliningBalance'; frequency?: 'Monthly' | 'Quarterly' | 'Yearly'; totalUnits?: string | null; unitName?: string | null; scheduleEndDate?: string | null
  id: string; code: string; name: string; class: 'FixedAsset' | 'Tool'; status: 'Draft' | 'Active' | 'Disposed' | 'Cancelled'
  assetAccountCode: string; inServiceDate: string; scheduleStartDate: string; usefulLifeMonths: number; originalCost: string; accumulated: string; netBookValue: string; disposalDate: string | null
  kind?: 'Tool' | 'Prepaid' | null; quantity?: string | null; quantityUnit?: string | null; contractRef?: string | null; supplierId?: string | null; parentAssetId?: string | null; sourceRepairId?: string | null; rowVersion?: number
}
/** Phiếu sửa chữa đã đóng mà thẻ phân bổ đại tu hoặc lần nâng cấp lập từ đó. */
interface SourceRepair { id: string; number: string; assetId: string; assetCode: string; description: string }
interface Candidate { journalLineId: string; voucherNumber: string; postingDate: string; accountCode: string; description: string | null; lineAmount: string; assigned: string }
interface Detail {
  asset: { id: string; code: string; name: string; status?: string; method?: string; proration: string; allocationFrequency: string; scheduleStartDate: string; openingAccumulated: string; remainingLifeMonths: number | null }
  sources: { journalLineId: string; voucherNumber: string; postingDate: string; accountCode: string; lineAmount: string; amount: string }[]
  revaluations?: { date: string; voucherNumber: string; oldCost: string; oldWear: string; newCost: string; newWear: string; scheduleStart: string }[]
  children?: { id: string; code: string; name: string; status: string; cost: string; allocated: string; sourceRepairId: string | null }[]
  schedule: { periodEnd: string; planned: string; cumulative: string; booked: string | null }[]
}

const METHOD_VI: Record<string, string> = { StraightLine: 'Đường thẳng', TimeBased: 'Theo thời gian (số ngày)', UnitsOfProduction: 'Theo sản lượng', DecliningBalance: 'Số dư giảm dần' }
const FREQ_VI: Record<string, string> = { Monthly: 'hàng tháng', Quarterly: 'hàng quý', Yearly: 'hàng năm' }
const STATUS_VI = { Draft: 'Nháp', Active: 'Đang dùng', Disposed: 'Đã ghi giảm', Cancelled: 'Đã hủy' } as const

/** Amount of a candidate line not yet assigned (exact string arithmetic). */
const remaining = (c: Candidate) => addMoney([c.lineAmount, '-' + c.assigned])
const NO_ROWS: RegisterRow[] = []
type View = 'cards' | 'book' | 'S21-DN' | 'S22-DN'

/** Chữ riêng của ba màn danh mục thẻ. Ba màn dùng chung một cách làm nhưng không trộn thẻ của nhau. */
const WORDS: Record<CardKind, { title: string; add: string; form: string; noun: string; ledger: string; used: string; file: string }> = {
  FixedAsset: { title: 'Tài sản cố định', add: 'Thêm thẻ TSCĐ', form: 'Thẻ TSCĐ mới', noun: 'TSCĐ', ledger: 'Sổ tài sản cố định', used: 'Hao mòn', file: 'TSCD' },
  Tool: { title: 'Công cụ dụng cụ', add: 'Thêm thẻ CCDC', form: 'Thẻ công cụ dụng cụ mới', noun: 'công cụ dụng cụ', ledger: 'Sổ công cụ dụng cụ', used: 'Đã phân bổ', file: 'CCDC' },
  Prepaid: { title: 'Chi phí trả trước', add: 'Thêm chi phí trả trước', form: 'Chi phí trả trước mới', noun: 'chi phí trả trước', ledger: 'Sổ chi phí trả trước', used: 'Đã phân bổ', file: 'Chi_phi_tra_truoc' },
}

/** Danh mục thẻ của MỘT loại: tài sản cố định, công cụ dụng cụ hoặc chi phí trả trước. Mỗi loại là một tab. */
export function AssetsView({ kind }: { kind: CardKind }) {
  const words = WORDS[kind], tool = kind === 'Tool'
  const { accounts } = useCatalog()
  const [asOf, setAsOf] = useState(today())
  // Danh mục thẻ theo trạng thái hôm nay (có thao tác) hoặc sổ đúng như ngày đã chọn (chỉ xem).
  const [view, setView] = useState<View>(() => intentTab(['cards', 'book', 'S21-DN', 'S22-DN'], 'cards'))
  const book = view === 'book'
  const { value: register, ready, load: fetchRows } = useFresh<RegisterRow[]>(asOf)
  const rows = useMemo(() => (register ?? NO_ROWS).filter(r => cardKindOf(r) === kind), [register, kind])
  // Thẻ cũ chưa xác nhận loại nằm ở tab Công cụ dụng cụ; tab Chi phí trả trước nhắc để không tưởng là mất thẻ.
  const unsettled = kind === 'Prepaid' ? (register ?? NO_ROWS).filter(r => r.class === 'Tool' && !r.kind && r.status !== 'Cancelled').length : 0
  const { value: bookRows, ready: bookReady, load: fetchBook } = useFresh<RegisterRow[]>(asOf)
  const list = useMemo(() => book ? (bookRows ?? NO_ROWS).filter(r => cardKindOf(r) === kind) : rows, [book, bookRows, rows, kind])   // bảng đang xem; các phần thao tác bên dưới luôn dùng danh mục hiện hành
  const [exportAll, setExportAll] = useState(false)
  const [detail, setDetail] = useState<Detail | null>(null)
  const [f, pf, cf] = useFilterState(`cards-${kind}`)
  const groups = useGroups('Asset', kind)
  const [cardFor, setCardFor] = useState<RegisterRow | null>(null)
  const [profileFor, setProfileFor] = useState<RegisterRow | null>(null)
  const [journalId, setJournalId] = useState<string | null>(null)
  const [infoFor, setInfoFor] = useState<RegisterRow | null>(null)
  const [splitFor, setSplitFor] = useState<RegisterRow | null>(null)
  const source = useSourceRef('assetRequest')   // lập thẻ cho đề nghị mua sắm đã duyệt: màn này tự tải lại đề nghị
  const fromRepair = useSourceRef('assetRepair')   // phiếu sửa chữa đã đóng: lập thẻ đại tu (tab chi phí trả trước) hoặc nâng cấp (tab TSCĐ)
  const [improving, setImproving] = useState<{ assetId: string; repairId?: string } | null>(null)
  const [suspending, setSuspending] = useState<RegisterRow | null>(null)
  const [care, setCare] = useState<Record<string, CareRow>>({})
  const [review, setReview] = useState<{ assetId: string; code: string; name: string; issues: string[] }[]>([])
  const [creating, setCreating] = useState<{ request?: CardRequest; repair?: SourceRepair } | null>(() => wantsNew() && !source ? {} : null)
  const [disposing, setDisposing] = useState<RegisterRow | null>(null)
  const [info, setInfo] = useState<Info>(null)
  const { busy, error, run } = useAction()
  // Kết quả hiện ở đầu màn; nút bấm có thể ở cuối danh sách dài nên đưa thông báo vào tầm nhìn.
  const notice = useRef<HTMLDivElement>(null)
  useEffect(() => { if (error || info) notice.current?.scrollIntoView({ block: 'nearest' }) }, [error, info])

  const load = useCallback(() => run(async () => {
    await fetchRows(() => get<RegisterRow[]>(`/assets?asOf=${asOf}`))
    if (kind !== 'FixedAsset') setReview(await get<typeof review>('/assets/info-review'))
    if (kind !== 'Prepaid') setCare(Object.fromEntries((await get<CareRow[]>('/assets/care')).map(c => [c.assetId, c])))
    if (book) await fetchBook(() => get<RegisterRow[]>(`/assets/book?asOf=${asOf}`))
  }), [run, fetchRows, fetchBook, asOf, book, kind])
  useEffect(() => { load() }, [load])
  useEffect(() => {
    if (source) run(async () => {
      const request = (await get<(CardRequest & { status: string })[]>('/assets/requests')).find(r => r.id === source.id)
      if (request?.status !== 'Approved') throw new Error('Đề nghị này không còn chờ lập thẻ.')
      setCreating({ request })
    })
  }, [source, run])

  useEffect(() => {
    if (fromRepair) run(async () => {
      const repair = (await get<SourceRepair[]>('/assets/repairs')).find(r => r.id === fromRepair.id)
      if (!repair) throw new Error('Phiếu sửa chữa này không còn.')
      if (kind === 'Prepaid') setCreating({ repair }); else setImproving({ assetId: repair.assetId, repairId: repair.id })
    })
  }, [fromRepair, kind, run])

  const act = (fn: () => Promise<unknown>, msg: DoneOf) => run(async () => { const r = await fn(); setInfo(doneOf(msg, r)); setDetail(null); await load() })
  const assetChips = { active: (r: RegisterRow) => r.status === 'Active', fullyDepreciated: (r: RegisterRow) => r.status === 'Active' && toNumber(r.netBookValue) === 0, disposed: (r: RegisterRow) => r.status === 'Disposed', draft: (r: RegisterRow) => r.status === 'Draft' }
  const shown = list.filter(r => (!f.sel.group || groups.inGroup(r.id, f.sel.group)) && (!f.sel.class || (r.kind ?? 'Unset') === f.sel.class) && (!f.sel.status || r.status === f.sel.status) && (!f.chip || (f.chip in assetChips ? assetChips[f.chip as keyof typeof assetChips](r) : careMatches(f.chip, r.status, care[r.id])))
    && matchesQuery(`${r.code} ${r.name} ${r.assetAccountCode} ${r.inServiceDate} ${care[r.id]?.department ?? ''} ${care[r.id]?.custodian ?? ''}`, r.originalCost, f.q))
  const caring = kind !== 'Prepaid' && !book   // cột tình trạng là của hôm nay, không có ở sổ tại một ngày cũ
  const out = exportAll ? list : shown   // tập sẽ xuất và in

  const viewPicker = <label>Xem <select value={view} onChange={async e => { const next = e.target.value as View; if (await confirmLeave()) { setView(next); setDetail(null); setDisposing(null); setCardFor(null) } }}><option value="cards">Danh mục thẻ hiện hành</option><option value="book">Sổ tại ngày</option>{kind === 'FixedAsset' && <option value="S21-DN">S21-DN – Sổ tài sản cố định</option>}{kind !== 'Prepaid' && <option value="S22-DN">S22-DN – Sổ theo dõi tại nơi sử dụng</option>}</select></label>
  if (view === 'S21-DN' || view === 'S22-DN') return (
    <>
      <div className="toolbar"><h2>{words.title}</h2>{viewPicker}<label>Tại ngày <input type="date" value={asOf} onChange={e => setAsOf(e.target.value)} /></label></div>
      <AssetYearBook form={view} asOf={asOf} />
    </>
  )

  return (
    <>
      <div className="toolbar">
        <h2>{words.title}</h2>
        {viewPicker}
        <label>Tại ngày <input type="date" value={asOf} onChange={e => setAsOf(e.target.value)} /></label>
        <button onClick={() => load()}>Tải lại</button>
        <button className="primary" onClick={async () => { if (await confirmLeave()) { setDisposing(null); setCreating({}); setDetail(null) } }}>{words.add}</button>
        {kind !== 'Prepaid' && <QrLabelsButton items={shown.filter(r => r.status === 'Active').map(r => ({ code: r.code, name: r.name }))} />}
        {shown.length < list.length && <label>Xuất, in <select value={exportAll ? 'all' : 'shown'} onChange={e => setExportAll(e.target.value === 'all')}><option value="shown">{shown.length} thẻ đang lọc</option><option value="all">toàn bộ {list.length} thẻ</option></select></label>}
        <ExportButton disabled={book ? !bookReady : !ready} fileName={`${book ? 'So' : 'Danh_muc'}_${words.file}_${asOf}`} sheet={book ? 'Sổ tại ngày' : 'Danh mục thẻ'} title={book ? words.ledger : `Danh mục thẻ ${words.noun}`}
          subtitle={`${book ? 'Tại ngày' : `Trạng thái hiện hành, ${words.used.toLowerCase()} ghi đến ngày`} ${formatDate(asOf)}${out.length < list.length ? `, ${out.length} trong ${list.length} thẻ theo bộ lọc` : ''}`} columns={[{ header: 'Mã' }, { header: 'Tên', width: 30 }, { header: 'Loại' }, { header: 'Trạng thái' }, { header: 'TK' }, { header: 'Ngày sử dụng' },
          { header: 'Số tháng', numeric: true }, { header: 'Nguyên giá', numeric: true }, { header: words.used, numeric: true }, { header: 'Còn lại', numeric: true }, { header: 'Ngày ghi giảm' },
          ...(caring ? [{ header: 'Bộ phận đang giữ' }, { header: 'Số lần sửa', numeric: true }, { header: 'Chi phí sửa chữa', numeric: true }, { header: '% nguyên giá', numeric: true }, { header: 'Bảo hiểm' }, { header: 'Bảo hành' }, { header: 'Kiểm định' }] : [])]}
          rows={out.map(r => [r.code, r.name, kindText(r), STATUS_VI[r.status], r.assetAccountCode, r.inServiceDate, String(r.usefulLifeMonths), r.originalCost, r.accumulated, r.netBookValue, r.disposalDate, ...(caring ? careCells(care[r.id]) : [])])}
          totals={book ? [['Cộng', null, null, null, null, null, null, addMoney(out.map(r => r.originalCost)), addMoney(out.map(r => r.accumulated)), addMoney(out.map(r => r.netBookValue)), null]] : undefined} />
      </div>
      <p className="muted">Nguyên giá lấy từ bút toán đã ghi sổ (hóa đơn mua, chứng từ, số dư đầu) nên danh mục luôn khớp sổ cái; {kind === 'FixedAsset' ? 'chạy khấu hao' : 'chạy phân bổ'} hằng tháng ở tab <button className="link" onClick={() => navStore.go?.('depreciation')}>Khấu hao, phân bổ</button>. {book ? ' Đang xem sổ đúng như ngày đã chọn: thẻ ghi tăng sau ngày này không có, thẻ ghi giảm sau ngày này vẫn còn.' : ' Đang xem danh mục thẻ theo trạng thái hôm nay; muốn số của một ngày cũ thì chọn Sổ tại ngày.'} Phương pháp, kỳ ghi sổ và cách tính tháng đầu / cuối chọn theo từng thẻ{kind === 'FixedAsset' && ' (căn cứ: Thông tư 45/2013/TT-BTC)'}.</p>
      <div ref={notice}><ErrorBox error={error} />{!error && <DoneMsg done={info} />}</div>
      {kind !== 'FixedAsset' && review.length > 0 && <details className="msg"><summary>{review.length} thẻ cần xác minh thông tin trước khi dùng sổ của các ngày cũ</summary>
        <ul>{review.map(x => <li key={x.assetId}>{x.code} – {x.name}: {x.issues.join(' ')}</li>)}</ul></details>}
      {unsettled > 0 && <p className="msg">Có {unsettled} thẻ cũ chưa xác nhận là công cụ dụng cụ hay chi phí trả trước, đang nằm ở tab <button className="link" onClick={() => navStore.go?.('tools')}>Công cụ dụng cụ</button>. Bấm "Xác nhận loại" ở đó để chuyển thẻ sang đúng tab.</p>}
      {creating && <NewAsset key={creating.request?.id ?? creating.repair?.id ?? 'new'} kind={kind} request={creating.request} repair={creating.repair} accounts={accounts} groups={groups} onDone={done => { setCreating(null); if (done) { setInfo(done); load() } }} />}
      <SmartFilter label={words.ledger} state={f} patch={pf} clear={cf} shown={shown.length} total={list.length} placeholder="Tìm mã, tên, TK, ngày; ví dụ: may nghien >100tr"
        selects={[...(groups.options.length ? [{ key: 'group', label: 'Nhóm', options: groups.options }] : []), ...(tool ? [{ key: 'class', label: 'Loại', options: [{ value: 'Tool', label: 'Đã xác nhận CCDC' }, { value: 'Unset', label: 'Cần xác nhận loại' }] }] : []), { key: 'status', label: 'Trạng thái', options: Object.entries(STATUS_VI).map(([value, label]) => ({ value, label })) }]}
        chips={[{ key: 'active', label: 'Đang dùng', count: list.filter(assetChips.active).length }, { key: 'fullyDepreciated', label: kind === 'FixedAsset' ? 'Đã khấu hao hết' : 'Đã phân bổ hết', count: list.filter(assetChips.fullyDepreciated).length },
          { key: 'draft', label: 'Chưa ghi tăng', count: list.filter(assetChips.draft).length }, { key: 'disposed', label: 'Đã ghi giảm', count: list.filter(assetChips.disposed).length },
          ...(caring ? CARE_CHIPS.map(c => ({ key: c.key, label: c.label, count: list.filter(r => careMatches(c.key, r.status, care[r.id])).length })) : [])]} />
      <div className="scroll"><table className="grid">
        <thead><tr><th>Mã</th><th>Tên</th><th>Nhóm</th>{tool && <th>Loại</th>}<th>Trạng thái</th><th>TK</th><th>Ngày sử dụng</th><th>Phương pháp, kỳ ghi sổ</th><th>Tháng</th>
          <th className="num">Nguyên giá</th><th className="num">{words.used}</th><th className="num">Còn lại</th>{caring && <><th>Bộ phận đang giữ</th><th className="num">Số lần sửa</th><th className="num">Chi phí sửa chữa</th><th className="num">% nguyên giá</th><th>Bảo hiểm</th><th>Bảo hành</th><th>Kiểm định</th></>}<th>Thao tác</th></tr></thead>
        <tbody>{shown.map(r => (
          <tr key={r.id}>
            <td>{r.code}</td><td>{r.name}</td><td><EntityGroupsButton g={groups} domain="Asset" entityId={r.id} title={r.name} onSaved={groups.reload} /></td>{tool && <td>{kindText(r)}</td>}
            <td><span className={`badge ${r.status}`}>{STATUS_VI[r.status]}{r.disposalDate ? ` ${formatDate(r.disposalDate)}` : ''}</span>{caring && r.status === 'Active' && care[r.id]?.underRepair && <> <span className="badge Submitted">Đang sửa chữa</span></>}{caring && r.status === 'Active' && care[r.id]?.suspended && <> <span className="badge Submitted">{care[r.id].depreciationPaused ? 'Ngừng trích khấu hao' : 'Tạm dừng'}</span></>}</td>
            <td>{r.assetAccountCode}</td><td>{formatDate(r.inServiceDate)}</td><td title={r.method === 'UnitsOfProduction' && r.totalUnits ? `Tổng sản lượng dự kiến ${formatMoney(r.totalUnits)} ${r.unitName ?? ''}` : r.method === 'TimeBased' && r.scheduleEndDate ? `Phân bổ đến ${formatDate(r.scheduleEndDate)}` : undefined}>{METHOD_VI[r.method ?? 'StraightLine']} · {FREQ_VI[r.frequency ?? 'Monthly']}</td><td>{r.method === 'UnitsOfProduction' ? '—' : r.usefulLifeMonths}</td>
            <td className="num">{formatMoney(r.originalCost)}</td><td className="num">{formatMoney(r.accumulated)}</td><td className="num">{formatMoney(r.netBookValue)}</td>
            {caring && <CareCells c={r.status === 'Active' || r.status === 'Disposed' ? care[r.id] : undefined} live={r.status === 'Active'} />}
            <td style={{ display: 'flex', gap: 6 }}>
              {!book && <>
              <button onClick={() => run(async () => setDetail(await get<Detail>(`/assets/${r.id}`)))}>Chi tiết</button>
              <button onClick={() => { setJournalId(r.id); setDetail(null) }}>Nhật ký</button>
              {r.class === 'FixedAsset' && r.status !== 'Cancelled' && <button onClick={() => setCardFor(r)}>Thẻ S23</button>}
              {kind !== 'Prepaid' && r.status !== 'Cancelled' && <button disabled={busy} onClick={() => setProfileFor(r)}>Thông tin ghi sổ</button>}
              {r.status === 'Draft' && <>
                <button disabled={busy} onClick={() => act(() => post(`/assets/${r.id}/activate`), `Đã ghi tăng ${r.code}.`)}>Ghi tăng</button>
                <button disabled={busy} onClick={async () => { const reason = await askText('Lý do hủy thẻ:'); if (reason) act(() => post(`/assets/${r.id}/cancel`, { reason }), `Đã hủy thẻ ${r.code}.`) }}>Hủy</button>
              </>}
              {(r.status === 'Active' || r.status === 'Draft') && <button disabled={busy} onClick={() => { setSplitFor(r); setDetail(null); setJournalId(null) }}>Chia chi phí</button>}
              {r.class === 'Tool' && r.status !== 'Cancelled' && <button disabled={busy} onClick={() => { setInfoFor(r); setDetail(null); setJournalId(null) }}>{r.kind ? 'Loại, thông tin' : 'Xác nhận loại'}</button>}
              {r.status === 'Active' && r.class === 'FixedAsset' && <button disabled={busy} onClick={() => setImproving({ assetId: r.id })}>Nâng cấp</button>}
              {r.status === 'Active' && kind !== 'Prepaid' && <button disabled={busy} onClick={() => setSuspending(r)}>Tạm dừng</button>}
              {r.status === 'Active' && <button disabled={busy} onClick={async () => { if (await confirmLeave()) { setCreating(null); setDisposing(r) } }}>Ghi giảm</button>}
              {r.status === 'Disposed' && r.class === 'FixedAsset' && r.disposalDate && <DisposalButtons assetId={r.id} code={r.code} date={r.disposalDate} />}
              {r.status === 'Disposed' && <button disabled={busy} onClick={async () => {
                const reason = await askText('Lý do hủy ghi giảm:')
                if (reason) act(() => post(`/assets/${r.id}/dispose/reverse`, { reason }), `Đã hủy ghi giảm ${r.code}.`)
              }}>Hủy ghi giảm</button>}
              </>}
            </td>
          </tr>))}
          {shown.length === 0 && (book ? bookReady : ready) && <tr><td colSpan={(tool ? 13 : 12) + (caring ? 7 : 0)} className="muted">{list.length ? 'Không có thẻ khớp bộ lọc.' : `Chưa có thẻ. Bấm ${words.add} để lập thẻ đầu tiên.`}</td></tr>}
          {book && shown.length > 0 && <tr><td colSpan={tool ? 9 : 8}><b>Cộng</b></td><td className="num"><b>{formatMoney(addMoney(shown.map(r => r.originalCost)))}</b></td><td className="num"><b>{formatMoney(addMoney(shown.map(r => r.accumulated)))}</b></td><td className="num"><b>{formatMoney(addMoney(shown.map(r => r.netBookValue)))}</b></td><td /></tr>}
        </tbody>
      </table></div>

      {disposing && <Dispose row={disposing} accounts={accounts} busy={busy}
        onSubmit={(date, residualAccountId, description) => act(async () => {
          await post(`/assets/${disposing.id}/dispose`, { date, residualAccountId, description }); setDisposing(null)
        }, `Đã ghi giảm ${disposing.code}.`)}
        onCancel={() => setDisposing(null)} />}

      {splitFor && <ExpenseSplitEditor key={splitFor.id} assetId={splitFor.id} assetLabel={`${splitFor.code} – ${splitFor.name}`} accounts={accounts} onClose={() => setSplitFor(null)} />}
      {infoFor && <AllocationInfoEditor key={infoFor.id} asset={infoFor} onClose={saved => { setInfoFor(null); if (saved) { setInfo(saved); load() } }} />}
      {cardFor && <AssetCardPanel key={cardFor.id} assetId={cardFor.id} code={cardFor.code} onClose={() => setCardFor(null)} />}
      {profileFor && <AssetProfileEditor key={profileFor.id} asset={profileFor} onClose={saved => { setProfileFor(null); if (saved) { setInfo(saved); setCardFor(null); load() } }} />}
      {journalId && <AssetJournal key={journalId} assetId={journalId} onClose={() => setJournalId(null)} />}

      <Suspense fallback={null}>
        {improving && <AssetImproveModal key={improving.assetId} assetId={improving.assetId} repairId={improving.repairId} onClose={() => setImproving(null)} onSaved={msg => { setImproving(null); setInfo(msg); setDetail(null); load() }} />}
        {suspending && <AssetSuspendModal key={suspending.id} asset={suspending} onClose={() => setSuspending(null)} onChanged={load} />}
      </Suspense>

      {detail && (
        <section className="panel">
          <div className="toolbar"><h3>{detail.asset.code} – {detail.asset.name}</h3><button onClick={() => setDetail(null)}>Đóng</button></div>
          <p className="muted">Bắt đầu khấu hao {formatDate(detail.asset.scheduleStartDate)}; tính tháng đầu/cuối: {detail.asset.proration === 'Daily' ? 'theo ngày' : 'tròn tháng'}; ghi sổ {({ Monthly: 'hàng tháng', Quarterly: 'hàng quý', Yearly: 'hàng năm' } as Record<string, string>)[detail.asset.allocationFrequency] ?? 'hàng tháng'}
            {detail.asset.remainingLifeMonths ? `; chuyển từ hệ thống cũ: hao mòn đầu ${formatMoney(detail.asset.openingAccumulated)}, còn ${detail.asset.remainingLifeMonths} tháng` : ''}</p>
          {detail.asset.method !== 'UnitsOfProduction' && ['Active', 'Draft'].includes(detail.asset.status ?? '') && <div className="form-row">
            <label title="Áp dụng từ lần chạy sau; số phải ghi là lũy kế kế hoạch trừ số đã ghi nên không mất, không trùng">Kỳ ghi sổ khấu hao / phân bổ
              <select aria-label="Đổi kỳ ghi sổ" value={detail.asset.allocationFrequency} disabled={busy} onChange={e => act(() => put(`/assets/${detail.asset.id}/frequency`, { frequency: e.target.value }), `Đã đổi kỳ ghi sổ của ${detail.asset.code}; áp dụng từ lần chạy sau.`)}>
                <option value="Monthly">Hàng tháng</option><option value="Quarterly">Hàng quý</option><option value="Yearly">Hàng năm</option></select></label></div>}
          <h4>Nguồn nguyên giá</h4>
          <table className="grid"><thead><tr><th>Chứng từ</th><th>Ngày</th><th>TK</th><th className="num">Dòng bút toán</th><th className="num">Gán cho tài sản</th></tr></thead>
            <tbody>{detail.sources.map(x => <tr key={x.journalLineId}><td>{x.voucherNumber}</td><td>{formatDate(x.postingDate)}</td><td>{x.accountCode}</td>
              <td className="num">{formatMoney(x.lineAmount)}</td><td className="num">{formatMoney(x.amount)}</td></tr>)}</tbody></table>
          {!!detail.revaluations?.length && <><h4>Đánh giá lại</h4>
            <div className="scroll"><table className="grid"><thead><tr><th>Chứng từ</th><th>Ngày</th><th className="num">Nguyên giá cũ</th><th className="num">Nguyên giá mới</th><th className="num">Hao mòn cũ</th><th className="num">Hao mòn mới</th><th>Khấu hao theo giá mới từ</th></tr></thead>
              <tbody>{detail.revaluations.map(x => <tr key={x.voucherNumber}><td>{x.voucherNumber}</td><td>{formatDate(x.date)}</td><td className="num">{formatMoney(x.oldCost)}</td><td className="num">{formatMoney(x.newCost)}</td><td className="num">{formatMoney(x.oldWear)}</td><td className="num">{formatMoney(x.newWear)}</td><td>{formatDate(x.scheduleStart)}</td></tr>)}</tbody></table></div></>}
          {!!detail.children?.length && <><h4>Đại tu, chi phí trả trước của tài sản này</h4>
            <table className="grid"><thead><tr><th>Mã thẻ</th><th>Nội dung</th><th className="num">Chi phí</th><th className="num">Đã phân bổ</th><th className="num">Còn lại</th></tr></thead>
              <tbody>{detail.children.map(x => <tr key={x.id}><td>{x.code}</td><td>{x.name}</td><td className="num">{formatMoney(x.cost)}</td><td className="num">{formatMoney(x.allocated)}</td><td className="num">{formatMoney(addMoney([x.cost, '-' + x.allocated]))}</td></tr>)}</tbody></table></>}
          <h4>Kế hoạch khấu hao / phân bổ</h4>
          <table className="grid"><thead><tr><th>Tháng</th><th className="num">Kế hoạch</th><th className="num">Lũy kế</th><th className="num">Đã ghi sổ</th></tr></thead>
            <tbody>{detail.schedule.map(x => <tr key={x.periodEnd}><td>{formatMonth(x.periodEnd)}</td><td className="num">{formatMoney(x.planned)}</td>
              <td className="num">{formatMoney(x.cumulative)}</td><td className="num">{x.booked == null ? '' : formatMoney(x.booked)}</td></tr>)}</tbody></table>
        </section>
      )}
    </>
  )
}

const DUE = [['insurance', INSURANCE_VI, 'insuredUntil'], ['warranty', WARRANTY_VI, 'warrantyUntil'], ['inspection', INSPECTION_VI, 'inspectedUntil']] as const
const careCells = (c: CareRow | undefined) => c ? [c.department, String(c.repairCount), c.totalCare, c.carePercent, ...DUE.map(([state, words, until]) => c[until] ? `${words[c[state]]} (${formatDate(c[until])})` : words[c[state]])] : [null, null, null, null, null, null, null]

/** Bảy cột tình trạng của một tài sản. Thẻ đã ghi giảm chỉ còn phần chi phí, không nhắc hạn. */
function CareCells({ c, live }: { c: CareRow | undefined; live: boolean }) {
  if (!c) return <><td /><td /><td /><td /><td /><td /><td /></>
  const note = careNote(c, formatMoney)
  return <><td>{c.department ?? ''}{c.custodian ? <div className="muted">{c.custodian}</div> : null}</td><td className="num">{c.repairCount || ''}</td><td className="num" title={note || undefined}>{c.totalCare === '0' ? '' : formatMoney(c.totalCare)}{note && <div className="muted">có phần chưa khớp chứng từ</div>}</td><td className="num">{c.carePercent == null || c.carePercent === '0' ? '' : `${formatMoney(c.carePercent)}%`}</td>
    {DUE.map(([state, words, until]) => <td key={state}>{live && <><span style={{ color: STATE_COLOR[c[state]] }}>{words[c[state]]}</span>{c[until] && <div className="muted">{formatDate(c[until])}</div>}
      {state === 'insurance' && c.insuranceNote && <div className="muted">{c.insuranceNote}</div>}{state === 'inspection' && c.inspectionNote && <div className="muted">{c.inspectionNote}</div>}</>}</td>)}</>
}

function Dispose({ row, accounts, busy, onSubmit, onCancel }: {
  row: RegisterRow; accounts: ReturnType<typeof useCatalog>['accounts']; busy: boolean
  onSubmit: (date: string, accountId: string, description: string) => void; onCancel: () => void
}) {
  const [date, setDate] = useState(today())
  const [accountId, setAccountId] = useState('')
  const [description, setDescription] = useState('')
  const dirty = useUnsavedWhenChanged([date, accountId, description])
  return (
    <section className="panel">
      <h3>Ghi giảm {row.code} – {row.name}</h3>
      <p className="muted">Hệ thống ghi khấu hao của tháng ghi giảm theo cách tính tháng đã chọn, xóa nguyên giá và hao mòn; giá trị còn lại ghi vào TK chọn dưới đây. Tiền thu thanh lý lập hóa đơn bán riêng.</p>
      <label>Ngày ghi giảm <input type="date" value={date} onChange={e => setDate(e.target.value)} /></label>
      <label>TK nhận giá trị còn lại <AccountSelect accounts={accounts} value={accountId} onChange={setAccountId} ariaLabel="TK giá trị còn lại" /></label>
      <label>Căn cứ / diễn giải <input value={description} onChange={e => setDescription(e.target.value)} placeholder="Biên bản thanh lý số…" /></label>
      <div style={{ display: 'flex', gap: 8 }}>
        <button className="primary" disabled={busy || !accountId || !description.trim()} onClick={() => onSubmit(date, accountId, description)}>Ghi giảm</button>
        <button onClick={async () => { if (await confirmDiscard(dirty)) onCancel() }}>Hủy</button>
      </div>
    </section>
  )
}

function NewAsset({ accounts, groups, request, repair, kind, onDone }: { request?: CardRequest; repair?: SourceRepair; kind: CardKind; accounts: ReturnType<typeof useCatalog>['accounts']; groups: ReturnType<typeof useGroups>; onDone: (done?: Info) => void }) {
  const [groupId, setGroupId] = useState('')
  const [f, setF] = useState({
    code: '', name: request?.name ?? (repair ? `Đại tu ${repair.assetCode}: ${repair.description}`.slice(0, 200) : ''), class: (kind === 'FixedAsset' ? 'FixedAsset' : 'Tool') as 'FixedAsset' | 'Tool', assetAccountId: '', accumulatedAccountId: '', expenseAccountId: '',
    proration: 'FullMonth', frequency: 'Monthly', method: 'StraightLine', scheduleEndDate: '', decliningFactor: '', totalUnits: '', unitName: '', residualValue: '0', usefulLifeMonths: kind === 'Prepaid' ? '' : '60', inServiceDate: today(), note: '',
    takenOver: false, openingAccumulated: '0', remainingLifeMonths: '', scheduleStartDate: '',
  })
  const [alloc, setAlloc] = useState<AllocationDraft>({ kind: kind === 'FixedAsset' ? '' : kind, quantity: '', quantityUnit: '', contractRef: '', supplierId: '', parentAssetId: repair?.assetId ?? '', sourceRepairId: repair?.id ?? '' })
  // Bút toán nguồn nguyên giá gắn với đúng tài khoản đang chọn: đổi tài khoản thì danh sách cũ mất ngay, phản hồi cũ về muộn bị bỏ (cả khi lỗi).
  const { value: candidates, load: loadCandidates } = useFresh<Candidate[]>(f.assetAccountId)
  const [candidateError, setCandidateError] = useState<{ accountId: string; message: string } | null>(null)
  const [picked, setPicked] = useState<Record<string, string>>({})
  const { busy, error, run } = useAction()
  const prepaid = kind === 'Prepaid'
  const heading = useRef<HTMLHeadingElement>(null)
  useEffect(() => { heading.current?.scrollIntoView({ block: 'nearest' }) }, [])
  // Ba tài khoản được điền sẵn theo cấu hình sau khi mở form nên không tính là nội dung người dùng nhập.
  const dirty = useUnsavedWhenChanged([groupId, { ...f, assetAccountId: '', accumulatedAccountId: '', expenseAccountId: '' }, alloc, picked])
  const set = (k: keyof typeof f, v: string | boolean) => setF(x => ({ ...x, [k]: v }))
  const [defaults, setDefaults] = useState<Record<string, string>>({})   // vai trò TK mặc định → mã TK (Thiết lập → Hạch toán tự động)
  useEffect(() => {
    get<{ code: string; account: string | null }[]>('/rules/account-roles')
      .then(rs => setDefaults(Object.fromEntries(rs.filter(r => r.account).map(r => [r.code, (r.account as string).split(' – ')[0]])))).catch(() => undefined)   // account = "242 – Tên"
  }, [])
  // Điền sẵn tài khoản theo loại thẻ từ vai trò TK mặc định của công ty (chỉ khi đã đặt); vẫn đổi được.
  useEffect(() => {
    const idOf = (role: string) => accounts.find(a => a.code === defaults[role])?.id ?? ''
    if (accounts.length === 0) return
    // oxlint-disable-next-line react/set-state-in-effect -- điền sẵn tài khoản mặc định khi loại thẻ hoặc cấu hình đổi
    setF(x => x.class === 'Tool'
      ? { ...x, assetAccountId: idOf('TOOL_COST_DEFAULT') || x.assetAccountId, expenseAccountId: idOf('TOOL_EXPENSE_DEFAULT') || x.expenseAccountId }
      : { ...x, assetAccountId: idOf('ASSET_COST_DEFAULT') || x.assetAccountId, accumulatedAccountId: idOf('ASSET_ACCUMULATED_DEFAULT') || x.accumulatedAccountId,
          expenseAccountId: idOf('ASSET_EXPENSE_DEFAULT') || x.expenseAccountId })
  }, [defaults, accounts, f.class])

  const fetchCandidates = useCallback(() => {
    const accountId = f.assetAccountId
    setCandidateError(null)
    if (!accountId) return
    loadCandidates(() => get<Candidate[]>(`/assets/cost-candidates?accountId=${accountId}`))
      .catch(e => setCandidateError({ accountId, message: e instanceof Error ? e.message : String(e) }))
  }, [f.assetAccountId, loadCandidates])
  useEffect(() => {
    // oxlint-disable-next-line react/set-state-in-effect -- đổi tài khoản thì xóa lựa chọn và tải lại khoản chi phí ứng viên
    setPicked({})
    fetchCandidates()
  }, [fetchCandidates])
  const failed = candidateError !== null && candidateError.accountId === f.assetAccountId
  const view = candidateView(f.assetAccountId, candidates, failed)

  const submit = () => run(async () => {
    const money = (s: string, label: string) => { const m = parseMoney(s); if (m == null) throw new Error(`${label} không hợp lệ.`); return m }
    const costSources = pickedFrom(picked, candidates).map(([journalLineId, amount]) => ({ journalLineId, amount: money(amount, 'Số tiền gán') }))
    if (costSources.length === 0) throw new Error('Chọn ít nhất một bút toán hình thành nguyên giá.')
    // Từ đề nghị: lập thẻ và gắn vào đề nghị là một lệnh ở máy chủ.
    const a = await post<{ id: string; code: string }>(request ? `/assets/requests/${request.id}/asset` : '/assets', {
      code: f.code, name: f.name, class: f.class, assetAccountId: f.assetAccountId,
      accumulatedAccountId: f.class === 'FixedAsset' ? f.accumulatedAccountId || null : null, expenseAccountId: f.expenseAccountId,
      proration: f.proration, frequency: f.frequency, residualValue: money(f.residualValue, 'Giá trị thu hồi'), usefulLifeMonths: f.method === 'TimeBased' || f.method === 'UnitsOfProduction' ? (optionalDays(f.usefulLifeMonths, 'Thời gian sử dụng') || 1) : optionalDays(f.usefulLifeMonths, 'Thời gian sử dụng') ?? 0,
      method: f.method, scheduleEndDate: f.method === 'TimeBased' ? f.scheduleEndDate || null : null,
      decliningFactor: f.method === 'DecliningBalance' && f.decliningFactor.trim() ? money(f.decliningFactor, 'Hệ số') : null,
      totalUnits: f.method === 'UnitsOfProduction' ? money(f.totalUnits, 'Tổng sản lượng dự kiến') : null, unitName: f.method === 'UnitsOfProduction' ? f.unitName || null : null,
      allocation: f.class === 'Tool' ? allocationBody(alloc) : null,
      inServiceDate: f.inServiceDate, costSources, note: f.note || null,
      openingAccumulated: f.takenOver ? money(f.openingAccumulated, 'Hao mòn lũy kế đầu') : '0',
      remainingLifeMonths: f.takenOver ? optionalDays(f.remainingLifeMonths, 'Số tháng còn lại') ?? 0 : null,
      scheduleStartDate: f.takenOver ? f.scheduleStartDate : null,
    })
    // Thẻ đã lập xong: gắn nhóm lỗi thì báo để gắn lại ở cột Nhóm, không để người dùng bấm lập thẻ lần hai.
    let groupNote = ''
    if (groupId) {
      try { await put(`/groups/Asset/entity/${a.id}`, { groupIds: [groupId] }); await put(`/groups/Asset/entity/${a.id}/primary`, { groupId }) }
      catch (e) { groupNote = ` Chưa gắn được nhóm (${e instanceof Error ? e.message : 'lỗi'}); gắn lại ở cột Nhóm.` }
    }
    const text = `Đã lập thẻ ${a.code} (Nháp)${request ? ` cho đề nghị ${request.number}` : ''}. ${Who()} bấm "Ghi tăng" để bắt đầu ${f.class === 'Tool' ? 'phân bổ' : 'khấu hao'}.${groupNote}`
    onDone(request ? { text, links: [{ label: `Về đề nghị ${request.number}`, screen: 'assetcycle', intent: { open: { type: 'assetRequest', id: request.id } } }] } : text)
  })

  return (
    <section className="panel">
      <h3 ref={heading}>{WORDS[kind].form}</h3>
      <ErrorBox error={error} />
      {request && <p className="msg ok">Lập thẻ cho đề nghị {request.number}{request.department ? ` của ${request.department}` : ''}, dự kiến {formatMoney(request.estimatedCost)}. Tên lấy từ đề nghị; nguyên giá phải chọn từ bút toán mua đã ghi sổ bên dưới, chỉ gán phần thuộc tài sản này.</p>}
      {repair && <p className="msg ok">Lập thẻ phân bổ cho phiếu {repair.number} của {repair.assetCode}. Chọn tài khoản chi phí trả trước, rồi chọn bút toán đã tập hợp chi phí đại tu ở bảng bên dưới.</p>}
      <div className="form-grid">
        <label>Nhóm tài sản (điền sẵn mặc định)<select aria-label="Nhóm tài sản" value={groupId} onChange={e => {
          const id = e.target.value; setGroupId(id)
          if (!id) return
          const d = groups.defaultsOf(id)
          setF(x => ({ ...x, assetAccountId: d.assetAccountId ?? x.assetAccountId, accumulatedAccountId: d.accumulatedAccountId ?? x.accumulatedAccountId, expenseAccountId: d.expenseAccountId ?? x.expenseAccountId,
            usefulLifeMonths: d.usefulLifeMonths ? String(d.usefulLifeMonths) : x.usefulLifeMonths, method: d.method && (d.method !== 4 || x.class === 'FixedAsset') ? METHOD_CODE[d.method] : x.method }))
        }}><option value="">— không chọn —</option>{groups.options.filter(o => groups.byId[o.value]?.isActive).map(o => <option key={o.value} value={o.value}>{o.label}</option>)}</select></label>
        <label>Mã <input value={f.code} onChange={e => set('code', e.target.value)} /></label>
        <label>Tên <input value={f.name} onChange={e => set('name', e.target.value)} /></label>
        {f.class === 'Tool' && <AllocationFields value={alloc} onChange={setAlloc} fixedKind />}
        <label>{prepaid ? 'TK chi phí trả trước' : 'TK tài sản'} <AccountSelect accounts={accounts} value={f.assetAccountId} onChange={v => set('assetAccountId', v)} filter={a => a.cashKind === 'None' && a.openItemNature === 'None' && !a.requiresPartner} ariaLabel={prepaid ? 'TK chi phí trả trước' : 'TK tài sản'} /></label>
        {f.class === 'FixedAsset' && <label>TK hao mòn <AccountSelect accounts={accounts} value={f.accumulatedAccountId} onChange={v => set('accumulatedAccountId', v)} ariaLabel="TK hao mòn" /></label>}
        <label>TK chi phí <AccountSelect accounts={accounts} value={f.expenseAccountId} onChange={v => set('expenseAccountId', v)} ariaLabel="TK chi phí" /></label>
        <label>{prepaid ? 'Ngày bắt đầu phân bổ' : 'Ngày đưa vào sử dụng'} <input type="date" value={f.inServiceDate} onChange={e => set('inServiceDate', e.target.value)} /></label>
        <label>Phương pháp <select aria-label="Phương pháp khấu hao" value={f.method} onChange={e => setF(x => ({ ...x, method: e.target.value, ...(e.target.value === 'UnitsOfProduction' ? { frequency: 'Monthly' } : {}) }))}>
          <option value="StraightLine">Đường thẳng theo tháng</option><option value="TimeBased">Theo thời gian (số ngày thực tế)</option>
          <option value="UnitsOfProduction">Theo sản lượng</option>{f.class === 'FixedAsset' && <option value="DecliningBalance">Số dư giảm dần (có điều chỉnh)</option>}</select></label>
        {(f.method === 'StraightLine' || f.method === 'DecliningBalance') && <label>{prepaid ? 'Số tháng phân bổ' : 'Thời gian sử dụng (tháng)'} <input inputMode="numeric" value={f.usefulLifeMonths} onChange={e => set('usefulLifeMonths', e.target.value)} /></label>}
        {f.method === 'TimeBased' && <label>Phân bổ đến ngày <input type="date" aria-label="Ngày kết thúc phân bổ" value={f.scheduleEndDate} onChange={e => set('scheduleEndDate', e.target.value)} /></label>}
        {f.method === 'DecliningBalance' && <div className="msg" style={{ gridColumn: '1 / -1' }}>Chỉ áp dụng cho doanh nghiệp thuộc lĩnh vực công nghệ đòi hỏi thay đổi, phát triển nhanh và TSCĐ là máy móc, thiết bị, dụng cụ đo lường, thí nghiệm đầu tư mới (Thông tư 45/2013 Điều 13 khoản 2). Phần mềm không kiểm tra được điều kiện này.</div>}
        {f.method === 'UnitsOfProduction' && <div className="msg" style={{ gridColumn: '1 / -1' }}>Chỉ áp dụng cho TSCĐ trực tiếp tham gia sản xuất, xác định được tổng sản lượng theo công suất thiết kế và công suất sử dụng thực tế bình quân không thấp hơn 100% công suất thiết kế (Thông tư 45/2013 Điều 13 khoản 3).</div>}
        {f.method === 'DecliningBalance' && <label title="Để trống: tự chọn theo thời gian sử dụng (đến 4 năm 1,5; trên 4 đến 6 năm 2,0; trên 6 năm 2,5 — Thông tư 45/2013 Điều 13)">Hệ số điều chỉnh <QtyInput inputMode="decimal" aria-label="Hệ số số dư giảm dần" placeholder="tự động" value={f.decliningFactor} onChange={e => set('decliningFactor', e.target.value)} /></label>}
        {f.method === 'UnitsOfProduction' && <><label>Tổng sản lượng dự kiến <QtyInput inputMode="decimal" aria-label="Tổng sản lượng dự kiến" value={f.totalUnits} onChange={e => set('totalUnits', e.target.value)} /></label>
          <label>Đơn vị sản lượng <input aria-label="Đơn vị sản lượng" placeholder="tấn, giờ máy, km…" value={f.unitName} onChange={e => set('unitName', e.target.value)} /></label></>}
        <label>Giá trị thu hồi ước tính <MoneyInput value={f.residualValue} onChange={e => set('residualValue', e.target.value)} /></label>
        {(f.method === 'StraightLine' || f.method === 'DecliningBalance') && <label>Tính tháng đầu/cuối <select value={f.proration} onChange={e => set('proration', e.target.value)}>
          <option value="Daily">Theo số ngày sử dụng (Thông tư 45/2013 Điều 9 khoản 9)</option><option value="FullMonth">Tròn tháng (tính tháng tăng, không tính tháng giảm)</option></select>
          {f.class === 'FixedAsset' && f.proration === 'FullMonth' && <span className="muted" style={{ fontSize: 12 }}>Thông tư 45/2013 tính khấu hao TSCĐ từ ngày tăng / giảm theo số ngày của tháng; tròn tháng là chính sách nội bộ, chênh lệch phải điều chỉnh khi quyết toán thuế.</span>}</label>}
        <label title="Số phải ghi mỗi kỳ là lũy kế theo kế hoạch trừ số đã ghi, nên ghi theo quý hoặc năm thì dồn đủ các tháng trước đó; thẻ kết thúc giữa quý / năm thì ghi nốt ở tháng kết thúc">Ghi sổ khấu hao / phân bổ <select aria-label="Kỳ ghi sổ" value={f.frequency} disabled={f.method === 'UnitsOfProduction'} onChange={e => set('frequency', e.target.value)}>
          <option value="Monthly">Hàng tháng</option><option value="Quarterly">Hàng quý (cuối quý của năm tài chính)</option><option value="Yearly">Hàng năm (cuối năm tài chính)</option></select></label>
        <label><input type="checkbox" checked={f.takenOver} onChange={e => set('takenOver', e.target.checked)} /> Chuyển từ hệ thống cũ (đã khấu hao một phần)</label>
        {f.takenOver && <>
          <label>Hao mòn lũy kế đến ngày chuyển <MoneyInput value={f.openingAccumulated} onChange={e => set('openingAccumulated', e.target.value)} /></label>
          <label>Số tháng còn lại <input inputMode="numeric" value={f.remainingLifeMonths} onChange={e => set('remainingLifeMonths', e.target.value)} /></label>
          <label>Bắt đầu khấu hao trên hệ thống mới <input type="date" value={f.scheduleStartDate} onChange={e => set('scheduleStartDate', e.target.value)} /></label>
        </>}
      </div>
      <h4>{prepaid ? 'Bút toán ghi nhận chi phí trả trước (phát sinh Nợ tài khoản trên, đã ghi sổ)' : 'Bút toán hình thành nguyên giá (phát sinh Nợ TK tài sản, đã ghi sổ)'}</h4>
      {view === 'loading' && <p className="muted">Đang tải bút toán của tài khoản này…</p>}
      {view === 'error' && <div className="msg error" role="alert">Chưa tải được bút toán của tài khoản này: {candidateError?.message} <button disabled={busy} onClick={fetchCandidates}>Thử lại</button></div>}
      {view === 'empty' && <p className="muted">Không có bút toán nào còn chưa gán trên tài khoản này.{prepaid && ' Ghi sổ hóa đơn hoặc phiếu chi vào bên Nợ tài khoản này trước, rồi lập thẻ.'}</p>}
      {view === 'list' && <div className="scroll"><table className="grid"><thead><tr><th></th><th>Chứng từ</th><th>Ngày</th><th>Diễn giải</th><th className="num">Số tiền</th><th className="num">Đã gán</th><th className="num">Gán cho thẻ này</th></tr></thead>
        <tbody>{(candidates ?? []).map(c => <tr key={c.journalLineId}>
          <td><input type="checkbox" aria-label={`Chọn ${c.voucherNumber}`} checked={c.journalLineId in picked} onChange={e => setPicked(p => {
            const n = { ...p }; if (e.target.checked) n[c.journalLineId] = remaining(c); else delete n[c.journalLineId]; return n })} /></td>
          <td>{c.voucherNumber}</td><td>{formatDate(c.postingDate)}</td><td>{c.description}</td><td className="num">{formatMoney(c.lineAmount)}</td><td className="num">{formatMoney(c.assigned)}</td>
          <td className="num">{c.journalLineId in picked && <MoneyInput value={picked[c.journalLineId]} aria-label="Số tiền gán"
            onChange={e => setPicked(p => ({ ...p, [c.journalLineId]: e.target.value }))} />}</td>
        </tr>)}</tbody></table></div>}
      <div style={{ display: 'flex', gap: 8, marginTop: 8 }}>
        <button className="primary" disabled={busy || !f.code || !f.name || !f.assetAccountId || !f.expenseAccountId} onClick={submit}>Lưu nháp</button>
        <button onClick={async () => { if (await confirmDiscard(dirty)) onDone() }}>Hủy</button>
      </div>
    </section>
  )
}
