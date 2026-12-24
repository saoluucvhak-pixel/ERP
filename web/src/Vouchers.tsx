import { PRODUCT_NAME } from './brand'
import { useCallback, useEffect, useEffectEvent, useMemo, useRef, useState } from 'react'
import { get, post, put, type Voucher, session } from './api'
import { askForm, askReversal, askText } from './ask'
import { remainingSteps, runBatch, splitBatch, unfinished, type BatchDoc, type BatchRow, type BatchStep } from './batch'
import { withRowVersion } from './actions'
import { AccountSelect, ErrorBox, ExportButton, PartnerSelect, PrintedAt, StatusBar } from './common'
import { CASHFLOW_VI, STATUS_VI, TYPE_VI } from './labels'
import { useAction, useCatalog } from './hooks'
import { PrintCompany, PrintJob } from './print'
import { confirmDiscard, useDraftGuard } from './unsaved'
import { useListIntent, useOpenTarget } from './opentarget'
import { enterMoves } from './enternav'
import { confirmNotDuplicate } from './suspects'
import { PasteLines } from './PasteLines'
import type { PasteColumn, PasteRow } from './pastetable'
import { CashDocsView } from './CashDocs'
import { canCopyVoucher, canEditAsCashDoc, canEditJournalVoucher, CASH_TYPES, isModuleGenerated } from './voucherguards'
import { SmartFilter } from './SmartFilter'
import { loadEveryPage } from './exportfile'
import { useFilterState } from './filterstate'
import { addMoney, amountInWords, formatDate, formatMoney, parseMoney, today } from './money'

interface LineDraft { accountId: string; side: 'D' | 'C'; amount: string; partnerId: string; description: string; cashFlowCode: string }
const emptyLine = (side: 'D' | 'C'): LineDraft => ({ accountId: '', side, amount: '', partnerId: '', description: '', cashFlowCode: '' })

