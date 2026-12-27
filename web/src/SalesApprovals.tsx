import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { get, post } from './api'
import { askText } from './ask'
import { useSourceRef, wantsNew } from './opentarget'
import { ErrorBox, Modal, ModalClose, PartnerSelect, FlowStrip } from './common'
import { navStore } from './nav'
import { useAction, useCatalog } from './hooks'
import { addMoney, formatDate, formatMoney, optionalDays, parseMoney, today } from './money'
import { QtyInput } from './QtyInput'
import { MoneyInput } from './MoneyInput'
import { useOpenGuard } from './unsaved'
import { SmartFilter } from './SmartFilter'
import { useFilterState } from './filterstate'
import { matchesQuery } from './filter'
import { everyInvoice } from './everytrade'
import { BadDebts } from './BadDebts'

type AStatus = 'Requested' | 'Approved' | 'Rejected' | 'Cancelled'
const STATUS_VI: Record<AStatus, string> = { Requested: 'Chờ duyệt', Approved: 'Đã duyệt', Rejected: 'Từ chối', Cancelled: 'Đã hủy' }
interface ReqLine { originalLineNo: number; itemCode: string; itemName: string; invoicedQty: string; invoicedAmount: string; quantity: string | null; amount: string | null; used: string; note: string | null }
interface Req { id: string; number: string; invoiceId: string; invoiceNumber: string; partnerCode: string; partnerName: string; kind: 'Return' | 'Discount'; reason: string; status: AStatus; decisionNote: string | null; createdAt: string; totalAmount: string; totalQuantity: string; lines: ReqLine[] }
interface Inv { id: string; number: string; invoiceSeries: string; invoiceNo: string; kind: string; purpose: string; status: string; partnerId: string; lines: { lineNo: number; itemId: string; stockDocumentId: string | null; stockQuantity: string | null; functionalAmount: string }[] }
interface Item { id: string; code: string; name: string }
interface Cand { journalLineId: string; voucherNumber: string; postingDate: string; dueDate: string | null; open: string; overdueDays: number; description: string | null; currency: string | null; openForeign: string | null }
interface WoRow { id: string; number: string; partnerId: string; partnerCode: string; partnerName: string; reason: string; basis: string; status: AStatus; decisionNote: string | null; voucherNumber: string | null; voucherPending: boolean; done: boolean; total: string; provision: string; createdAt: string; items: { journalLineId: string; voucherNumber: string; postingDate: string; amount: string; provisionUsed: string; currency: string | null; foreignAmount: string | null }[] }

/** Phê duyệt trong chu trình doanh thu: yêu cầu trả hàng / giảm giá (duyệt trước khi nhận hàng, lập hóa đơn điều chỉnh) và xóa nợ phải thu khó đòi. */
export function SalesApprovalsView() {
  const [tab, setTab] = useState<'adj' | 'wo' | 'bad'>(() => (navStore.intent?.tab === 'bad' ? 'bad' : navStore.intent?.from?.type === 'receivable' || navStore.intent?.tab === 'wo' ? 'wo' : 'adj'))
  const [policy, setPolicy] = useState(false)
  const { busy, error, run } = useAction()
  const loadPolicy = useCallback(() => run(async () => setPolicy((await get<{ require: boolean }>('/sales-approvals/policy')).require)), [run])
  useEffect(() => { loadPolicy() }, [loadPolicy])
  return (
    <>
      <div className="toolbar"><h2>Phê duyệt bán hàng</h2>
        <button className={tab === 'adj' ? 'primary' : ''} onClick={() => setTab('adj')}>Trả hàng / giảm giá</button>
        <button className={tab === 'wo' ? 'primary' : ''} onClick={() => setTab('wo')}>Xóa nợ khó đòi</button>
        <button className={tab === 'bad' ? 'primary' : ''} onClick={() => setTab('bad')}>Nợ khó đòi đã xử lý</button></div>
      <ErrorBox error={error} />
      {tab === 'adj' && <>
        <label className="check panel" style={{ display: 'block' }}><input type="checkbox" checked={policy} disabled={busy} onChange={e => run(async () => { await post('/sales-approvals/policy', { require: e.target.checked }); await loadPolicy() })} />
          {' '}Bắt buộc duyệt trước khi nhận hàng bán trả lại và lập hóa đơn giảm giá bán (chỉ làm trong phạm vi số lượng / số tiền đã duyệt cho từng dòng hóa đơn)</label>
        <Adjustments policy={policy} />
      </>}
      {tab === 'wo' && <WriteOffs />}
      {tab === 'bad' && <BadDebts />}
    </>
  )
}

