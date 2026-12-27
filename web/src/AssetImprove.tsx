import { useEffect, useState } from 'react'
import { get, post } from './api'
import { askText } from './ask'
import { ErrorBox, Modal, ModalClose } from './common'
import { pickedFrom } from './costcandidates'
import { useAction } from './hooks'
import { formatDate, formatMoney, optionalDays, parseMoney, today } from './money'
import { PickLines, type PickLine } from './PickLines'
import { QtyInput } from './QtyInput'

interface Asset { id: string; code: string; name: string; assetAccountId: string; method: string; unitName: string | null }
interface Repair { id: string; number: string; description: string; status: string }
interface Preview { amount: string; oldCost: string; newCost: string; accumulated: string; scheduleStart: string | null; remainingMonths: number | null; remainingUnits: string | null; scheduleEnd: string | null; problems: string[]; notes: string[]; fingerprint: string }
interface Improvement { id: string; date: string; description: string; documentNo: string | null; repairNumber: string | null; amount: string; oldCost: string; newCost: string; scheduleStart: string; remainingMonths: number | null; voidedAt: string | null; voidReason: string | null; sources: { voucherNumber: string }[] }

/** Nâng cấp, cải tạo làm tăng nguyên giá: đưa số đã ghi Nợ tài khoản nguyên giá vào thẻ, đổi thời gian còn lại từ kỳ kế tiếp. Không lập bút toán. */
export function AssetImproveModal({ assetId, repairId, onSaved, onClose }: { assetId: string; repairId?: string; onSaved: (msg: string) => void; onClose: () => void }) {
  const [asset, setAsset] = useState<Asset | null>(null)
  const [lines, setLines] = useState<PickLine[] | null>(null)
  const [repairs, setRepairs] = useState<Repair[]>([])
  const [history, setHistory] = useState<Improvement[]>([])
  const [picked, setPicked] = useState<Record<string, string>>({})
  const [f, setF] = useState({ date: today(), description: '', documentNo: '', repairId: repairId ?? '', remaining: '' })
  const [preview, setPreview] = useState<Preview | null>(null)
  const { busy, error, run } = useAction()
  useEffect(() => {
    let live = true
    void run(async () => {
      const d = (await get<{ asset: Asset }>(`/assets/${assetId}`)).asset
      const [c, r, h] = await Promise.all([get<PickLine[]>(`/assets/cost-candidates?accountId=${d.assetAccountId}`), get<Repair[]>(`/assets/repairs?assetId=${assetId}`), get<Improvement[]>(`/assets/improvements?assetId=${assetId}`)])
      if (!live) return
      setAsset(d); setLines(c); setRepairs(r.filter(x => !['Cancelled', 'Rejected'].includes(x.status))); setHistory(h)
    })
    return () => { live = false }
  }, [assetId, run])
  const units = asset?.method === 'UnitsOfProduction', timed = asset?.method === 'TimeBased'
  const change = (patch: Partial<typeof f>) => { setF({ ...f, ...patch }); setPreview(null) }
  const body = () => {
    const sources = pickedFrom(picked, lines).map(([journalLineId, v]) => { const amount = parseMoney(v); if (amount == null) throw new Error('Có số tiền gán không hợp lệ.'); return { journalLineId, amount } })
    const remaining = !f.remaining.trim() ? null : units ? parseMoney(f.remaining) : optionalDays(f.remaining, 'Số tháng còn lại')
    if (f.remaining.trim() && remaining == null) throw new Error('Phần còn lại không hợp lệ.')
    return { date: f.date, sources, description: f.description, documentNo: f.documentNo || null, repairId: f.repairId || null, remaining }
  }
  const show = () => run(async () => setPreview(await post<Preview>(`/assets/${assetId}/improvements/preview`, { input: body() })))
  const save = () => run(async () => {
    try { await post(`/assets/${assetId}/improvements`, { input: body(), fingerprint: preview?.fingerprint }) } catch (e) { setPreview(null); throw e }
    onSaved(`Đã ghi tăng nguyên giá ${asset?.code} thêm ${formatMoney(preview?.amount)}.`)
  }, { exclusive: true })
  const undo = async (x: Improvement) => {
    const reason = await askText('Lý do hủy lần nâng cấp:')
    if (reason) run(async () => { await post(`/assets/improvements/${x.id}/void`, { reason }); onSaved(`Đã hủy lần nâng cấp ngày ${formatDate(x.date)} của ${asset?.code}.`) }, { exclusive: true })
  }
  return <Modal title={`Nâng cấp tăng nguyên giá${asset ? `: ${asset.code} – ${asset.name}` : ''}`} onClose={onClose} busy={busy} dirty={Object.keys(picked).length > 0 || !!f.description} footer={<>
    <button disabled={busy || !f.description.trim() || Object.keys(picked).length === 0} onClick={show}>Xem trước</button>
    <button className="primary" disabled={busy || !preview || preview.problems.length > 0} onClick={save}>Ghi tăng nguyên giá</button><ModalClose disabled={busy} /></>}>
    <p className="muted">Chọn các dòng đã ghi Nợ tài khoản nguyên giá (kết chuyển từ sửa chữa lớn, xây dựng dở dang, hoặc hóa đơn mua). Phần mềm không lập thêm bút toán; khấu hao theo nguyên giá mới bắt đầu từ kỳ sau.</p>
    <ErrorBox error={error} />
    {history.length > 0 && <><h4>Các lần nâng cấp</h4><div className="scroll"><table className="grid"><thead><tr><th>Ngày</th><th>Nội dung</th><th>Chứng từ</th><th className="num">Tăng thêm</th><th className="num">Nguyên giá mới</th><th>Khấu hao mới từ</th><th /></tr></thead>
      <tbody>{history.map(x => <tr key={x.id} style={x.voidedAt ? { textDecoration: 'line-through', opacity: 0.6 } : undefined} title={x.voidReason ?? undefined}><td>{formatDate(x.date)}</td><td style={{ whiteSpace: 'normal' }}>{x.description}{x.repairNumber ? ` (${x.repairNumber})` : ''}</td><td>{x.sources.map(s => s.voucherNumber).join(', ')}</td>
        <td className="num">{formatMoney(x.amount)}</td><td className="num">{formatMoney(x.newCost)}</td><td>{formatDate(x.scheduleStart)}</td><td>{!x.voidedAt && <button disabled={busy} onClick={() => undo(x)}>Hủy</button>}</td></tr>)}</tbody></table></div></>}
    <div className="form-grid">
      <label>Ngày nâng cấp hoàn thành<input type="date" value={f.date} onChange={e => change({ date: e.target.value })} /></label>
      <label>Nội dung nâng cấp<input aria-label="Nội dung nâng cấp" value={f.description} maxLength={400} onChange={e => change({ description: e.target.value })} /></label>
      <label>Số biên bản<input value={f.documentNo} maxLength={50} onChange={e => change({ documentNo: e.target.value })} /></label>
      <label>Phiếu sửa chữa<select aria-label="Phiếu sửa chữa của lần nâng cấp" value={f.repairId} onChange={e => change({ repairId: e.target.value })}><option value="">— không gắn —</option>{repairs.map(r => <option key={r.id} value={r.id}>{r.number} · {r.description}</option>)}</select></label>
      {!timed && <label>{units ? `Sản lượng còn lại${asset?.unitName ? ` (${asset.unitName})` : ''}` : 'Số tháng sử dụng còn lại'}{units ? <QtyInput aria-label="Phần còn lại sau nâng cấp" value={f.remaining} onChange={e => change({ remaining: e.target.value })} placeholder="để trống: giữ như cũ" />
        : <input inputMode="numeric" aria-label="Phần còn lại sau nâng cấp" value={f.remaining} onChange={e => change({ remaining: e.target.value })} placeholder="để trống: giữ như cũ" />}</label>}
    </div>
    {lines && <PickLines lines={lines} picked={picked} onChange={p => { setPicked(p); setPreview(null) }} empty="Tài khoản nguyên giá của thẻ không còn dòng Nợ nào chưa gán. Ghi sổ chứng từ kết chuyển hoặc hóa đơn mua vào tài khoản này trước." />}
    {preview && <section aria-label="Xem trước nâng cấp">
      {preview.problems.map(p => <div key={p} className="msg error">{p}</div>)}{preview.notes.map(n => <div key={n} className="msg">{n}</div>)}
      <table className="grid"><tbody><tr><td>Nguyên giá trước</td><td className="num">{formatMoney(preview.oldCost)}</td></tr><tr><td>Tăng thêm</td><td className="num">{formatMoney(preview.amount)}</td></tr>
        <tr><td><b>Nguyên giá sau</b></td><td className="num"><b>{formatMoney(preview.newCost)}</b></td></tr><tr><td>Hao mòn lũy kế (giữ nguyên)</td><td className="num">{formatMoney(preview.accumulated)}</td></tr>
        {preview.scheduleStart && <tr><td>Khấu hao theo số mới từ {formatDate(preview.scheduleStart)}</td><td className="num">{preview.remainingMonths != null ? `còn ${preview.remainingMonths} tháng` : preview.remainingUnits ? `còn ${formatMoney(preview.remainingUnits)} ${asset?.unitName ?? ''}` : preview.scheduleEnd ? `đến ${formatDate(preview.scheduleEnd)}` : ''}</td></tr>}</tbody></table>
    </section>}
  </Modal>
}