export function VouchersView() {
  const list0 = useListIntent()   // từ Tổng quan / bảng kiểm đóng kỳ: đúng trạng thái và khoảng ngày đã đếm
  const [fs, patchFs, clearFs] = useFilterState('vouchers', list0 && { sel: { status: list0.status ?? '' }, from: list0.from ?? '', to: list0.to ?? '' })
  const { from, to } = fs
  const status = fs.sel.status ?? ''
  const type = fs.sel.type ?? ''
  const [search, setSearch] = useState(fs.q.trim())
  const [printing, setPrinting] = useState(false)
  const [batch, setBatch] = useState<{ label: string; rows: BatchRow[] } | null>(null)
  const [onlyLeft, setOnlyLeft] = useState(false)
  const [page, setPage] = useState(0)
  useEffect(() => { const t = setTimeout(() => { setSearch(fs.q.trim()); setPage(0) }, 350); return () => clearTimeout(t) }, [fs.q])
  const [total, setTotal] = useState(0)
  const [list, setList] = useState<Voucher[]>([])
  const [selected, setSelected] = useState<Voucher | null>(null)
  const openId = useOpenTarget('voucher')
  useEffect(() => { if (openId) get<Voucher>(`/vouchers/${openId}`).then(setSelected).catch(() => { /* chứng từ không còn / không có quyền: giữ danh sách */ }) }, [openId])
  const [editing, setEditing] = useState<Voucher | 'new' | { copyOf: Voucher } | null>(null)
  const [checked, setChecked] = useState<Map<string, Voucher>>(new Map())   // giữ cả chứng từ ngoài trang đang xem khi chọn hết kết quả lọc
  const { busy, error, run } = useAction()
  const loadSeq = useRef(0)
  const [info, setInfo] = useState('')
  const [infoBad, setInfoBad] = useState(false)   // kết quả Kiểm tra có lỗi: hiện màu lỗi, không bị thông báo chung ghi đè
  const accountId = fs.sel.account ?? ''
  const { accounts: allAccounts } = useCatalog()

  const pageQuery = useCallback((skip: number, take: number) => new URLSearchParams({ ...(from ? { from } : {}), ...(to ? { to } : {}), skip: String(skip), take: String(take), ...(status ? { status } : {}), ...(type ? { type } : {}), ...(search ? { text: search } : {}), ...(accountId ? { accountId } : {}) }), [from, to, status, type, search, accountId])
  // Đổi điều kiện lọc thì lựa chọn cũ không còn đúng tập đang xem.
  const chosenFor = useRef(pageQuery)
  const load = useCallback(() => run(async () => {
    const q = pageQuery(page * PAGE, PAGE)
    if (chosenFor.current !== pageQuery) { chosenFor.current = pageQuery; setChecked(new Map()) }
    const mine = ++loadSeq.current
    const data = await get<{ items: Voucher[]; total: number }>(`/vouchers?${q}`)
    if (mine !== loadSeq.current) return   // bộ lọc / trang đã đổi: bỏ phản hồi cũ
    setList(data.items)
    setTotal(data.total)
    // Chứng từ được worklist chỉ định giữ nguyên dù nằm ngoài bộ lọc / trang hiện tại.
    setSelected(s => (s ? data.items.find(v => v.id === s.id) ?? (s.id === openId ? s : null) : null))
    setChecked(c => { const n = new Map(c); for (const v of data.items) if (n.has(v.id)) n.set(v.id, v); return n })   // phiên bản mới nhất của chứng từ đã chọn
  }), [pageQuery, page, run, openId])
  const tick = (docs: Voucher[], on: boolean) => setChecked(c => { const n = new Map(c); for (const x of docs) if (on) n.set(x.id, x); else n.delete(x.id); return n })
  /** Mọi chứng từ khớp bộ lọc, đủ các trang; danh sách đổi giữa chừng hoặc khác số đang hiện thì dừng. */
  const everyMatch = (expected?: number) => loadEveryPage((skip, take) => get<{ items: Voucher[]; total: number }>(`/vouchers?${pageQuery(skip, take)}`), v => v.id, { expected })
  /** Chọn mọi chứng từ khớp bộ lọc, kể cả ở trang khác; sau đó bỏ dấu từng chứng từ muốn loại. */
  const chooseAll = () => run(async () => {
    const all = new Map((await everyMatch()).map(v => [v.id, v]))
    if (chosenFor.current === pageQuery) setChecked(all)
  }, { exclusive: true })
  useEffect(() => { load() }, [load])

  // label có thể là hàm của kết quả fn, để thông báo cuối cùng (kể cả lỗi kiểm tra chi tiết) được đặt MỘT lần, sau khi action kết thúc.
  const act = (label: string | ((result: any) => { text: string; bad?: boolean }), fn: () => Promise<unknown>, needs?: string) => run(async () => {
    const result = await fn()
    const out = typeof label === 'function' ? label(result) : { text: label, bad: false }
    setInfo(out.text); setInfoBad(!!out.bad)
    await load()
  }, { exclusive: true, needs })   // bấm đúp không gửi hai lần; thiếu quyền thì báo ngay thay vì chờ máy chủ từ chối
  // Làm theo lô: lần lượt theo ngày ghi sổ, qua đúng các thao tác của từng chứng từ nên mọi kiểm tra vẫn áp dụng; mỗi chứng từ có kết quả riêng.
  const batchApi = {
    step: (d: BatchDoc, s: BatchStep) => post<Voucher>(withRowVersion(`/vouchers/${d.id}/${s}`, d.rowVersion)),
    read: (id: string) => get<Voucher>(`/vouchers/${id}`), expired: () => !session.token,
  }
  const runDocs = async (label: string, docs: BatchDoc[], steps: BatchStep[]) => {
    const rows = await runBatch(docs, steps, batchApi, r => setBatch({ label, rows: r }))
    setBatch({ label, rows })
    const left = unfinished(rows), skipped = rows.filter(r => r.state === 'skipped').length
    setInfoBad(left.length > 0)
    setInfo(`${label}: ${rows.filter(r => r.state === 'done').length}/${rows.length} chứng từ.${skipped ? ` Bỏ qua ${skipped}.` : ''}${left.length ? ` Còn ${left.length} chứng từ cần xử lý, xem bảng kết quả.` : ''}`)
    setChecked(new Map())
    await load()
  }
  const byDate = (a: Voucher, b: Voucher) => (a.postingDate === b.postingDate ? (a.number < b.number ? -1 : 1) : a.postingDate < b.postingDate ? -1 : 1)
  const bulk = (label: string, steps: BatchStep[]) => run(async () => {
    const docs = [...checked.values()].sort(byDate), { go, out } = splitBatch(docs, steps)
    const ok = await askForm({ title: `${steps.map(s => STEP_VI[s]).join(' và ').replace(/^./, c => c.toUpperCase())} ${go.length} chứng từ`, ok: 'Làm', note: [
      `Đã chọn ${docs.length}, thực hiện ${go.length}, tổng ${formatMoney(addMoney(go.map(d => d.totalDebit)))} đồng, ngày hạch toán từ ${formatDate(go[0]?.postingDate)} đến ${formatDate(go.at(-1)?.postingDate)}.`,
      ...(out.length ? [`Loại ra: ${out.map(x => `${x.count} ${(STATUS_VI[x.status] ?? x.status).toLowerCase()}`).join(', ')} (trạng thái không hợp với lệnh này).`] : []),
      'Từng chứng từ được xử lý riêng: chứng từ không qua kiểm tra được liệt kê, các chứng từ khác vẫn tiếp tục.'].join('\n') })
    if (ok) await runDocs(label, docs, steps)
  }, { exclusive: true })
  /** Làm tiếp phần còn lại: đọc lại trạng thái thật, cho xem trước rồi mới gửi đúng bước còn thiếu. */
  const resume = () => run(async () => {
    if (!batch) return
    const left = unfinished(batch.rows), steps = left[0].steps
    const docs = (await Promise.all(left.map(r => get<Voucher>(`/vouchers/${r.id}`)))).sort(byDate)
    const ok = await askForm({ title: `Làm tiếp ${docs.length} chứng từ`, ok: 'Làm tiếp', note: docs.map(d => {
      const todo = remainingSteps(d.status, steps)
      return `${d.number}: ${STATUS_VI[d.status] ?? d.status} → ${todo === null ? 'bỏ qua' : todo.length === 0 ? 'đã xong' : todo.map(x => STEP_VI[x]).join(', ')}`
    }).join('\n') })
    if (ok) await runDocs(batch.label, docs, steps)
  }, { exclusive: true })
  const listExport = { fileName: `Chung_tu_${from}_${to}`, sheet: 'Chứng từ', title: 'Danh sách chứng từ kế toán', columns: EXPORT_COLUMNS }
  const account = allAccounts.find(a => a.id === accountId)
  const filterText = [from || to ? `Ngày hạch toán từ ${from ? formatDate(from) : 'đầu'} đến ${to ? formatDate(to) : 'nay'}` : 'Mọi ngày hạch toán', status && `trạng thái ${status.split(',').map(s => STATUS_VI[s] ?? s).join(', ')}`, type && `loại ${TYPE_VI[type] ?? type}`, account && `tài khoản ${account.code}`, search && `tìm "${search}"`].filter(Boolean).join('; ')
  const count = (...s: string[]) => [...checked.values()].filter(x => s.includes(x.status)).length

  if (editing && editing !== 'new' && !('copyOf' in editing) && canEditAsCashDoc(editing))
    return <CashDocsView voucher={editing} onDone={() => { setEditing(null); load() }} />
  if (editing) return <VoucherForm voucher={editing === 'new' || 'copyOf' in editing ? null : editing} template={editing !== 'new' && 'copyOf' in editing ? editing.copyOf : null} onDone={() => { setEditing(null); load() }} />

  const v = selected
  return (
    <>
      <div className="toolbar">
        <h2>Chứng từ kế toán</h2>
        <button onClick={() => load()} disabled={busy}>Tải lại</button>
        <ExportButton {...listExport} subtitle={filterText} disabled={busy || list.length === 0} rows={exportRows(list)} count={total} load={async () => exportData(await everyMatch(total))} />
        <button className="primary" onClick={() => setEditing('new')}>Thêm chứng từ</button>
      </div>
      <SmartFilter label="Chứng từ" state={fs} patch={p => { patchFs(p); setPage(0) }} clear={() => { clearFs(); setPage(0) }} dateLabel="ngày hạch toán"
        placeholder="Tìm số chứng từ, diễn giải" hint="Tìm theo số chứng từ hoặc diễn giải (máy chủ tìm trên toàn bộ kỳ đã chọn)."
        selects={[{ key: 'status', label: 'Trạng thái', options: [...Object.entries(STATUS_VI).map(([value, label]) => ({ value, label })), { value: 'Submitted,Approved', label: 'Chờ duyệt hoặc chờ ghi sổ' }] },
          { key: 'type', label: 'Loại', options: Object.entries(TYPE_VI).map(([value, label]) => ({ value, label })) }]}
        shown={list.length} total={total} />
      <div className="toolbar"><label>Tài khoản<AccountSelect accounts={allAccounts} value={accountId} onChange={id => { patchFs({ sel: { ...fs.sel, account: id } }); setPage(0) }} ariaLabel="Lọc theo tài khoản" /></label></div>
      <ErrorBox error={error} />
      {info && !error && <div className={infoBad ? 'msg error' : 'msg ok'}>{info}</div>}
      {checked.size > 0 && <div className="toolbar panel">
        <strong>Đã chọn {checked.size} chứng từ</strong>
        <ExportButton {...listExport} chosen subtitle={`${filterText}. Chỉ gồm ${checked.size} chứng từ đã chọn`} disabled={busy} {...exportData([...checked.values()].sort(byDate))} />
        <button disabled={busy || !count('Draft')} onClick={() => bulk('Đã gửi duyệt', ['submit'])}>Gửi duyệt ({count('Draft')})</button>
        <button disabled={busy || !count('Submitted')} onClick={() => bulk('Đã duyệt', ['approve'])}>Duyệt ({count('Submitted')})</button>
        <button disabled={busy || !count('Approved')} onClick={() => bulk('Đã ghi sổ', ['post'])}>Ghi sổ ({count('Approved')})</button>
        <button className="primary" disabled={busy || !count('Submitted')} onClick={() => bulk('Đã duyệt và ghi sổ', ['approve', 'post'])}>Duyệt và ghi sổ ({count('Submitted')})</button>
        <button disabled={busy} onClick={() => setChecked(new Map())}>Bỏ chọn</button>
        {total > list.length && checked.size < total && <button disabled={busy} onClick={chooseAll}>Chọn cả {total} kết quả lọc</button>}
        <span className="muted">Làm lần lượt theo ngày; chứng từ nào không qua kiểm tra được liệt kê, các chứng từ khác vẫn tiếp tục.</span>
      </div>}
      {batch && <section className="panel" aria-label="Kết quả làm theo lô">
        <div className="toolbar"><strong>Kết quả: {batch.label.toLowerCase()}</strong>
          <label><input type="checkbox" checked={onlyLeft} onChange={e => setOnlyLeft(e.target.checked)} /> Chỉ chứng từ còn phải xử lý</label>
          {unfinished(batch.rows).length > 0 && <button className="primary" disabled={busy} onClick={resume}>Làm tiếp {unfinished(batch.rows).length} chứng từ</button>}
          <button disabled={busy} onClick={() => setBatch(null)}>Đóng bảng kết quả</button></div>
        <div className="scroll"><table className="grid"><thead><tr><th>Chứng từ</th><th>Kết quả</th><th>Trạng thái hiện tại</th><th>Lý do</th></tr></thead>
          <tbody>{(onlyLeft ? unfinished(batch.rows) : batch.rows).map(r => <tr key={r.id}><td><button className="link" onClick={() => run(async () => setSelected(await get<Voucher>(`/vouchers/${r.id}`)))}>{r.number}</button></td>
            <td>{BATCH_VI[r.state]}</td><td>{STATUS_VI[r.status] ?? r.status}</td><td style={{ whiteSpace: 'normal' }}>{r.error}</td></tr>)}</tbody></table></div>
      </section>}
      {v && (
        <div className="panel">
          <div className="toolbar">
            <strong>{v.number}</strong> <span className={`badge ${v.status}`}>{STATUS_VI[v.status]}</span>
            <span className="muted">{TYPE_VI[v.voucherType] ?? v.voucherType} · {formatDate(v.postingDate)} · {v.description}</span>
            <span style={{ marginLeft: 'auto' }} />
            {v.status === 'Draft' && !isModuleGenerated(v) && (CASH_TYPES.includes(v.voucherType) ? canEditAsCashDoc(v) : canEditJournalVoucher(v)) && <button onClick={() => setEditing(v)}>Sửa</button>}
            <button onClick={() => act(errs => errs.length
              ? { text: errs.map((e: { lineNo: number | null; message: string }) => `${e.lineNo ? 'Dòng ' + e.lineNo + ': ' : ''}${e.message}`).join(' | '), bad: true }
              : { text: 'Hợp lệ, có thể gửi duyệt.' },
            () => post<{ code: string; message: string; lineNo: number | null }[]>(`/vouchers/${v.id}/validate`))}>Kiểm tra</button>
            {v.status === 'Posted' && <button className="danger" onClick={async () => {
              const a = await askReversal(v.number, v.postingDate)
              if (a) act('Đã đảo bút toán', () => post(`/vouchers/${v.id}/reverse`, { reversalDate: a.date, reason: a.reason }), 'voucher.reverse')
            }}>Đảo</button>}
            {v.status === 'Submitted' && <button disabled={busy} title="Người lập rút chứng từ đang chờ duyệt về nháp để sửa" onClick={async () => {
              const reason = await askText('Lý do thu hồi:'); if (reason) act('Đã thu hồi về nháp', () => post(withRowVersion(`/vouchers/${v.id}/recall`, v.rowVersion), { reason }), 'voucher.submit')
            }}>Thu hồi</button>}
            {(v.status === 'Draft' || v.status === 'Submitted') && <button className="danger" onClick={async () => {
              const reason = await askText('Lý do hủy:'); if (reason) act('Đã hủy', () => post(withRowVersion(`/vouchers/${v.id}/cancel`, v.rowVersion), { reason }))
            }}>Hủy</button>}
            {canCopyVoucher(v) && <button onClick={() => setEditing({ copyOf: v })}>Sao chép</button>}
            <button onClick={() => setPrinting(true)}>In chứng từ</button>
          </div>
          <StatusBar steps={VOUCHER_STEPS} current={v.status} stopped={{ Reversed: 'Đã đảo', Cancelled: 'Đã hủy' }}>
              {v.status === 'Draft' && <button disabled={busy} onClick={() => act('Đã gửi duyệt', () => post(withRowVersion(`/vouchers/${v.id}/submit`, v.rowVersion)), 'voucher.submit')}>Gửi duyệt</button>}
              {v.status === 'Submitted' && <button disabled={busy} onClick={() => act('Đã duyệt', () => post(withRowVersion(`/vouchers/${v.id}/approve`, v.rowVersion)), 'voucher.approve')}>Duyệt</button>}
              {(v.status === 'Submitted' || v.status === 'Approved') && <button onClick={async () => {
              const reason = await askText('Lý do trả lại:'); if (reason) act('Đã trả lại', () => post(withRowVersion(`/vouchers/${v.id}/reject`, v.rowVersion), { reason }))
            }}>Trả lại</button>}
              {v.status === 'Approved' && <button className="primary" disabled={busy} onClick={() => act('Đã ghi sổ', () => post(withRowVersion(`/vouchers/${v.id}/post`, v.rowVersion)), 'voucher.post')}>Ghi sổ</button>}
          </StatusBar>
          <LinesTable voucher={v} />
          {printing && <VoucherPrint voucher={v} onDone={() => setPrinting(false)} />}
        </div>
      )}
      <div className="scroll">
        <table className="grid">
          <thead><tr><th><input type="checkbox" aria-label="Chọn tất cả chứng từ trên trang" checked={list.length > 0 && list.every(x => checked.has(x.id))}
            onChange={e => tick(list, e.target.checked)} /></th>
            <th>Ngày HT</th><th>Số</th><th>Loại</th><th>Diễn giải</th><th className="num">Số tiền</th><th>Trạng thái</th></tr></thead>
          <tbody>
            {list.map(x => (
              <tr key={x.id} className={x.id === v?.id ? 'selected' : ''} onClick={() => setSelected(x)} style={{ cursor: 'pointer' }}>
                <td onClick={e => e.stopPropagation()}><input type="checkbox" aria-label={`Chọn ${x.number}`} checked={checked.has(x.id)}
                  onChange={e => tick([x], e.target.checked)} /></td>
                <td>{formatDate(x.postingDate)}</td><td>{x.number}</td><td>{TYPE_VI[x.voucherType] ?? x.voucherType}</td><td>{x.description}</td>
                <td className="num">{formatMoney(x.totalDebit)}</td><td><span className={`badge ${x.status}`}>{STATUS_VI[x.status]}</span></td>
              </tr>
            ))}
            {list.length === 0 && <tr><td colSpan={7} className="muted">Không có chứng từ trong khoảng đã chọn.</td></tr>}
          </tbody>
        </table>
      </div>
      <div className="toolbar">
        <span className="muted">{total === 0 ? '' : `Dòng ${page * PAGE + 1}–${page * PAGE + list.length} / ${total}`}</span>
        <button disabled={busy || page === 0} onClick={() => setPage(p => p - 1)}>← Trang trước</button>
        <button disabled={busy || (page + 1) * PAGE >= total} onClick={() => setPage(p => p + 1)}>Trang sau →</button>
      </div>
    </>
  )
}

