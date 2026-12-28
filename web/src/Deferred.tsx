import { useCallback, useEffect, useRef, useState } from 'react'
import { get, post, type Period } from './api'
import { askText } from './ask'
import { AccountSelect, DoneMsg, ErrorBox, ExportButton } from './common'
import { CostCenterSelect } from './CostCenterSelect'
import { useCostCenters } from './costcenters'
import { type Info, doneOf, voucherLink, type DoneOf } from './done'
import { useFresh } from './fresh'
import { useAction, useCatalog } from './hooks'
import { addMoney, formatDate, formatMoney, formatMonth } from './money'
import { MoneyInput } from './MoneyInput'
import { navStore } from './nav'
import { DEFERRED_DIRECTION, DEFERRED_METHOD, deferredBody, type DeferredDirection, type DeferredDraft, type DeferredPreview, type DeferredRun, type DeferredSchedule, type DeferredSource } from './taxbudget'

const blank = (direction: DeferredDirection = 'Expense'): DeferredDraft => ({ direction, sourceAccountId: '', journalLineId: '', totalAmount: '', startDate: '', months: '', endDate: '', method: 'Monthly', targetAccountId: '', costCenterId: '', description: '', contractRef: '' })

/**
 * Lịch phân bổ nhiều kỳ: doanh thu nhận trước phân bổ dần vào doanh thu, chi phí trả trước dịch vụ (bảo hiểm, thuê phần mềm, cấp quyền khai thác nước) phân bổ dần vào chi phí.
 * Chạy theo kỳ như khấu hao: mỗi kỳ một bút toán hệ thống, hủy từ kỳ gần nhất trở về trước.
 */
