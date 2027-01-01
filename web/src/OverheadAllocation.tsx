import { ExportButton } from './common'
import { useCallback, useEffect, useState } from 'react'
import { get, post, type Period, type Voucher } from './api'
import { askConfirm } from './ask'
import { DoneMsg, ErrorBox } from './common'
import { voucherLink, type Info } from './done'
import { useFresh } from './fresh'
import { useAction } from './hooks'
import { formatMoney, formatMonth, parseMoney } from './money'
import { navStore } from './nav'
import { QtyInput } from './QtyInput'
import { BASIS_VI, sharesBody, type OverheadBasis } from './overhead'

interface Input { basis: OverheadBasis; accountIds: string[]; shares: { costObjectId: string; weight: string | null }[]; basisAccountIds: string[] | null; note: string | null }
interface Options { periodId: string; accounts: { id: string; code: string; name: string; balance: string; targetCode: string }[]; objects: { id: string; code: string; name: string; wipCode: string }[]; current: Input | null; voucherId: string | null; voucherNumber: string | null; voucherStatus: string | null }
interface Preview { basis: OverheadBasis; objects: { costObjectId: string; code: string; name: string; wipCode: string; weight: string; percent: string; amount: string }[]; accounts: { accountId: string; code: string; name: string; amount: string; parts: { costObjectId: string; amount: string }[] }[]; total: string; notes: string[]; fingerprint: string }