const PAGE = 200
const EXPORT_COLUMNS = [{ header: 'Ngày HT', width: 12 }, { header: 'Số', width: 16 }, { header: 'Loại', width: 22 }, { header: 'Diễn giải', width: 50 }, { header: 'Số tiền', numeric: true, width: 18 }, { header: 'Trạng thái', width: 14 }]
const exportRows = (docs: Voucher[]) => docs.map(x => [x.postingDate, x.number, TYPE_VI[x.voucherType] ?? x.voucherType, x.description ?? '', x.totalDebit, STATUS_VI[x.status] ?? x.status])
const exportData = (docs: Voucher[]) => ({ rows: exportRows(docs), totals: [['Cộng', '', '', `${docs.length} chứng từ`, addMoney(docs.map(d => d.totalDebit)), '']] })
const STEP_VI: Record<BatchStep, string> = { submit: 'gửi duyệt', approve: 'duyệt', post: 'ghi sổ' }
const BATCH_VI: Record<BatchRow['state'], string> = { done: 'Xong', failed: 'Không làm được', unknown: 'Chưa rõ kết quả', waiting: 'Chưa chạy', skipped: 'Bỏ qua' }

const VOUCHER_STEPS = [{ key: 'Draft', label: 'Nháp' }, { key: 'Submitted', label: 'Chờ duyệt' }, { key: 'Approved', label: 'Đã duyệt' }, { key: 'Posted', label: 'Đã ghi sổ' }]