function Adjustments({ policy }: { policy: boolean }) {
  const [rows, setRows] = useState<Req[]>([])
  const [invs, setInvs] = useState<Inv[]>([])
  const [items, setItems] = useState<Item[]>([])
  const [f, pf, cf] = useFilterState('sales-adjust')
  const [form, setForm] = useState<{ invoiceId: string; kind: 'Return' | 'Discount'; reason: string; v: Record<number, string> } | null>(() => (wantsNew() && navStore.intent?.tab !== 'wo' ? { invoiceId: '', kind: 'Return', reason: '', v: {} } : null))
  const [info, setInfo] = useState('')
  const { busy, error, run, setError } = useAction()
  const dirty = useOpenGuard(form, form ? 'new' : null)
  const load = useCallback(() => run(async () => {
    setRows(await get<Req[]>('/sales-approvals/adjustments'))
    setInvs(await everyInvoice<Inv>({ kind: 'Sales', status: 'Posted', purpose: 'Normal' }))
    setItems(await get<Item[]>('/items'))
  }), [run])
  useEffect(() => { load() }, [load])
  const shown = useMemo(() => rows.filter(r => (!f.chip || r.status === f.chip) && matchesQuery(`${r.number} ${r.invoiceNumber} ${r.partnerCode} ${r.partnerName} ${r.reason}`, r.kind === 'Return' ? r.totalQuantity : r.totalAmount, f.q)), [rows, f])
  const act = (msg: string, fn: () => Promise<unknown>) => run(async () => { await fn(); setInfo(msg); await load() })
  const inv = form ? invs.find(i => i.id === form.invoiceId) : undefined
  const code = (id: string) => items.find(i => i.id === id)?.code ?? ''
  const save = () => run(async () => {
    if (!form || !inv) { setError(new Error('Chọn hóa đơn bán.')); return }
    const lines = Object.entries(form.v).filter(([, v]) => v.trim()).map(([n, v]) => ({ originalLineNo: Number(n), quantity: form.kind === 'Return' ? parseMoney(v) : null, amount: form.kind === 'Discount' ? parseMoney(v) : null }))
    if (lines.length === 0 || lines.some(l => (form.kind === 'Return' ? l.quantity : l.amount) == null)) { setError(new Error('Nhập số lượng / số tiền hợp lệ cho ít nhất một dòng.')); return }
    await post('/sales-approvals/adjustments', { invoiceId: inv.id, kind: form.kind, reason: form.reason, lines })
    setForm(null); setInfo('Đã lập yêu cầu, chờ người có thẩm quyền duyệt.'); await load()
  })
  return (
    <>
      <div className="toolbar">{!policy && <span className="muted">Chính sách duyệt đang tắt: yêu cầu chỉ để lưu vết, hệ thống chưa chặn trả hàng / giảm giá chưa duyệt.</span>}
        <button className="primary" onClick={() => setForm({ invoiceId: '', kind: 'Return', reason: '', v: {} })}>Lập yêu cầu</button></div>
      <FlowStrip steps={[
        { label: 'Yêu cầu trả hàng / giảm giá (lý do, dòng hóa đơn)', journal: false, count: `${rows.filter(r => r.status === 'Requested').length} chờ duyệt` },
        { label: 'Người có thẩm quyền duyệt', journal: false, count: `${rows.filter(r => r.status === 'Approved').length} đã duyệt` },
        { label: 'Nhận hàng trả lại (phiếu nhập) / hóa đơn giảm giá', journal: true, screen: 'trade', count: 'chỉ trong phạm vi đã duyệt' },
        { label: 'Hóa đơn điều chỉnh ghi sổ → giảm phải thu', journal: true, screen: 'arap', count: 'bù trừ công nợ' },
      ]} />
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok">{info}</div>}
      <SmartFilter label="Yêu cầu trả hàng / giảm giá" state={f} patch={pf} clear={cf} shown={shown.length} total={rows.length} placeholder="Tìm số, hóa đơn, khách hàng, lý do"
        chips={(['Requested', 'Approved', 'Rejected', 'Cancelled'] as AStatus[]).map(k => ({ key: k, label: STATUS_VI[k], count: rows.filter(r => r.status === k).length }))} />
      <div className="scroll"><table className="grid">
        <thead><tr><th>Số</th><th>Hóa đơn</th><th>Khách hàng</th><th>Loại</th><th>Nội dung</th><th>Lý do</th><th>Trạng thái</th><th /></tr></thead>
        <tbody>{shown.map(r => <tr key={r.id}><td>{r.number}<div className="muted">{formatDate(r.createdAt)}</div></td><td>{r.invoiceNumber}</td><td>{r.partnerCode} – {r.partnerName}</td><td>{r.kind === 'Return' ? 'Trả hàng' : 'Giảm giá'}</td>
          <td>{r.lines.map(l => <div key={l.originalLineNo}>Dòng {l.originalLineNo} {l.itemCode}: {r.kind === 'Return' ? `${formatMoney(l.quantity)}/${formatMoney(l.invoicedQty)} (đã dùng ${formatMoney(l.used)})` : `${formatMoney(l.amount)} (đã giảm ${formatMoney(l.used)})`}</div>)}</td>
          <td>{r.reason}{r.decisionNote ? <div className="muted">Duyệt: {r.decisionNote}</div> : null}</td><td>{STATUS_VI[r.status]}</td>
          <td style={{ whiteSpace: 'nowrap' }}>
            {r.status === 'Requested' && <><button className="primary" disabled={busy} onClick={() => act('Đã duyệt.', () => post(`/sales-approvals/adjustments/${r.id}/decide`, { approve: true }))}>Duyệt</button>
              <button disabled={busy} onClick={async () => { const n = await askText('Lý do từ chối:'); if (n?.trim()) act('Đã từ chối.', () => post(`/sales-approvals/adjustments/${r.id}/decide`, { approve: false, note: n.trim() })) }}>Từ chối</button></>}
            {['Requested', 'Approved'].includes(r.status) && <button disabled={busy} onClick={async () => { const n = await askText('Lý do hủy:'); if (n?.trim()) act('Đã hủy.', () => post(`/sales-approvals/adjustments/${r.id}/cancel`, { reason: n.trim() })) }}>Hủy</button>}
          </td></tr>)}
          {shown.length === 0 && <tr><td colSpan={8} className="muted">Chưa có yêu cầu.</td></tr>}</tbody>
      </table></div>
      {form && <Modal title="Yêu cầu trả hàng / giảm giá" onClose={() => setForm(null)} busy={busy} dirty={dirty}
        footer={<><ModalClose disabled={busy} /><button className="primary" disabled={busy} onClick={save}>Lập yêu cầu</button></>}>
        <div className="form-row">
          <label>Hóa đơn bán<select value={form.invoiceId} onChange={e => setForm({ ...form, invoiceId: e.target.value, v: {} })}><option value="">— chọn —</option>{invs.map(i => <option key={i.id} value={i.id}>{i.number} · {i.invoiceSeries}/{i.invoiceNo}</option>)}</select></label>
          <label>Loại<select value={form.kind} onChange={e => setForm({ ...form, kind: e.target.value as 'Return' | 'Discount', v: {} })}><option value="Return">Trả hàng</option><option value="Discount">Giảm giá</option></select></label>
        </div>
        {inv && <table className="grid"><thead><tr><th>Dòng</th><th>Vật tư</th><th className="num">Số lượng bán</th><th className="num">Giá trị (chưa thuế)</th><th className="num">{form.kind === 'Return' ? 'Số lượng trả' : 'Số tiền giảm'}</th></tr></thead>
          <tbody>{inv.lines.filter(l => form.kind === 'Discount' || l.stockDocumentId).map(l => <tr key={l.lineNo}><td>{l.lineNo}</td><td>{code(l.itemId)}</td><td className="num">{formatMoney(l.stockQuantity)}</td><td className="num">{formatMoney(l.functionalAmount)}</td>
            <td className="num">{form.kind === 'Return'
              ? <QtyInput className="num" size={12} aria-label={`Dòng ${l.lineNo}`} value={form.v[l.lineNo] ?? ''} onChange={e => setForm({ ...form, v: { ...form.v, [l.lineNo]: e.target.value } })} />
              : <MoneyInput size={12} aria-label={`Dòng ${l.lineNo}`} value={form.v[l.lineNo] ?? ''} onChange={e => setForm({ ...form, v: { ...form.v, [l.lineNo]: e.target.value } })} />}</td></tr>)}</tbody></table>}
        <label style={{ display: 'block' }}>Lý do<input style={{ width: '100%' }} value={form.reason} placeholder="Ví dụ: độ khô không đạt hợp đồng, biên bản giám định số …" onChange={e => setForm({ ...form, reason: e.target.value })} /></label>
      </Modal>}
    </>
  )
}