/** Phân bổ chi phí sản xuất chung của một kỳ cho nhiều đối tượng tính giá thành, rồi lập chứng từ chuyển chi phí sản xuất theo đúng bảng đã xem. */
export function OverheadAllocationPanel({ periods }: { periods: Period[] }) {
  const [periodId, setPeriodId] = useState(navStore.intent?.periodId ?? '')
  const { value: options, load: fetchOptions } = useFresh<Options>(periodId)
  const [f, setF] = useState<{ basis: OverheadBasis; accounts: string[]; objects: string[]; weights: Record<string, string>; basisAccounts: string[]; note: string }>({ basis: 'OutputQuantity', accounts: [], objects: [], weights: {}, basisAccounts: [], note: '' })
  const { value: preview, load: fetchPreview, clear } = useFresh<Preview>(periodId)
  const [info, setInfo] = useState<Info>(null)
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => {
    if (!periodId) return
    const o = await fetchOptions(() => get<Options>(`/closing/overhead?periodId=${periodId}`))
    const c = o?.current
    setF({ basis: c?.basis ?? 'OutputQuantity', accounts: c?.accountIds ?? [], objects: c?.shares.map(s => s.costObjectId) ?? [], weights: Object.fromEntries((c?.shares ?? []).filter(s => s.weight != null).map(s => [s.costObjectId, formatMoney(s.weight)])), basisAccounts: c?.basisAccountIds ?? [], note: c?.note ?? '' })
  }), [run, fetchOptions, periodId])
  useEffect(() => { load() }, [load])
  const change = (p: Partial<typeof f>) => { setF(x => ({ ...x, ...p })); clear() }
  const toggle = (list: string[], id: string) => list.includes(id) ? list.filter(x => x !== id) : [...list, id]
  const input = () => ({ basis: f.basis, accountIds: f.accounts, shares: sharesBody(f.basis, f.objects, f.weights, parseMoney), basisAccountIds: f.basisAccounts.length ? f.basisAccounts : null, note: f.note || null })
  const show = () => run(() => fetchPreview(() => post<Preview>('/closing/overhead/preview', { periodId, input: input() })))
  const save = () => run(async () => {
    const v = await post<Voucher>('/closing/overhead', { periodId, input: input(), fingerprint: preview?.fingerprint }).catch(e => { clear(); throw e })
    setInfo({ text: `Đã lập chứng từ chuyển chi phí sản xuất ${v.number} (Nháp). Duyệt và ghi sổ rồi tính giá thành từng đối tượng.`, links: [voucherLink(v.id, v.number)] }); await load()
  }, { exclusive: true })
  const fromBasis = f.basis === 'DirectMaterial' || f.basis === 'DirectLabour'
  const locked = !!options?.voucherId

  return <section className="panel" data-section="overhead" aria-label="Phân bổ chi phí sản xuất chung">
    <h3>Phân bổ chi phí sản xuất chung cho nhiều sản phẩm</h3>
    <p className="muted">Chia số dư các tài khoản chi phí sản xuất chung của kỳ cho từng đối tượng tính giá thành, thay cho cách chuyển hết về một tài khoản dở dang trong bộ quy tắc kết chuyển. Làm sau khi chạy khấu hao, trước khi tính giá thành.</p>
    <ErrorBox error={error} />{!error && <DoneMsg done={info} />}
    <div className="form-row"><label>Kỳ phân bổ<select aria-label="Kỳ phân bổ chi phí chung" value={periodId} onChange={e => { setInfo(null); setPeriodId(e.target.value) }}><option value="">— chọn —</option>{periods.filter(p => p.status === 'Open').map(p => <option key={p.id} value={p.id}>{formatMonth(p.startDate)}</option>)}</select></label>
      <label>Tiêu thức<select aria-label="Tiêu thức phân bổ" value={f.basis} disabled={locked} onChange={e => change({ basis: e.target.value as OverheadBasis })}>{Object.entries(BASIS_VI).map(([v, l]) => <option key={v} value={v}>{l}</option>)}</select></label>
      <label>Ghi chú<input value={f.note} disabled={locked} maxLength={500} onChange={e => setF({ ...f, note: e.target.value })} /></label></div>
    {options && locked && <p className="msg">Kỳ này đã có chứng từ chuyển chi phí sản xuất <button className="link" onClick={() => navStore.go?.('vouchers', undefined, { open: { type: 'voucher', id: options.voucherId! } })}>{options.voucherNumber}</button>. Muốn phân bổ lại thì hủy hoặc đảo chứng từ đó trước{options.voucherStatus === 'Posted' ? '; giá thành của kỳ còn hiệu lực thì phải hủy tính giá thành trước' : ''}.</p>}
    {options && !locked && options.accounts.length === 0 && <p className="msg">Chưa có bước chuyển chi phí sản xuất nào về tài khoản dở dang của đối tượng tính giá thành trong bộ quy tắc kết chuyển. <button onClick={() => navStore.go?.('setup', undefined, { setupTab: 'auto' })}>Mở Hạch toán tự động & Kết chuyển</button></p>}
    {options && !locked && options.accounts.length > 0 && <>
      <div style={{ display: 'flex', gap: 24, flexWrap: 'wrap' }}>
        <fieldset><legend>Tài khoản cần phân bổ</legend>{options.accounts.map(a => <label key={a.id} style={{ display: 'block' }}><input type="checkbox" checked={f.accounts.includes(a.id)} onChange={() => change({ accounts: toggle(f.accounts, a.id), basisAccounts: f.basisAccounts.filter(x => x !== a.id) })} /> {a.code} {a.name}: {formatMoney(a.balance)}</label>)}</fieldset>
        <fieldset><legend>Đối tượng nhận</legend>{options.objects.map(o => <div key={o.id} style={{ display: 'flex', gap: 8, alignItems: 'center' }}><label><input type="checkbox" checked={f.objects.includes(o.id)} onChange={() => change({ objects: toggle(f.objects, o.id) })} /> {o.code} – {o.name} ({o.wipCode})</label>
          {f.basis === 'Manual' && f.objects.includes(o.id) && <QtyInput className="num" size={8} aria-label={`Hệ số ${o.code}`} placeholder="hệ số, %, giờ" value={f.weights[o.id] ?? ''} onChange={e => change({ weights: { ...f.weights, [o.id]: e.target.value } })} />}</div>)}</fieldset>
        {fromBasis && <fieldset><legend>Tài khoản làm căn cứ (không chọn: lấy theo {f.basis === 'DirectMaterial' ? 'phiếu xuất vật tư' : 'bảng lương, báo công'} của từng đối tượng)</legend>{options.accounts.filter(a => !f.accounts.includes(a.id)).map(a => <label key={a.id} style={{ display: 'block' }}><input type="checkbox" checked={f.basisAccounts.includes(a.id)} onChange={() => change({ basisAccounts: toggle(f.basisAccounts, a.id) })} /> {a.code} {a.name}: {formatMoney(a.balance)} (chuyển về {a.targetCode})</label>)}</fieldset>}
      </div>
      <div className="toolbar"><button disabled={busy || f.accounts.length === 0 || f.objects.length === 0} onClick={show}>Xem trước phân bổ</button>
        <button className="primary" disabled={busy || !preview} onClick={save}>Lập chứng từ phân bổ</button>
        {options.current && <button disabled={busy} onClick={async () => { if (await askConfirm('Bỏ cách phân bổ của kỳ này?', 'Các tài khoản sẽ chuyển hết về một tài khoản dở dang theo bộ quy tắc kết chuyển.', 'Bỏ phân bổ')) run(async () => { await post('/closing/overhead/clear', { periodId }); setInfo('Đã bỏ cách phân bổ của kỳ.'); await load() }, { exclusive: true }) }}>Bỏ phân bổ</button>}</div></>}
    {preview && <div aria-label="Xem trước phân bổ chi phí chung">
      <ExportButton showCurrency fileName="Phan_bo_627" sheet="Chi phí chung" title="Phân bổ chi phí sản xuất chung"
        subtitle={periods.find(p => p.id === periodId)?.startDate + ' · ' + BASIS_VI[preview.basis] + ' · Xem trước'} warnings={preview.notes}
        columns={[{ header: 'Đối tượng' }, { header: 'TK dở dang' }, { header: 'Trọng số', numeric: true }, { header: 'Tỷ lệ %', numeric: true }, { header: 'Phân bổ', numeric: true }]}
        rows={preview.objects.map(x => [x.code + ' – ' + x.name, x.wipCode, x.weight, x.percent, x.amount])} totals={[['Cộng', '', null, null, preview.total]]}
        sections={[{ name: 'Chi tiết theo tài khoản', columns: [{ header: 'Tài khoản' }, { header: 'Đối tượng' }, { header: 'Số tiền', numeric: true }],
          rows: preview.accounts.flatMap(a => a.parts.map(p => [a.code, preview.objects.find(x => x.costObjectId === p.costObjectId)?.code, p.amount])) }]} />
      {preview.notes.map(n => <div key={n} className="msg">{n}</div>)}
      <div className="scroll"><table className="grid"><thead><tr><th>Tài khoản</th>{preview.objects.map(o => <th key={o.costObjectId} className="num">{o.code} ({o.wipCode})</th>)}<th className="num">Cộng</th></tr></thead>
        <tbody><tr><td>{BASIS_VI[preview.basis]}</td>{preview.objects.map(o => <td key={o.costObjectId} className="num">{formatMoney(o.weight)} · {formatMoney(o.percent)}%</td>)}<td /></tr>
          {preview.accounts.map(a => <tr key={a.accountId}><td>{a.code} {a.name}</td>{preview.objects.map(o => <td key={o.costObjectId} className="num">{formatMoney(a.parts.find(p => p.costObjectId === o.costObjectId)?.amount)}</td>)}<td className="num">{formatMoney(a.amount)}</td></tr>)}
          <tr><td><b>Cộng</b></td>{preview.objects.map(o => <td key={o.costObjectId} className="num"><b>{formatMoney(o.amount)}</b></td>)}<td className="num"><b>{formatMoney(preview.total)}</b></td></tr></tbody></table></div></div>}
  </section>
}