/** Printed voucher (internal layout — the legal forms of the accounting regime are not reproduced until verified). */
function VoucherPrint({ voucher: v, onDone }: { voucher: Voucher; onDone: () => void }) {
  const { accounts, partners } = useCatalog()
  const acc = (id: string) => accounts.find(a => a.id === id)?.code ?? ''
  const par = (id: string | null) => (id ? partners.find(p => p.id === id) : undefined)
  const d = (s: string) => s.split('-').reverse().join('/')
  if (CASH_TYPES.includes(v.voucherType)) {
    const receipt = v.voucherType === 'CR' || v.voucherType === 'BR'
    const p = par(v.partnerId ?? v.lines.find(l => l.partnerId)?.partnerId ?? null)
    const main = acc(v.mainAccountId ?? '')
    const counter = [...new Set(v.lines.filter(l => l.accountId !== v.mainAccountId).map(l => acc(l.accountId)).filter(Boolean))].join(', ')
    const title = `${receipt ? 'PHIẾU THU' : 'PHIẾU CHI'}${v.voucherType === 'BR' || v.voucherType === 'BP' ? ' (BÁO ' + (receipt ? 'CÓ' : 'NỢ') + ' NGÂN HÀNG)' : ''}`
    return (
      <PrintJob onDone={onDone} ready={accounts.length > 0}>
        <div><b><PrintCompany /></b></div>
        <h1>{title}</h1>
        <div className="center">Ngày {d(v.voucherDate)} · Số: <b>{v.number}</b></div>
        <div className="center">{receipt ? 'Nợ' : 'Có'}: {main} · {receipt ? 'Có' : 'Nợ'}: {counter}</div>
        {v.status !== 'Posted' && <div className="center" style={{ marginTop: 6 }}><span className="stamp">{STATUS_VI[v.status]?.toUpperCase()} — CHƯA GHI SỔ</span></div>}
        <p>Họ và tên người {receipt ? 'nộp' : 'nhận'} tiền: <b>{v.counterpartyName || (p ? p.name : '…………………………………')}</b></p>
        <p>Đơn vị, địa chỉ: {v.counterpartyUnit || p?.address || '…………………………………………………'}{p?.taxCode ? ` · MST: ${p.taxCode}` : ''}</p>
        <p>Lý do {receipt ? 'nộp' : 'chi'}: {v.description}</p>
        <p>Số tiền: <b>{formatMoney(v.totalDebit)}</b> đồng</p>
        <p>Bằng chữ: <i>{amountInWords(v.totalDebit)}</i></p>
        <p>Kèm theo: ………… chứng từ gốc.</p>
        <div className="signs">
          <div><b>Giám đốc</b><br /><i>(Ký, họ tên, đóng dấu)</i></div><div><b>Kế toán trưởng</b><br /><i>(Ký, họ tên)</i></div>
          <div><b>Người lập phiếu</b><br /><i>(Ký, họ tên)</i></div><div><b>Người {receipt ? 'nộp' : 'nhận'} tiền</b><br /><i>(Ký, họ tên)</i></div>
          {v.voucherType === 'CR' || v.voucherType === 'CP' ? <div><b>Thủ quỹ</b><br /><i>(Ký, họ tên)</i></div> : null}
        </div>
        <div className="foot">Mẫu in nội bộ {PRODUCT_NAME} — chưa đối chiếu với mẫu chứng từ theo chế độ kế toán [CẦN XÁC MINH]. In lúc <PrintedAt />.</div>
      </PrintJob>
    )
  }
  return (
    <PrintJob onDone={onDone} ready={accounts.length > 0}>
      <div><b><PrintCompany /></b></div>
      <h1>{(TYPE_VI[v.voucherType] ?? 'Chứng từ kế toán').toUpperCase()}</h1>
      <div className="center">Số: <b>{v.number}</b> · Ngày chứng từ: {d(v.voucherDate)} · Ngày ghi sổ: {d(v.postingDate)}</div>
      {v.status !== 'Posted' && <div className="center" style={{ marginTop: 6 }}><span className="stamp">{STATUS_VI[v.status]?.toUpperCase()} — CHƯA GHI SỔ</span></div>}
      <p>Nội dung: {v.description}</p>
      <table>
        <thead><tr><th>STT</th><th>Diễn giải</th><th>TK Nợ</th><th>TK Có</th><th>Đối tượng</th><th>Số tiền</th></tr></thead>
        <tbody>{v.lines.map(l => {
          const p = par(l.partnerId)
          return <tr key={l.lineNo}><td className="center">{l.lineNo}</td><td>{l.description ?? v.description}</td>
            <td>{l.side === 'D' ? acc(l.accountId) : ''}</td><td>{l.side === 'C' ? acc(l.accountId) : ''}</td>
            <td>{p ? `${p.code} – ${p.name}` : ''}</td><td className="num">{formatMoney(l.amount)}</td></tr>
        })}</tbody>
        <tfoot><tr><td colSpan={5}><b>Cộng</b> (Nợ = Có)</td><td className="num"><b>{formatMoney(v.totalDebit)}</b></td></tr></tfoot>
      </table>
      <p>Bằng chữ: <i>{amountInWords(v.totalDebit)}</i></p>
      <div className="signs"><div><b>Người lập</b><br /><i>(Ký, họ tên)</i></div><div><b>Kế toán trưởng</b><br /><i>(Ký, họ tên)</i></div><div><b>Giám đốc</b><br /><i>(Ký, họ tên, đóng dấu)</i></div></div>
      <div className="foot">Mẫu in nội bộ {PRODUCT_NAME} — chưa đối chiếu với mẫu chứng từ theo chế độ kế toán [CẦN XÁC MINH]. In lúc <PrintedAt />.</div>
    </PrintJob>
  )
}