export function DeferredView() {
  const { postable } = useCatalog()
  const centers = useCostCenters()
  const [intent] = useState(() => navStore.intent)   // từ bảng kiểm đóng kỳ: đúng kỳ
  const [list, setList] = useState<DeferredSchedule[]>([])
  const [runs, setRuns] = useState<DeferredRun[]>([])
  const [periods, setPeriods] = useState<Period[]>([])
  const [periodId, setPeriodId] = useState(intent?.periodId ?? '')
  const [draft, setDraft] = useState<DeferredDraft | null>(null)
  const [sources, setSources] = useState<DeferredSource[] | null>(null)
  const [problems, setProblems] = useState<string[]>([])
  const [open, setOpen] = useState<string | null>(null)
  const [info, setInfo] = useState<Info>(null)
  const { busy, error, run } = useAction()
  const notice = useRef<HTMLDivElement>(null)
  useEffect(() => { if (error || info) notice.current?.scrollIntoView({ block: 'nearest' }) }, [error, info])
  const load = useCallback(() => run(async () => {
    setList(await get<DeferredSchedule[]>('/deferred/schedules'))
    setRuns(await get<DeferredRun[]>('/deferred/runs'))
    setPeriods(await get<Period[]>('/periods'))
  }), [run])
  useEffect(() => { load() }, [load])
  const lastActive = runs.find(r => r.status === 'Active')
  const nextPeriod = periods.filter(p => p.status === 'Open' && (!lastActive || p.startDate > lastActive.periodEnd)).sort((a, b) => (a.startDate < b.startDate ? -1 : 1))[0]
  const runPeriod = periodId || nextPeriod?.id || ''
  const { value: preview, load: fetchPreview, clear: clearPreview } = useFresh<DeferredPreview>(runPeriod)
  const act = (fn: () => Promise<unknown>, msg: DoneOf) => run(async () => { const r = await fn(); setInfo(doneOf(msg, r)); clearPreview(); await load() }, { exclusive: true })
  const pickSourceAccount = (accountId: string, direction: DeferredDirection) => {
    setDraft(d => d && { ...d, sourceAccountId: accountId, journalLineId: '', totalAmount: '' }); setSources(null)
    if (accountId) void run(async () => setSources(await get<DeferredSource[]>(`/deferred/sources?${new URLSearchParams({ direction, accountId })}`)))
  }
  const create = () => {
    if (!draft) return
    const { body, errors } = deferredBody(draft)
    setProblems(errors)
    if (body) void act(async () => { const r = await post<{ number: string }>('/deferred/schedules', body); setDraft(null); setSources(null); return r }, (r: { number: string }) => `Đã lập khoản phân bổ ${r.number}.`)
  }
  const set = (p: Partial<DeferredDraft>) => setDraft(d => d && { ...d, ...p })
  const active = list.filter(s => s.status === 'Active')
  return <>
    <div className="toolbar"><h2>Lịch phân bổ</h2><button onClick={() => load()}>Tải lại</button></div>
    <div ref={notice}><ErrorBox error={error} />{!error && <DoneMsg done={info} />}</div>

    <section className="panel" data-section="deferred-run">
      <h3>Chạy phân bổ theo kỳ</h3>
      <p className="muted">Một lần chạy tính cho mọi khoản đang hiệu lực đến hạn trong kỳ, ghi chung một bút toán hệ thống: doanh thu nhận trước ghi Nợ tài khoản chờ phân bổ / Có doanh thu; chi phí trả trước ghi Nợ chi phí / Có tài khoản chờ phân bổ. Chạy lần lượt từng kỳ; hủy từ kỳ gần nhất trở về trước.</p>
      <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
        <select value={runPeriod} onChange={e => { setPeriodId(e.target.value); clearPreview() }} aria-label="Kỳ phân bổ">
          <option value="">— chọn kỳ —</option>
          {periods.filter(p => p.status === 'Open').map(p => <option key={p.id} value={p.id}>{formatMonth(p.startDate)}</option>)}
        </select>
        <button className={preview ? '' : 'primary'} disabled={busy || !runPeriod} onClick={() => run(() => fetchPreview(() => get<DeferredPreview>(`/deferred/preview?periodId=${runPeriod}`)))}>Xem trước</button>
        {preview && <button className="primary" disabled={busy || preview.problems.length > 0} onClick={() => act(async () => {
          const r = await post<{ voucherId: string | null }>('/deferred/runs', { periodId: runPeriod, fingerprint: preview.fingerprint })
          setPeriodId('')
          return r
        }, (r: { voucherId: string | null }) => r.voucherId ? { text: 'Đã chạy phân bổ và ghi sổ bút toán.', links: [voucherLink(r.voucherId, 'bút toán phân bổ')] } : 'Đã chạy phân bổ: kỳ này không phát sinh nên không có bút toán.')}>Ghi sổ phân bổ</button>}
      </div>
      {preview && <>
        {preview.problems.length > 0 && <div className="msg error" role="alert">{preview.problems.map((p, i) => <div key={i}>{p}</div>)}</div>}
        <div className="scroll"><table className="grid" aria-label="Xem trước phân bổ"><thead><tr><th>Số</th><th>Nội dung</th><th>Chiều</th><th className="num">Tổng</th><th className="num">Lũy kế phải đạt</th><th className="num">Đã phân bổ</th><th className="num">Kỳ này</th><th className="num">Còn lại</th></tr></thead>
          <tbody>{preview.rows.map(r => <tr key={r.scheduleId}><td>{r.number}</td><td style={{ whiteSpace: 'normal' }}>{r.description}{r.reason && <div className="muted">{r.reason}</div>}</td><td>{r.direction === 'Revenue' ? 'Doanh thu' : 'Chi phí'}</td>
            <td className="num">{formatMoney(r.totalAmount)}</td><td className="num">{formatMoney(r.target)}</td><td className="num">{formatMoney(r.booked)}</td><td className="num"><b>{formatMoney(r.amount)}</b></td><td className="num">{formatMoney(r.remainingAfter)}</td></tr>)}
            {preview.rows.length === 0 && <tr><td colSpan={8} className="muted">Kỳ này không có khoản nào đến hạn.</td></tr>}</tbody></table></div>
        <p className="muted">Kỳ {formatDate(preview.periodStart)} đến {formatDate(preview.periodEnd)}: doanh thu {formatMoney(preview.revenue)}, chi phí {formatMoney(preview.expense)}.</p>
      </>}
      <table className="grid"><thead><tr><th>Kỳ</th><th>Trạng thái</th><th className="num">Số tiền</th><th>Bút toán</th><th>Thao tác</th></tr></thead>
        <tbody>{runs.map(r => <tr key={r.id}><td>{formatMonth(r.periodStart)}</td><td>{r.status === 'Active' ? 'Hiệu lực' : `Đã hủy${r.reverseReason ? `: ${r.reverseReason}` : ''}`}</td><td className="num">{formatMoney(r.total)}</td>
          <td>{r.voucherId ? <button className="link" onClick={() => navStore.go?.('vouchers', undefined, { open: { type: 'voucher', id: r.voucherId! } })}>{r.voucherNumber}</button> : <span className="muted">không phát sinh</span>}</td>
          <td>{r.canReverse && <button disabled={busy} onClick={async () => {
            const reason = await askText('Lý do hủy lần chạy phân bổ:')
            if (reason) act(() => post(`/deferred/runs/${r.id}/reverse`, { reason }), 'Đã hủy lần chạy phân bổ.')
          }}>Hủy</button>}</td></tr>)}
          {runs.length === 0 && <tr><td colSpan={5} className="muted">Chưa chạy phân bổ kỳ nào.</td></tr>}</tbody></table>
    </section>

    <section className="panel" data-section="deferred-list">
      <div className="toolbar"><h3>Các khoản phân bổ</h3>
        {!draft && <><button className="primary" disabled={busy} onClick={() => { setProblems([]); setDraft(blank('Expense')) }}>Lập khoản chi phí trả trước</button>
          <button disabled={busy} onClick={() => { setProblems([]); setDraft(blank('Revenue')) }}>Lập khoản doanh thu nhận trước</button></>}
        <ExportButton fileName="Lich_phan_bo" sheet="Lịch phân bổ" title="Các khoản phân bổ nhiều kỳ" disabled={list.length === 0}
          columns={[{ header: 'Số' }, { header: 'Chiều', width: 30 }, { header: 'Nội dung', width: 40 }, { header: 'Chứng từ gốc' }, { header: 'Từ ngày' }, { header: 'Đến ngày' }, { header: 'TK chờ phân bổ' }, { header: 'TK nhận' }, { header: 'Bộ phận' }, { header: 'Tổng', numeric: true }, { header: 'Đã phân bổ', numeric: true }, { header: 'Còn lại', numeric: true }, { header: 'Trạng thái' }]}
          rows={list.map(s => [s.number, DEFERRED_DIRECTION[s.direction], s.description, s.sourceVoucher, s.startDate, s.endDate, s.deferredAccount, s.targetAccount, s.costCenter ?? '', s.totalAmount, s.booked, s.remaining, s.status === 'Active' ? 'Hiệu lực' : 'Đã hủy'])} />
      </div>
      {draft && <div className="panel" aria-label="Lập khoản phân bổ">
        <strong>{DEFERRED_DIRECTION[draft.direction]}</strong>
        <p className="muted">Chọn tài khoản chờ phân bổ (ví dụ tài khoản doanh thu chưa thực hiện hoặc chi phí trả trước theo hệ thống tài khoản của công ty), rồi chọn dòng chứng từ gốc đã ghi sổ trên tài khoản đó. Số còn có thể phân bổ của dòng gốc trừ các khoản đã lập trước.</p>
        {problems.length > 0 && <div className="msg error" role="alert">{problems.map((p, i) => <div key={i}>{p}</div>)}</div>}
        <div className="form-grid">
          <label>Tài khoản chờ phân bổ<AccountSelect accounts={postable} value={draft.sourceAccountId} onChange={v => pickSourceAccount(v, draft.direction)} ariaLabel="Tài khoản chờ phân bổ" /></label>
          <label>Dòng chứng từ gốc<select aria-label="Dòng chứng từ gốc" value={draft.journalLineId} disabled={!sources} onChange={e => { const s = sources?.find(x => x.journalLineId === e.target.value); set({ journalLineId: e.target.value, totalAmount: s ? formatMoney(s.available) : '', description: draft.description || s?.description || '' }) }}>
            <option value="">{sources && sources.length === 0 ? '— tài khoản này chưa có dòng nào còn phân bổ được —' : '— chọn —'}</option>
            {(sources ?? []).map(s => <option key={s.journalLineId} value={s.journalLineId}>{s.voucherNumber} ngày {formatDate(s.postingDate)}{s.partner ? `, ${s.partner}` : ''}: còn {formatMoney(s.available)} / {formatMoney(s.amount)}</option>)}</select></label>
          <label>Tổng số tiền phân bổ<MoneyInput value={draft.totalAmount} onChange={e => set({ totalAmount: e.target.value })} /></label>
          <label>Ngày bắt đầu<input type="date" value={draft.startDate} onChange={e => set({ startDate: e.target.value })} /></label>
          <label>Số kỳ (tháng)<input className="num" inputMode="numeric" value={draft.months} onChange={e => set({ months: e.target.value })} placeholder="hoặc ngày kết thúc" /></label>
          <label>Ngày kết thúc<input type="date" value={draft.endDate} onChange={e => set({ endDate: e.target.value })} /></label>
          <label>Cách phân bổ<select value={draft.method} onChange={e => set({ method: e.target.value as DeferredDraft['method'] })}>{Object.entries(DEFERRED_METHOD).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select></label>
          <label>{draft.direction === 'Revenue' ? 'Tài khoản doanh thu nhận' : 'Tài khoản chi phí nhận'}<AccountSelect accounts={postable} value={draft.targetAccountId} onChange={v => set({ targetAccountId: v })} filter={a => a.cashKind === 'None' && a.openItemNature === 'None' && !a.requiresPartner && a.id !== draft.sourceAccountId} ariaLabel="Tài khoản nhận" /></label>
          <label>Bộ phận<CostCenterSelect centers={centers} value={draft.costCenterId} onChange={v => set({ costCenterId: v })} /></label>
          <label>Nội dung<input value={draft.description} maxLength={500} onChange={e => set({ description: e.target.value })} /></label>
          <label>Số hợp đồng<input value={draft.contractRef} maxLength={100} onChange={e => set({ contractRef: e.target.value })} /></label>
        </div>
        <div className="toolbar"><button className="primary" disabled={busy} onClick={create}>Lập khoản phân bổ</button><button disabled={busy} onClick={() => { setDraft(null); setSources(null) }}>Thôi</button></div>
      </div>}
      <div className="scroll"><table className="grid" aria-label="Danh sách khoản phân bổ"><thead><tr><th>Số</th><th>Nội dung</th><th>Thời gian</th><th>Tài khoản</th><th className="num">Tổng</th><th className="num">Đã phân bổ</th><th className="num">Còn lại</th><th>Trạng thái</th><th /></tr></thead>
        <tbody>{list.map(s => <tr key={s.id} className={s.status === 'Cancelled' ? 'muted' : ''}><td>{s.number}</td>
          <td style={{ whiteSpace: 'normal' }}>{s.description}<div className="muted">{DEFERRED_DIRECTION[s.direction]}{s.contractRef ? `, hợp đồng ${s.contractRef}` : ''}, gốc {s.sourceVoucher}{s.costCenter ? `, bộ phận ${s.costCenter}` : ''}</div>
            {open === s.id && <ul>{s.entries.map((e, i) => <li key={i}>{formatMonth(e.periodEnd)}: {formatMoney(e.amount)} {e.voucherNumber && `(${e.voucherNumber})`}{e.voided && ' — đã hủy'}</li>)}{s.entries.length === 0 && <li className="muted">Chưa phân bổ kỳ nào.</li>}</ul>}</td>
          <td>{formatDate(s.startDate)} → {formatDate(s.endDate)}<div className="muted">{DEFERRED_METHOD[s.method]}</div></td><td>{s.deferredAccount} → {s.targetAccount}</td>
          <td className="num">{formatMoney(s.totalAmount)}</td><td className="num">{formatMoney(s.booked)}</td><td className="num">{formatMoney(s.remaining)}</td>
          <td>{s.status === 'Active' ? 'Hiệu lực' : 'Đã hủy'}{s.cancelReason && <div className="muted">{s.cancelReason}</div>}</td>
          <td><span style={{ display: 'flex', gap: 4 }}><button onClick={() => setOpen(open === s.id ? null : s.id)}>{open === s.id ? 'Ẩn lịch' : 'Lịch'}</button>
            {s.status === 'Active' && <button disabled={busy} onClick={async () => { const reason = await askText(`Lý do hủy khoản phân bổ ${s.number}`, '', { note: 'Các kỳ đã phân bổ giữ nguyên; kỳ sau không phân bổ tiếp.' }); if (reason) act(() => post(`/deferred/schedules/${s.id}/cancel`, { rowVersion: s.rowVersion, reason }), `Đã hủy khoản ${s.number}.`) }}>Hủy…</button>}</span></td></tr>)}
          {list.length === 0 && <tr><td colSpan={9} className="muted">Chưa có khoản phân bổ nào.</td></tr>}</tbody></table></div>
      {active.length > 0 && <p className="muted">{active.length} khoản đang hiệu lực, còn phải phân bổ {formatMoney(addMoney(active.map(s => s.remaining)))}.</p>}
    </section>
  </>
}
