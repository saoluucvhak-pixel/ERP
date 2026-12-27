import { useCallback, useEffect, useState } from 'react'
import { get, post, put } from './api'
import { CLAIM_VI, NATURE_VI, mergeSources, type ClaimStatus, type RepairCosts, type RepairNature } from './carestate'
import { ErrorBox, Modal, ModalClose } from './common'
import { useAction } from './hooks'
import { MoneyInput } from './MoneyInput'
import { addMoney, formatDate, formatMoney, parseMoney, subMoney, today } from './money'
import { navStore } from './nav'
import { PickLines, type PickLine } from './PickLines'

export interface CostRepair extends RepairCosts {
  id: string; rowVersion: number; number: string; assetId: string; assetCode: string; assetName: string; status: string; reportedDate: string; actualTotal: string
  materials: { id: string; itemCode: string; itemName: string; stockDocumentNumber: string | null; cost: string | null; costState: 'Booked' | 'Provisional' | 'Void' | null; costNote: string | null }[]
}
interface Policy { id: string; policyNo: string; insurer: string; fromDate: string; toDate: string; status: 'Active' | 'Cancelled'; items: { assetId: string }[] }
interface Claim { id: string; policyId: string; policyNo: string; status: ClaimStatus; claimedOn: string; claimAmount: string; approvedAmount: string | null; journalLineId: string | null; voucherNumber: string | null; bookedAmount: string | null; note: string | null; rowVersion: number }
interface Receipt { journalLineId: string; voucherNumber: string; postingDate: string; accountCode: string; description: string | null; amount: string }
interface ClaimDraft { id: string | null; rowVersion: number; policyId: string; claimedOn: string; claimAmount: string; status: ClaimStatus; approvedAmount: string; journalLineId: string; note: string }

const STATE_VI = { Booked: 'theo sổ kho', Provisional: 'tạm tính', Void: 'không tính' } as const
const monthsBack = (date: string) => { const d = new Date(`${date}T00:00:00Z`); d.setUTCMonth(d.getUTCMonth() - 1); return d.toISOString().slice(0, 10) }