function LinesTable({ voucher }: { voucher: Voucher }) {
  const { accounts, partners } = useCatalog()
  const acc = (id: string) => accounts.find(a => a.id === id)?.code ?? id.slice(0, 8)
  const par = (id: string | null) => (id ? partners.find(p => p.id === id)?.code ?? '' : '')
  return (
    <div className="scroll"><table className="grid">
      <thead><tr><th>#</th><th>Tài khoản</th><th>Đối tượng</th><th>Diễn giải</th><th className="num">Nợ</th><th className="num">Có</th></tr></thead>
      <tbody>
        {voucher.lines.map(l => (
          <tr key={l.lineNo}><td>{l.lineNo}</td><td>{acc(l.accountId)}</td><td>{par(l.partnerId)}</td><td>{l.description}</td>
            <td className="num">{l.side === 'D' ? formatMoney(l.amount) : ''}</td><td className="num">{l.side === 'C' ? formatMoney(l.amount) : ''}</td></tr>
        ))}
      </tbody>
      <tfoot><tr><td colSpan={4}>Cộng</td><td className="num">{formatMoney(voucher.totalDebit)}</td><td className="num">{formatMoney(voucher.totalCredit)}</td></tr></tfoot>
    </table></div>
  )
}

function VoucherForm({ voucher, template, onDone }: { voucher: Voucher | null; template: Voucher | null; onDone: () => void }) {
  const src = voucher ?? template
  const { accounts, partners } = useCatalog()
  const [type, setType] = useState(src?.voucherType ?? 'GJ')
  const [voucherDate, setVoucherDate] = useState(voucher?.voucherDate ?? today())
  const [postingDate, setPostingDate] = useState(voucher?.postingDate ?? today())
  const [description, setDescription] = useState(src?.description ?? '')
  const [lines, setLines] = useState<LineDraft[]>(src
    ? src.lines.map(l => ({ accountId: l.accountId, side: l.side, amount: formatMoney(l.amount), partnerId: l.partnerId ?? '', description: l.description ?? '', cashFlowCode: l.cashFlowCode ?? '' }))
    : [emptyLine('D'), emptyLine('C')])
  const [dirty, markSaved] = useDraftGuard([type, voucherDate, postingDate, description, lines])
  const [savedNote, setSavedNote] = useState('')
  const undo = useRef<LineDraft[]>([])
  const { busy, error, setError, run } = useAction()
  const saving = useRef(false)   // khóa ngay khi bấm (không đợi vẽ lại): Ctrl+S liền hai lần chỉ gửi một lần
  const close = async () => { if (!busy && await confirmDiscard(dirty)) onDone() }

  const parsed = lines.map(l => parseMoney(l.amount))
  const totalD = useMemo(() => addMoney(lines.map((l, i) => (l.side === 'D' ? parsed[i] ?? '0' : '0'))), [lines, parsed])
  const totalC = useMemo(() => addMoney(lines.map((l, i) => (l.side === 'C' ? parsed[i] ?? '0' : '0'))), [lines, parsed])
  const diff = addMoney([totalD, '-' + totalC])

  const pasteColumns = useMemo<PasteColumn[]>(() => [
    { key: 'side', label: 'Nợ/Có', aliases: ['no co', 'ben'], kind: 'code', codes: [{ id: 'D', code: 'Nợ' }, { id: 'D', code: 'N' }, { id: 'D', code: 'D' }, { id: 'C', code: 'Có' }, { id: 'C', code: 'C' }] },
    { key: 'account', label: 'Tài khoản', aliases: ['tk', 'so hieu tk', 'ma tk'], kind: 'code', codes: accounts.map(a => ({ id: a.id, code: a.code, name: a.name, isActive: a.isActive && a.isPostable })) },
    { key: 'amount', label: 'Số tiền', aliases: ['thanh tien'], kind: 'money' },
    { key: 'partner', label: 'Mã đối tượng', aliases: ['doi tuong'], kind: 'code', optional: true, codes: partners },
    { key: 'note', label: 'Diễn giải', aliases: ['dien giai dong'], kind: 'text', optional: true }], [accounts, partners])
  const pastedLine = ({ cells: c }: PasteRow): LineDraft => ({ ...emptyLine(c.side.value as 'D' | 'C'), accountId: c.account.value, amount: c.amount.value, partnerId: c.partner.value, description: c.note.value })

  const update = (i: number, patch: Partial<LineDraft>) => setLines(ls => ls.map((l, j) => (j === i ? { ...l, ...patch } : l)))
  const isCash = (id: string) => { const a = accounts.find(x => x.id === id); return !!a && (a.cashKind !== 'None' || (a.reportTags ?? '').split(',').includes('TDT')) }

  const save = async (another = false) => {
    if (saving.current) return
    saving.current = true
    try { await send(another) } finally { saving.current = false }
  }
  const send = (another: boolean) => run(async () => {
    const bad = parsed.findIndex(p => p == null)
    if (bad >= 0) { setError(new Error(`Dòng ${bad + 1}: số tiền không hợp lệ.`)); return }
    const body = {
      voucherType: type, voucherDate, postingDate, description,
      lines: lines.map((l, i) => ({ accountId: l.accountId, side: l.side, amount: parsed[i], partnerId: l.partnerId || null, description: l.description || null,
        cashFlowCode: isCash(l.accountId) ? l.cashFlowCode || null : null })),
    }
    if (!await confirmNotDuplicate(body, voucher?.id)) return
    if (voucher) await put(`/vouchers/${voucher.id}?rowVersion=${voucher.rowVersion}`, body)
    else {
      const made = await post<Voucher>('/vouchers', body)
      if (another) {
        // Giữ loại và ngày cho chứng từ kế tiếp; phần nội dung bắt đầu lại từ trống.
        const ls = [emptyLine('D'), emptyLine('C')]
        setDescription(''); setLines(ls); markSaved([type, voucherDate, postingDate, '', ls]); setSavedNote(`Đã lưu ${made.number} (nháp). Nhập tiếp chứng từ mới.`)
        return
      }
    }
    onDone()
  })

  // Luôn đọc nội dung mới nhất của form, còn việc nghe phím chỉ gắn một lần khi mở và gỡ khi đóng.
  const onShortcut = useEffectEvent((e: KeyboardEvent) => {
    if (e.ctrlKey && e.key.toLowerCase() === 's') e.preventDefault()
    if (e.defaultPrevented && e.key === 'Escape' || document.querySelector('[role=dialog]')) return   // menu, bộ chọn hoặc hộp thoại đang nằm trên nhận phím trước
    if (e.ctrlKey && e.key.toLowerCase() === 's') void save()
    if (e.key === 'Insert') { e.preventDefault(); setLines(ls => [...ls, emptyLine(ls.at(-1)?.side === 'D' ? 'C' : 'D')]) }
    // Esc chỉ đóng form khi không đang ở ô nhập / danh sách thả xuống (Esc ở đó dùng để đóng danh sách, không để bỏ dữ liệu).
    if (e.key === 'Escape' && !(e.target instanceof HTMLElement && ['INPUT', 'SELECT', 'TEXTAREA'].includes(e.target.tagName))) void close()
  })
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => onShortcut(e)
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [])

  return (
    <>
      <div className="toolbar">
        <h2>{voucher ? `Sửa chứng từ ${voucher.number}` : template ? `Sao chép từ ${template.number}` : 'Chứng từ mới'}</h2>
        <span className="muted"><kbd>Ctrl+S</kbd> lưu · <kbd>Enter</kbd> ô kế tiếp · <kbd>Shift+Enter</kbd> ô trước · <kbd>Insert</kbd> thêm dòng · <kbd>Esc</kbd> đóng</span>
        <button onClick={close} disabled={busy}>Đóng</button>
        {!voucher && !template && <button onClick={() => save(true)} disabled={busy}>Lưu và thêm mới</button>}
        <button className="primary" onClick={() => save()} disabled={busy}>Lưu nháp</button>
      </div>
      <ErrorBox error={error} />
      {savedNote && !error && <div className="msg ok" role="status">{savedNote}</div>}
      <div className="panel" onKeyDown={enterMoves}>
        <div className="form-row">
          <label>Loại
            <select value={type} onChange={e => setType(e.target.value)} disabled={!!voucher}>
              {['GJ', 'ADJ', 'ALC', 'OPB', 'CLS', 'FXR'].map(t => <option key={t} value={t}>{t} – {TYPE_VI[t]}</option>)}
            </select>
          </label>
          <label>Ngày chứng từ<input type="date" value={voucherDate} onChange={e => setVoucherDate(e.target.value)} /></label>
          <label>Ngày hạch toán<input type="date" value={postingDate} onChange={e => setPostingDate(e.target.value)} /></label>
          <label style={{ flex: 1, minWidth: 240 }}>Diễn giải<input value={description} onChange={e => setDescription(e.target.value)} /></label>
        </div>
        <div className="scroll"><table className="grid">
          <thead><tr><th>#</th><th>Nợ/Có</th><th>Tài khoản</th><th>Đối tượng</th><th className="num">Số tiền</th><th>Diễn giải dòng</th>
            <th title="Mã số trên Báo cáo lưu chuyển tiền tệ (B03). Để trống: phần mềm tự xác định theo TK đối ứng">Mã LCTT</th><th /></tr></thead>
          <tbody>
            {lines.map((l, i) => (
              <tr key={i}>
                <td>{i + 1}</td>
                <td><select value={l.side} onChange={e => update(i, { side: e.target.value as 'D' | 'C' })} aria-label="Nợ/Có"><option value="D">Nợ</option><option value="C">Có</option></select></td>
                <td><AccountSelect accounts={accounts} value={l.accountId} onChange={id => update(i, { accountId: id })} ariaLabel="Tài khoản" /></td>
                <td><PartnerSelect partners={partners} value={l.partnerId} onChange={id => update(i, { partnerId: id })} /></td>
                <td><input className="num" value={l.amount} aria-label="Số tiền" aria-invalid={l.amount !== '' && parsed[i] == null}
                  onChange={e => update(i, { amount: e.target.value })}
                  onBlur={() => { const p = parseMoney(l.amount); if (p) update(i, { amount: formatMoney(p) }) }} /></td>
                <td><input value={l.description} onChange={e => update(i, { description: e.target.value })} aria-label="Diễn giải dòng" /></td>
                <td>{isCash(l.accountId) && <select value={l.cashFlowCode} onChange={e => update(i, { cashFlowCode: e.target.value })} aria-label="Mã luồng tiền">
                  <option value="">Tự động</option>{Object.entries(CASHFLOW_VI).map(([k, v]) => <option key={k} value={k}>{k} – {v}</option>)}</select>}</td>
                <td><button onClick={() => setLines(ls => ls.filter((_, j) => j !== i))} aria-label="Xóa dòng">✕</button></td>
              </tr>
            ))}
          </tbody>
          <tfoot>
            <tr><td colSpan={4}>Tổng Nợ / Tổng Có</td><td className="num">{formatMoney(totalD)} / {formatMoney(totalC)}</td>
              <td colSpan={3} style={{ color: diff === '0' ? 'var(--ok)' : 'var(--danger)' }}>{diff === '0' ? 'Cân bằng' : `Chênh lệch ${formatMoney(diff)}`}</td></tr>
          </tfoot>
        </table></div>
        <button style={{ marginTop: 8 }} onClick={() => setLines(ls => [...ls, emptyLine('D')])}>+ Thêm dòng</button>
        <PasteLines columns={pasteColumns} disabled={busy} onUndo={() => setLines(undo.current)} onAdd={rows => { undo.current = lines; setLines(ls => [...ls.filter(l => l.accountId || l.amount), ...rows.map(pastedLine)]) }} />
        {diff !== '0' && <button style={{ marginTop: 8, marginLeft: 8 }} onClick={() => {
          // Add a line on the lighter side for exactly the difference (decimal strings only).
          const side: 'D' | 'C' = diff.startsWith('-') ? 'D' : 'C'
          setLines(ls => [...ls, { ...emptyLine(side), amount: formatMoney(diff.replace('-', '')) }])
        }}>+ Dòng cân đối ({formatMoney(diff.replace('-', ''))})</button>}
      </div>
    </>
  )
}