const optionalYears = (text: string) => { const n = optionalDays(text, 'Số năm theo dõi'); if (n === 0) throw new Error('Số năm theo dõi phải từ 1 trở lên, hoặc để trống nếu không thời hạn.'); return n }

function WriteOffs() {
  const { partners } = useCatalog()
  const [rows, setRows] = useState<WoRow[]>([])
  const [f, pf, cf] = useFilterState('writeoffs')
  const [form, setForm] = useState<{ partnerId: string; reason: string; basis: string; years: string; cands: Cand[]; amt: Record<string, string>; prov: Record<string, string> } | null>(() => (wantsNew() && navStore.intent?.tab === 'wo' ? { partnerId: '', reason: '', basis: '', years: '', cands: [], amt: {}, prov: {} } : null))
  const [vdlg, setVdlg] = useState<{ row: WoRow; date: string } | null>(null)
  const [info, setInfo] = useState('')
  const { busy, error, run, setError } = useAction()
  const dirty = useOpenGuard(form && [form.partnerId, form.amt, form.prov, form.reason, form.basis, form.years], form ? 'new' : null)
  const load = useCallback(() => run(async () => setRows(await get<WoRow[]>('/sales-approvals/write-offs'))), [run])
  useEffect(() => { load() }, [load])
  const shown = rows.filter(r => (!f.chip || (f.chip === 'done' ? r.done : r.status === f.chip)) && matchesQuery(`${r.number} ${r.partnerCode} ${r.partnerName} ${r.reason} ${r.basis}`, r.total, f.q))
  const act = (msg: string, fn: () => Promise<unknown>) => run(async () => { await fn(); setInfo(msg); await load() })
  // Đổi khách thì bỏ ngay danh sách của khách cũ; phản hồi về muộn của khách cũ không được ghép vào khách mới.
  const pick = useCallback((partnerId: string, lineIds: string[] = []) => {
    setForm(s => s && { ...s, partnerId, cands: [], amt: {}, prov: {} })
    if (!partnerId) return
    void run(async () => {
      const cands = await get<Cand[]>(`/sales-approvals/write-offs/candidates?partnerId=${partnerId}&asOf=${today()}`)
      setForm(s => (s && s.partnerId === partnerId ? { ...s, cands, amt: Object.fromEntries(cands.filter(c => lineIds.includes(c.journalLineId)).map(c => [c.journalLineId, formatMoney(c.openForeign ?? c.open)])) } : s))
      const gone = lineIds.filter(id => !cands.some(c => c.journalLineId === id)).length
      if (gone > 0) throw new Error(`${gone} khoản vừa chọn không còn xóa nợ được (đã thu hết, hoặc đang có phiếu xóa nợ khác).`)
    })
  }, [run])
  const source = useSourceRef('receivable'), sourceApplied = useRef(false)
  useEffect(() => {
    if (!source || sourceApplied.current) return
    sourceApplied.current = true
    setForm({ partnerId: source.partnerId, reason: '', basis: '', years: '', cands: [], amt: {}, prov: {} })
    pick(source.partnerId, source.lineIds)
  }, [source, pick])
  const save = () => run(async () => {
    if (!form) return
    const items = form.cands.filter(c => form.amt[c.journalLineId]?.trim()).map(c => ({ journalLineId: c.journalLineId, amount: c.currency ? '0' : parseMoney(form.amt[c.journalLineId]), foreignAmount: c.currency ? parseMoney(form.amt[c.journalLineId]) : null, provisionUsed: form.prov[c.journalLineId]?.trim() ? parseMoney(form.prov[c.journalLineId]) : '0' }))
    if (items.length === 0 || items.some((i, n) => !i.amount || !i.provisionUsed || (form.cands.filter(c => form.amt[c.journalLineId]?.trim())[n].currency && !i.foreignAmount))) { setError(new Error('Chọn khoản nợ và nhập số tiền hợp lệ.')); return }
    await post('/sales-approvals/write-offs', { partnerId: form.partnerId, reason: form.reason, basis: form.basis, items, trackingYears: optionalYears(form.years) })
    setForm(null); setInfo('Đã lập phiếu xóa nợ, chờ người có thẩm quyền duyệt.'); await load()
  })
  return (
    <>
      <div className="toolbar"><button className="primary" onClick={() => setForm({ partnerId: '', reason: '', basis: '', years: '', cands: [], amt: {}, prov: {} })}>Lập phiếu xóa nợ</button></div>
      <FlowStrip steps={[
        { label: 'Phiếu xóa nợ (khoản mở, lý do, căn cứ)', journal: false, count: `${rows.filter(r => r.status === 'Requested').length} chờ duyệt` },
        { label: 'Người có thẩm quyền duyệt', journal: false, count: `${rows.filter(r => r.status === 'Approved' && !r.voucherNumber).length} chờ lập chứng từ` },
        { label: 'Chứng từ xóa nợ (Có phải thu; Nợ dự phòng / chi phí)', journal: true, screen: 'vouchers', count: `${rows.filter(r => r.voucherPending).length} chờ ghi sổ` },
        { label: 'Đã ghi sổ', journal: true, count: `${rows.filter(r => r.done).length} phiếu` },
      ]} />
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok">{info}</div>}
      <SmartFilter label="Xóa nợ" state={f} patch={pf} clear={cf} shown={shown.length} total={rows.length} placeholder="Tìm số, khách hàng, lý do, căn cứ, số tiền"
        chips={[{ key: 'Requested', label: 'Chờ duyệt', count: rows.filter(r => r.status === 'Requested').length }, { key: 'Approved', label: 'Đã duyệt', count: rows.filter(r => r.status === 'Approved').length }, { key: 'done', label: 'Đã ghi sổ', count: rows.filter(r => r.done).length }]} />
      <div className="scroll"><table className="grid">
        <thead><tr><th>Số</th><th>Khách hàng</th><th>Lý do / căn cứ</th><th className="num">Số xóa</th><th className="num">Dùng dự phòng</th><th>Trạng thái</th><th /></tr></thead>
        <tbody>{shown.map(r => <tr key={r.id}><td>{r.number}<div className="muted">{formatDate(r.createdAt)}</div></td><td>{r.partnerCode} – {r.partnerName}</td><td>{r.reason}<div className="muted">{r.basis}</div>{r.decisionNote ? <div className="muted">Duyệt: {r.decisionNote}</div> : null}</td>
          <td className="num">{formatMoney(r.total)}{r.items.filter(i => i.currency).map(i => <div key={i.journalLineId} className="muted">{formatMoney(i.foreignAmount)} {i.currency}</div>)}</td><td className="num">{r.provision === '0' ? '' : formatMoney(r.provision)}</td>
          <td>{r.done ? 'Đã ghi sổ' : r.voucherNumber ? `Đã lập chứng từ ${r.voucherNumber}${r.voucherPending ? ' (chờ ghi sổ)' : ''}` : STATUS_VI[r.status]}</td>
          <td style={{ whiteSpace: 'nowrap' }}>
            {r.status === 'Requested' && <><button className="primary" disabled={busy} title="Cần quyền người có thẩm quyền (credit.override)" onClick={() => act('Đã duyệt xóa nợ.', () => post(`/sales-approvals/write-offs/${r.id}/decide`, { approve: true }))}>Duyệt</button>
              <button disabled={busy} onClick={async () => { const n = await askText('Lý do từ chối:'); if (n?.trim()) act('Đã từ chối.', () => post(`/sales-approvals/write-offs/${r.id}/decide`, { approve: false, note: n.trim() })) }}>Từ chối</button></>}
            {r.status === 'Approved' && !r.voucherNumber && <button className="primary" disabled={busy} onClick={() => setVdlg({ row: r, date: today() })}>Lập chứng từ</button>}
            {['Requested', 'Approved'].includes(r.status) && !r.voucherNumber && <button disabled={busy} onClick={async () => { const n = await askText('Lý do hủy:'); if (n?.trim()) act('Đã hủy.', () => post(`/sales-approvals/write-offs/${r.id}/cancel`, { reason: n.trim() })) }}>Hủy</button>}
          </td></tr>)}
          {shown.length === 0 && <tr><td colSpan={7} className="muted">Chưa có phiếu xóa nợ.</td></tr>}</tbody>
      </table></div>

      {form && <Modal title="Phiếu xóa nợ phải thu khó đòi" onClose={() => setForm(null)} busy={busy} dirty={dirty}
        footer={<><ModalClose disabled={busy} /><button className="primary" disabled={busy} onClick={save}>Lập phiếu</button></>}>
        <label>Khách hàng<PartnerSelect partners={partners.filter(p => p.isCustomer)} value={form.partnerId} onChange={id => pick(id)} /></label>
        {form.partnerId && <div className="scroll"><table className="grid">
          <thead><tr><th>Chứng từ</th><th>Ngày</th><th>Hạn</th><th className="num">Còn nợ</th><th className="num">Xóa</th><th className="num">Trong đó dự phòng</th></tr></thead>
          <tbody>{form.cands.map(c => <tr key={c.journalLineId}><td>{c.voucherNumber}</td><td>{formatDate(c.postingDate)}</td><td>{formatDate(c.dueDate)}{c.overdueDays > 0 ? ` · quá ${c.overdueDays} ngày` : ''}</td><td className="num">{c.currency ? `${formatMoney(c.openForeign)} ${c.currency}` : formatMoney(c.open)}{c.currency && <div className="muted">ghi sổ {formatMoney(c.open)}</div>}</td>
            <td className="num"><MoneyInput size={12} aria-label={`Xóa ${c.voucherNumber}`} value={form.amt[c.journalLineId] ?? ''} onChange={e => setForm({ ...form, amt: { ...form.amt, [c.journalLineId]: e.target.value } })} /></td>
            <td className="num"><MoneyInput size={12} aria-label={`Dự phòng ${c.voucherNumber}`} value={form.prov[c.journalLineId] ?? ''} onChange={e => setForm({ ...form, prov: { ...form.prov, [c.journalLineId]: e.target.value } })} /></td></tr>)}
            {form.cands.length === 0 && <tr><td colSpan={6} className="muted">Khách hàng không có khoản phải thu đang mở.</td></tr>}</tbody>
          {form.cands.every(c => !c.currency) && <tfoot><tr><td colSpan={4}><b>Tổng xóa</b></td><td className="num"><b>{formatMoney(addMoney(form.cands.map(c => parseMoney(form.amt[c.journalLineId] ?? '') ?? '0')))}</b></td><td className="num"><b>{formatMoney(addMoney(form.cands.map(c => parseMoney(form.prov[c.journalLineId] ?? '') ?? '0')))}</b></td></tr></tfoot>}</table></div>}
        {form.cands.some(c => c.currency) && <p className="muted">Khoản ngoại tệ nhập số nguyên tệ cần xóa; phần mềm tính số VND theo giá trị ghi sổ của khoản nợ. Cột dự phòng nhập bằng VND.</p>}
        <label style={{ display: 'block' }}>Lý do xóa nợ<input style={{ width: '100%' }} value={form.reason} placeholder="Khách giải thể / phá sản / mất tích, hết thời hiệu…" onChange={e => setForm({ ...form, reason: e.target.value })} /></label>
        <label style={{ display: 'block' }}>Căn cứ (số quyết định, biên bản, hồ sơ đòi nợ)<input style={{ width: '100%' }} value={form.basis} onChange={e => setForm({ ...form, basis: e.target.value })} /></label>
        <label>Theo dõi sau khi xóa (năm)<input inputMode="numeric" size={6} value={form.years} placeholder="không thời hạn" onChange={e => setForm({ ...form, years: e.target.value })} /></label>
        <p className="muted">Phần "dự phòng" là số đã trích dự phòng phải thu khó đòi, dùng bù khi xóa (Nợ vai trò BAD_DEBT_PROVISION); phần còn lại ghi chi phí (BAD_DEBT_EXPENSE). Khoản đã xóa vẫn được theo dõi ở tab Nợ khó đòi đã xử lý để ghi nhận khi thu lại được.</p>
      </Modal>}
      {vdlg && <Modal title={`Chứng từ xóa nợ ${vdlg.row.number}`} onClose={() => setVdlg(null)} busy={busy}
        footer={<><ModalClose disabled={busy} /><button className="primary" disabled={busy} onClick={() => run(async () => {
          const v = await post<{ number: string }>(`/sales-approvals/write-offs/${vdlg.row.id}/voucher`, { date: vdlg.date }); setVdlg(null); setInfo(`Đã lập chứng từ ${v.number} (nháp) — duyệt và ghi sổ ở màn Chứng từ.`); await load()
        })}>Lập chứng từ</button></>}>
        <label>Ngày hạch toán<input type="date" value={vdlg.date} onChange={e => setVdlg({ ...vdlg, date: e.target.value })} /></label>
      </Modal>}
    </>
  )
}