/** Chi phí thực tế của phiếu sửa chữa: phiếu xuất kho, các dòng chứng từ thuê ngoài gắn vào phiếu, hướng xử lý kế toán và yêu cầu bồi thường bảo hiểm. */
export function RepairCostsModal({ repair, onChanged, onClose }: { repair: CostRepair; onChanged: () => Promise<unknown>; onClose: () => void }) {
  const [kept, setKept] = useState(repair.costSources ?? [])
  const [picked, setPicked] = useState<Record<string, string>>({})
  const [range, setRange] = useState({ from: monthsBack(repair.reportedDate), to: today() })
  const [lines, setLines] = useState<PickLine[] | null>(null)
  const [nature, setNature] = useState<RepairNature>(repair.nature ?? 'Expense')
  const [claims, setClaims] = useState<Claim[]>([])
  const [policies, setPolicies] = useState<Policy[]>([])
  const [receipts, setReceipts] = useState<Receipt[]>([])
  const [claim, setClaim] = useState<ClaimDraft | null>(null)
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  const linkable = ['InProgress', 'Testing', 'Completed', 'Closed'].includes(repair.status)

  const loadClaims = useCallback(() => run(async () => {
    setClaims(await get<Claim[]>(`/assets/claims?repairId=${repair.id}`))
    setPolicies((await get<Policy[]>(`/assets/insurance?assetId=${repair.assetId}`)).filter(p => p.status === 'Active' && p.fromDate <= repair.reportedDate && repair.reportedDate <= p.toDate))
  }), [run, repair.id, repair.assetId, repair.reportedDate])
  useEffect(() => { loadClaims() }, [loadClaims])
  // Phiếu vừa tải lại ở màn ngoài: phần đang gắn lấy theo số mới của máy chủ.
  // oxlint-disable-next-line react/set-state-in-effect -- nhận lại phần đã lưu sau khi máy chủ ghi
  useEffect(() => { setKept(repair.costSources ?? []); setPicked({}); setLines(null) }, [repair.costSources])

  // Dòng vừa bỏ gắn trên màn (chưa lưu) thì phần phiếu này đang giữ được tính là còn trống, để gắn lại ngay được.
  const shown = lines?.map(c => (c.held && c.held !== '0' && !kept.some(k => k.journalLineId === c.journalLineId) ? { ...c, assigned: subMoney(c.assigned, c.held) } : c))
    .filter(c => { const left = subMoney(c.lineAmount, c.assigned); return left !== '0' && !left.startsWith('-') }) ?? null
  const sourcesDirty = Object.keys(picked).length > 0 || kept.length !== (repair.costSources ?? []).length
  const done = (msg: string, fn: () => Promise<unknown>) => run(async () => { await fn(); setInfo(msg); await onChanged() }, { exclusive: true })
  const saveSources = () => done('Đã lưu chứng từ chi phí của phiếu.', () =>
    put(`/assets/repairs/${repair.id}/cost-sources?rowVersion=${repair.rowVersion}`, mergeSources(kept, Object.entries(picked).map(([id, v]) => [id, parseMoney(v)]), (a, b) => addMoney([a, b]))))
  const saveClaim = () => {
    if (!claim) return
    const optional = (v: string, label: string) => { if (!v.trim()) return null; const n = parseMoney(v); if (n == null) throw new Error(`${label} không hợp lệ.`); return n }
    run(async () => {
      const body = { policyId: claim.policyId, claimedOn: claim.claimedOn, claimAmount: optional(claim.claimAmount, 'Số tiền yêu cầu') ?? '0', status: claim.status, approvedAmount: optional(claim.approvedAmount, 'Số tiền được bồi thường'), journalLineId: claim.journalLineId || null, note: claim.note || null }
      if (claim.id) await put(`/assets/repairs/${repair.id}/claims/${claim.id}?rowVersion=${claim.rowVersion}`, body); else await post(`/assets/repairs/${repair.id}/claims`, body)
      setClaim(null); setInfo('Đã lưu yêu cầu bồi thường.'); await loadClaims()
    }, { exclusive: true })
  }
  const openClaim = (c: Claim | null) => run(async () => {
    setReceipts(await get<Receipt[]>(`/assets/repairs/${repair.id}/claim-receipts`))
    setClaim(c ? { id: c.id, rowVersion: c.rowVersion, policyId: c.policyId, claimedOn: c.claimedOn, claimAmount: formatMoney(c.claimAmount), status: c.status, approvedAmount: c.approvedAmount ? formatMoney(c.approvedAmount) : '', journalLineId: c.journalLineId ?? '', note: c.note ?? '' }
      : { id: null, rowVersion: 0, policyId: policies[0]?.id ?? '', claimedOn: today(), claimAmount: formatMoney(repair.actualTotal), status: 'Filed', approvedAmount: '', journalLineId: '', note: '' })
  })

  return <Modal title={`Chi phí và hướng xử lý ${repair.number} · ${repair.assetCode} – ${repair.assetName}`} onClose={onClose} busy={busy} dirty={sourcesDirty || claim !== null} footer={<ModalClose disabled={busy} />}>
    <ErrorBox error={error} />
    {info && !error && <div className="msg ok">{info}</div>}
    {repair.warrantyWarning && <div className="msg" role="alert">{repair.warrantyWarning}</div>}
    <p>Chi phí thực tế <b>{formatMoney(repair.actualTotal)}</b>: đã khớp chứng từ {formatMoney(repair.bookedCost)}{repair.provisionalCost !== '0' && <>, tạm tính chờ tính giá xuất kho {formatMoney(repair.provisionalCost)}</>}{repair.declaredCost !== '0' && <>, khai tay lúc nghiệm thu {formatMoney(repair.declaredCost)}</>}.</p>

    {repair.materials.length > 0 && <><h4>Vật tư xuất kho</h4>
      <div className="scroll"><table className="grid"><thead><tr><th>Vật tư</th><th>Phiếu xuất</th><th className="num">Giá trị</th><th>Nguồn số</th></tr></thead>
        <tbody>{repair.materials.map(m => <tr key={m.id}><td>{m.itemCode} – {m.itemName}</td><td>{m.stockDocumentNumber ?? 'chưa xuất'}</td><td className="num">{m.cost == null ? '' : formatMoney(m.cost)}</td><td style={{ whiteSpace: 'normal' }}>{m.costNote ?? (m.costState ? STATE_VI[m.costState] : '')}</td></tr>)}</tbody></table></div></>}

    <h4>Thuê ngoài, nhân công: chứng từ đã ghi sổ gắn vào phiếu</h4>
    {kept.length === 0 ? <p className="muted">Chưa gắn chứng từ nào.{repair.declaredCost !== '0' ? ' Đang dùng số khai tay lúc nghiệm thu.' : ''}</p>
      : <div className="scroll"><table className="grid"><thead><tr><th>Chứng từ</th><th>Ngày</th><th>TK</th><th>Diễn giải</th><th className="num">Số tiền gán</th><th>Tình trạng</th><th /></tr></thead>
        <tbody>{kept.map(s => <tr key={s.id}><td><button className="link" onClick={() => navStore.go?.('vouchers', undefined, { open: { type: 'voucher', id: s.voucherId } })}>{s.voucherNumber}</button></td><td>{formatDate(s.postingDate)}</td><td>{s.accountCode}</td><td style={{ whiteSpace: 'normal' }}>{s.description}</td>
          <td className="num">{formatMoney(s.amount)}</td><td>{s.live ? 'Đã ghi sổ' : 'Đã đảo, không tính'}</td><td>{linkable && <button disabled={busy} onClick={() => setKept(kept.filter(x => x.id !== s.id))}>Bỏ gắn</button>}</td></tr>)}</tbody></table></div>}
    {linkable && <>
      <div className="form-row">
        <label>Chứng từ từ ngày<input type="date" value={range.from} onChange={e => { setRange({ ...range, from: e.target.value }); setLines(null) }} /></label>
        <label>Đến ngày<input type="date" value={range.to} onChange={e => { setRange({ ...range, to: e.target.value }); setLines(null) }} /></label>
        <button disabled={busy} onClick={() => run(async () => setLines(await get<PickLine[]>(`/assets/repairs/${repair.id}/cost-candidates?from=${range.from}&to=${range.to}`)))}>Tìm chứng từ chi phí</button>
        <button className="primary" disabled={busy || !sourcesDirty} onClick={saveSources}>Lưu chứng từ gắn kèm</button></div>
      {shown && <PickLines lines={shown} picked={picked} onChange={setPicked} empty="Không có dòng Nợ đã ghi sổ nào còn chưa gán trong khoảng ngày này." />}</>}

    <h4>Hướng xử lý kế toán</h4>
    {repair.status === 'Completed' ? <div className="form-row">
      <label>Bản chất chi phí<select aria-label="Bản chất chi phí sửa chữa" value={nature} onChange={e => setNature(e.target.value as RepairNature)}>{Object.entries(NATURE_VI).map(([v, l]) => <option key={v} value={v}>{l}</option>)}</select></label>
      <button className="primary" disabled={busy || sourcesDirty} title={sourcesDirty ? 'Lưu chứng từ gắn kèm trước khi đóng phiếu' : undefined} onClick={() => done(`Đã đóng ${repair.number}.`, () => post(`/assets/repairs/${repair.id}/close`, { nature }))}>Đóng phiếu</button></div>
      : <p>{repair.nature ? NATURE_VI[repair.nature] : repair.status === 'Closed' ? 'Phiếu đóng trước khi có phân loại: coi là chi phí trong kỳ.' : 'Chọn khi đóng phiếu, sau nghiệm thu.'}</p>}
    {!!repair.links?.length && <ul>{repair.links.map(l => <li key={l.id}>{l.kind === 'improvement' ? 'Nâng cấp tăng nguyên giá' : 'Thẻ chi phí trả trước'} {l.label}: {formatMoney(l.amount)}</li>)}</ul>}
    {repair.status === 'Closed' && repair.nature === 'Prepaid242' && <p>Chi phí đại tu phải ở bên Nợ tài khoản chi phí trả trước. <button onClick={() => navStore.go?.('prepaid', undefined, { from: { type: 'assetRepair', id: repair.id } })}>Lập thẻ phân bổ đại tu</button></p>}
    {repair.status === 'Closed' && repair.nature === 'Capitalize' && <p>Chi phí nâng cấp phải ở bên Nợ tài khoản nguyên giá. <button onClick={() => navStore.go?.('assets', undefined, { from: { type: 'assetRepair', id: repair.id } })}>Ghi tăng nguyên giá</button></p>}

    <h4>Bồi thường bảo hiểm</h4>
    {claims.length > 0 && <div className="scroll"><table className="grid"><thead><tr><th>Đơn bảo hiểm</th><th>Ngày yêu cầu</th><th className="num">Yêu cầu</th><th className="num">Được bồi thường</th><th>Trạng thái</th><th>Chứng từ ghi nhận</th><th /></tr></thead>
      <tbody>{claims.map(c => <tr key={c.id}><td>{c.policyNo}</td><td>{formatDate(c.claimedOn)}</td><td className="num">{formatMoney(c.claimAmount)}</td><td className="num">{c.approvedAmount ? formatMoney(c.approvedAmount) : ''}</td><td>{CLAIM_VI[c.status]}</td>
        <td>{c.voucherNumber ? `${c.voucherNumber}${c.bookedAmount === '0' ? ' (đã đảo)' : ` · ${formatMoney(c.bookedAmount)}`}` : ''}</td><td><button disabled={busy} onClick={() => openClaim(c)}>Cập nhật</button></td></tr>)}</tbody></table></div>}
    {!claim && (policies.length > 0 ? <button disabled={busy} onClick={() => openClaim(null)}>Lập yêu cầu bồi thường</button>
      : claims.length === 0 && <p className="muted">Không có đơn bảo hiểm nào hiệu lực vào ngày sự cố {formatDate(repair.reportedDate)}.</p>)}
    {claim && <div className="form-grid">
      <label>Đơn bảo hiểm<select aria-label="Đơn bảo hiểm bồi thường" value={claim.policyId} onChange={e => setClaim({ ...claim, policyId: e.target.value })}>{policies.map(p => <option key={p.id} value={p.id}>{p.policyNo} – {p.insurer}</option>)}</select></label>
      <label>Ngày yêu cầu<input type="date" value={claim.claimedOn} onChange={e => setClaim({ ...claim, claimedOn: e.target.value })} /></label>
      <label>Số tiền yêu cầu<MoneyInput value={claim.claimAmount} onChange={e => setClaim({ ...claim, claimAmount: e.target.value })} /></label>
      <label>Trạng thái<select aria-label="Trạng thái bồi thường" value={claim.status} onChange={e => setClaim({ ...claim, status: e.target.value as ClaimStatus })}>{Object.entries(CLAIM_VI).map(([v, l]) => <option key={v} value={v}>{l}</option>)}</select></label>
      <label>Số tiền được bồi thường<MoneyInput value={claim.approvedAmount} onChange={e => setClaim({ ...claim, approvedAmount: e.target.value })} /></label>
      <label>Chứng từ ghi nhận bồi thường<select aria-label="Chứng từ ghi nhận bồi thường" value={claim.journalLineId} onChange={e => setClaim({ ...claim, journalLineId: e.target.value })}><option value="">— chưa có —</option>
        {claim.journalLineId && !receipts.some(r => r.journalLineId === claim.journalLineId) && <option value={claim.journalLineId}>chứng từ đang gắn</option>}
        {receipts.map(r => <option key={r.journalLineId} value={r.journalLineId}>{r.voucherNumber} · {formatDate(r.postingDate)} · {r.accountCode} · {formatMoney(r.amount)}</option>)}</select></label>
      <label>Ghi chú<input value={claim.note} onChange={e => setClaim({ ...claim, note: e.target.value })} /></label>
      <div className="toolbar"><button className="primary" disabled={busy || !claim.policyId} onClick={saveClaim}>Lưu yêu cầu bồi thường</button><button onClick={() => setClaim(null)}>Bỏ</button></div>
    </div>}
  </Modal>
}
