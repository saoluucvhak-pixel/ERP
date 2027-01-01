import { useCallback, useEffect, useState } from 'react'
import { get, post, put } from './api'
import { askText } from './ask'
import { ALERT_DAYS, CLAIM_VI, INSPECTION_KIND_VI, INSURANCE_KIND_VI, STATE_COLOR, type ClaimStatus, type DueState, type InspectionKind, type InsuranceKind } from './carestate'
import { ErrorBox, Modal, ModalClose, PartnerSelect } from './common'
import { useAction, useCatalog } from './hooks'
import { ItemSelect } from './ItemSelect'
import { MoneyInput } from './MoneyInput'
import { addMoney, formatDate, formatMoney, optionalDays, parseMoney, today } from './money'
import { navStore } from './nav'
import { intentTab, wantsNew } from './opentarget'
import { hasPermission } from './perms'
import { useListFilter } from './serverlist'
import { SmartFilter } from './SmartFilter'
import { useFormShortcuts } from './shortcuts'

interface AssetRef { id: string; code: string; name: string; class: 'FixedAsset' | 'Tool'; kind: 'Tool' | 'Prepaid' | null; status: string }
interface Policy { id: string; policyNo: string; kind: InsuranceKind; insurerPartnerId: string | null; insurer: string; fromDate: string; toDate: string; sumInsured: string; premium: string; prepaidAssetId: string | null; prepaidCode: string | null; voucherId: string | null; voucherNumber: string | null
  status: 'Active' | 'Cancelled'; state: DueState; daysLeft: number; note: string | null; items: { assetId: string; assetCode: string; assetName: string; sumInsured: string | null }[]; rowVersion: number }
interface Inspection { id: string; assetId: string; assetCode: string; assetName: string; kind: InspectionKind; certNo: string; issuer: string | null; issuedOn: string; expiresOn: string; state: DueState; daysLeft: number; superseded: boolean; note: string | null; cancelledAt: string | null; cancelReason: string | null; rowVersion: number }
interface Claim { id: string; policyNo: string; repairNumber: string; repairId: string; assetCode: string; status: ClaimStatus; claimedOn: string; claimAmount: string; approvedAmount: string | null; voucherNumber: string | null }

type Tab = 'insurance' | 'inspection' | 'claims'
const TAB_VI: Record<Tab, string> = { insurance: 'Đơn bảo hiểm', inspection: 'Kiểm định, đăng kiểm', claims: 'Yêu cầu bồi thường' }
const nextYear = () => { const d = new Date(`${today()}T00:00:00Z`); d.setUTCFullYear(d.getUTCFullYear() + 1); d.setUTCDate(d.getUTCDate() - 1); return d.toISOString().slice(0, 10) }

function DueText({ state, days, until }: { state: DueState; days: number; until: string }) {
  return <span style={{ color: STATE_COLOR[state] }}>{formatDate(until)}{state === 'Expired' ? ` · quá hạn ${-days} ngày` : state === 'Expiring' ? ` · còn ${days} ngày` : state === 'NotStarted' ? ' · chưa đến hiệu lực' : ''}</span>
}

/** Hồ sơ bảo hiểm, kiểm định của tài sản và các hạn phải nhắc. Không lập bút toán: phí và tiền bồi thường ghi sổ bằng chứng từ riêng, ở đây chỉ nối tới. */
export function AssetCareView() {
  const [tab, setTab] = useState<Tab>(() => intentTab(['insurance', 'inspection', 'claims'], 'insurance'))
  const [days, setDays] = useState(String(ALERT_DAYS))
  const [assets, setAssets] = useState<AssetRef[]>([])
  const [policies, setPolicies] = useState<Policy[]>([])
  const [certs, setCerts] = useState<Inspection[]>([])
  const [claims, setClaims] = useState<Claim[]>([])
  const [ready, setReady] = useState(false)
  const [policy, setPolicy] = useState<Policy | 'new' | null>(() => wantsNew() && tab === 'insurance' ? 'new' : null)
  const [cert, setCert] = useState<Inspection | 'new' | null>(() => wantsNew() && tab === 'inspection' ? 'new' : null)
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  const manage = hasPermission('asset.manage')
  const load = useCallback(() => run(async () => {
    const n = optionalDays(days, 'Số ngày nhắc trước') ?? ALERT_DAYS
    setAssets(await get<AssetRef[]>(`/assets?asOf=${today()}`))
    setPolicies(await get<Policy[]>(`/assets/insurance?days=${n}`)); setCerts(await get<Inspection[]>(`/assets/inspections?days=${n}`)); setClaims(await get<Claim[]>('/assets/claims')); setReady(true)
  }), [run, days])
  useEffect(() => { load() }, [load])
  const act = (msg: string, fn: () => Promise<unknown>) => run(async () => { await fn(); setInfo(msg); await load() }, { exclusive: true })
  const chips = { due: (x: { state: DueState }) => x.state === 'Expiring', over: (x: { state: DueState }) => x.state === 'Expired' }
  const livePolicy = (p: Policy) => p.status === 'Active', liveCert = (c: Inspection) => !c.cancelledAt && !c.superseded
  const pf = useListFilter('asset-insurance', policies, { text: p => `${p.policyNo} ${p.insurer} ${p.prepaidCode ?? ''} ${p.items.map(i => `${i.assetCode} ${i.assetName}`).join(' ')}`, amount: p => p.sumInsured, date: p => p.toDate,
    selects: { kind: (p, v) => p.kind === v }, chips: { due: p => livePolicy(p) && chips.due(p), over: p => livePolicy(p) && chips.over(p) } })
  const cf = useListFilter('asset-inspections', certs, { text: c => `${c.certNo} ${c.assetCode} ${c.assetName} ${c.issuer ?? ''}`, date: c => c.expiresOn,
    selects: { kind: (c, v) => c.kind === v }, chips: { due: c => liveCert(c) && chips.due(c), over: c => liveCert(c) && chips.over(c), current: liveCert } })
  const options = (o: Record<string, string>) => Object.entries(o).map(([value, label]) => ({ value, label }))

  return <>
    <div className="toolbar"><h2>Bảo hiểm, kiểm định</h2>
      <label>Nhắc trước <input className="num" size={4} inputMode="numeric" aria-label="Số ngày nhắc trước" value={days} onChange={e => setDays(e.target.value)} /> ngày</label>
      <button onClick={() => load()}>Tải lại</button>
      {manage && tab === 'insurance' && <button className="primary" onClick={() => setPolicy('new')}>Thêm đơn bảo hiểm</button>}
      {manage && tab === 'inspection' && <button className="primary" onClick={() => setCert('new')}>Thêm giấy kiểm định</button>}</div>
    <div className="toolbar" role="group" aria-label="Phần xem">{(Object.keys(TAB_VI) as Tab[]).map(t => <button key={t} aria-pressed={tab === t} className={tab === t ? 'primary' : ''} onClick={() => setTab(t)}>{TAB_VI[t]}</button>)}</div>
    <p className="muted">Hồ sơ quản lý, không lập bút toán: phí bảo hiểm ghi sổ bằng hóa đơn hoặc phiếu chi rồi phân bổ bằng thẻ chi phí trả trước; tiền bồi thường ghi bằng chứng từ thu.</p>
    <ErrorBox error={error} />
    {info && !error && <div className="msg ok">{info}</div>}

    {tab === 'insurance' && <section aria-label="Đơn bảo hiểm">
      <SmartFilter label="Đơn bảo hiểm" dateLabel="ngày hết hạn" allDates {...pf.bar} placeholder="Tìm số đơn, hãng, tài sản; ví dụ >1ty" selects={[{ key: 'kind', label: 'Loại', options: options(INSURANCE_KIND_VI) }]}
        chips={[{ key: 'due', label: 'Sắp hết hạn', count: policies.filter(p => livePolicy(p) && chips.due(p)).length }, { key: 'over', label: 'Quá hạn', count: policies.filter(p => livePolicy(p) && chips.over(p)).length }]} />
      <div className="scroll"><table className="grid"><thead><tr><th>Số đơn</th><th>Loại</th><th>Doanh nghiệp bảo hiểm</th><th>Tài sản</th><th>Từ ngày</th><th>Hết hạn</th><th className="num">Số tiền bảo hiểm</th><th className="num">Phí</th><th>Thẻ phân bổ phí</th><th>Chứng từ</th><th /></tr></thead>
        <tbody>{pf.shown.map(p => <tr key={p.id} style={livePolicy(p) ? undefined : { textDecoration: 'line-through', opacity: 0.6 }}><td>{p.policyNo}</td><td>{INSURANCE_KIND_VI[p.kind]}</td><td>{p.insurer}</td><td title={p.items.map(i => i.assetName).join(', ')}>{p.items.map(i => i.assetCode).join(', ')}</td><td>{formatDate(p.fromDate)}</td>
          <td><DueText state={livePolicy(p) ? p.state : 'None'} days={p.daysLeft} until={p.toDate} /></td><td className="num">{formatMoney(p.sumInsured)}</td><td className="num">{formatMoney(p.premium)}</td><td>{p.prepaidCode ?? ''}</td>
          <td>{p.voucherId && <button className="link" onClick={() => navStore.go?.('vouchers', undefined, { open: { type: 'voucher', id: p.voucherId! } })}>{p.voucherNumber}</button>}</td>
          <td style={{ display: 'flex', gap: 6 }}>{manage && livePolicy(p) && <><button disabled={busy} onClick={() => setPolicy(p)}>Sửa</button><button disabled={busy} onClick={async () => { const reason = await askText('Lý do hủy đơn bảo hiểm:'); if (reason) act(`Đã hủy đơn ${p.policyNo}.`, () => post(`/assets/insurance/${p.id}/cancel?rowVersion=${p.rowVersion}`, { reason })) }}>Hủy</button></>}</td></tr>)}
          {ready && pf.shown.length === 0 && <tr><td colSpan={11} className="muted">{pf.empty ?? 'Chưa có đơn bảo hiểm.'}</td></tr>}
          {pf.shown.length > 0 && <tr><td colSpan={6}><b>Cộng đơn còn hiệu lực</b></td><td className="num"><b>{formatMoney(addMoney(pf.shown.filter(livePolicy).map(p => p.sumInsured)))}</b></td><td className="num"><b>{formatMoney(addMoney(pf.shown.filter(livePolicy).map(p => p.premium)))}</b></td><td colSpan={3} /></tr>}</tbody></table></div>
    </section>}

    {tab === 'inspection' && <section aria-label="Kiểm định, đăng kiểm">
      <SmartFilter label="Kiểm định, đăng kiểm" dateLabel="ngày hết hạn" allDates {...cf.bar} placeholder="Tìm số giấy, tài sản, đơn vị cấp" selects={[{ key: 'kind', label: 'Loại', options: options(INSPECTION_KIND_VI) }]}
        chips={[{ key: 'due', label: 'Sắp hết hạn', count: certs.filter(c => liveCert(c) && chips.due(c)).length }, { key: 'over', label: 'Quá hạn', count: certs.filter(c => liveCert(c) && chips.over(c)).length }, { key: 'current', label: 'Giấy đang dùng', count: certs.filter(liveCert).length }]} />
      <div className="scroll"><table className="grid"><thead><tr><th>Tài sản</th><th>Loại</th><th>Số giấy chứng nhận</th><th>Đơn vị cấp</th><th>Ngày cấp</th><th>Hết hạn</th><th>Ghi chú</th><th /></tr></thead>
        <tbody>{cf.shown.map(c => <tr key={c.id} title={c.cancelReason ?? undefined} style={c.cancelledAt ? { textDecoration: 'line-through', opacity: 0.6 } : undefined}><td>{c.assetCode} – {c.assetName}</td><td>{INSPECTION_KIND_VI[c.kind]}</td><td>{c.certNo}</td><td>{c.issuer}</td><td>{formatDate(c.issuedOn)}</td>
          <td><DueText state={liveCert(c) ? c.state : 'None'} days={c.daysLeft} until={c.expiresOn} />{c.superseded && !c.cancelledAt && <span className="muted"> · đã có giấy mới</span>}</td><td style={{ whiteSpace: 'normal' }}>{c.note}</td>
          <td style={{ display: 'flex', gap: 6 }}>{manage && !c.cancelledAt && <><button disabled={busy} onClick={() => setCert(c)}>Sửa</button><button disabled={busy} onClick={async () => { const reason = await askText('Lý do hủy giấy kiểm định:'); if (reason) act(`Đã hủy giấy ${c.certNo}.`, () => post(`/assets/inspections/${c.id}/cancel?rowVersion=${c.rowVersion}`, { reason })) }}>Hủy</button></>}</td></tr>)}
          {ready && cf.shown.length === 0 && <tr><td colSpan={8} className="muted">{cf.empty ?? 'Chưa có giấy kiểm định, đăng kiểm.'}</td></tr>}</tbody></table></div>
    </section>}

    {tab === 'claims' && <section aria-label="Yêu cầu bồi thường">
      <p className="muted">Lập và cập nhật yêu cầu ở phiếu sửa chữa của sự cố: mở phiếu, bấm Chi phí, bồi thường.</p>
      <div className="scroll"><table className="grid"><thead><tr><th>Đơn bảo hiểm</th><th>Phiếu sửa chữa</th><th>Tài sản</th><th>Ngày yêu cầu</th><th className="num">Yêu cầu</th><th className="num">Được bồi thường</th><th>Trạng thái</th><th>Chứng từ ghi nhận</th></tr></thead>
        <tbody>{claims.map(c => <tr key={c.id}><td>{c.policyNo}</td><td><button className="link" onClick={() => navStore.go?.('assetcycle', undefined, { open: { type: 'assetRepair', id: c.repairId } })}>{c.repairNumber}</button></td><td>{c.assetCode}</td><td>{formatDate(c.claimedOn)}</td><td className="num">{formatMoney(c.claimAmount)}</td><td className="num">{c.approvedAmount ? formatMoney(c.approvedAmount) : ''}</td><td>{CLAIM_VI[c.status]}</td><td>{c.voucherNumber}</td></tr>)}
          {ready && claims.length === 0 && <tr><td colSpan={8} className="muted">Chưa có yêu cầu bồi thường.</td></tr>}</tbody></table></div>
    </section>}

    {policy && <PolicyForm key={policy === 'new' ? 'new' : policy.id} policy={policy === 'new' ? null : policy} assets={assets} onClose={saved => { setPolicy(null); if (saved) { setInfo(saved); load() } }} />}
    {cert && <InspectionForm key={cert === 'new' ? 'new' : cert.id} cert={cert === 'new' ? null : cert} assets={assets} onClose={saved => { setCert(null); if (saved) { setInfo(saved); load() } }} />}
  </>
}

function PolicyForm({ policy, assets, onClose }: { policy: Policy | null; assets: AssetRef[]; onClose: (saved?: string) => void }) {
  const { partners } = useCatalog()
  const [start] = useState(() => ({ policyNo: policy?.policyNo ?? '', kind: policy?.kind ?? 'Machinery' as InsuranceKind, partnerId: policy?.insurerPartnerId ?? '', insurer: policy && !policy.insurerPartnerId ? policy.insurer : '', from: policy?.fromDate ?? today(), to: policy?.toDate ?? nextYear(),
    sum: policy ? formatMoney(policy.sumInsured) : '', premium: policy ? formatMoney(policy.premium) : '', prepaid: policy?.prepaidAssetId ?? '', voucher: policy?.voucherNumber ?? '', note: policy?.note ?? '', items: policy?.items.map(i => ({ assetId: i.assetId, sum: i.sumInsured ? formatMoney(i.sumInsured) : '' })) ?? [] }))
  const [f, setF] = useState(start)
  const { busy, error, run } = useAction()
  const set = (p: Partial<typeof f>) => setF(x => ({ ...x, ...p }))
  const money = (v: string, label: string) => { const m = parseMoney(v.trim() || '0'); if (m == null) throw new Error(`${label} không hợp lệ.`); return m }
  const insurable = assets.filter(a => a.kind !== 'Prepaid' && a.status === 'Active')
  const cards = assets.filter(a => a.kind === 'Prepaid' && a.status !== 'Cancelled')
  const save = () => run(async () => {
    let voucherId: string | null = null
    if (f.voucher.trim()) {
      // Chỉ nhận đúng số chứng từ; không tự lấy chứng từ gần giống.
      const found = (await get<{ items: { id: string; number: string }[] }>(`/vouchers?text=${encodeURIComponent(f.voucher.trim())}&take=50`)).items.find(v => v.number.toLowerCase() === f.voucher.trim().toLowerCase())
      if (!found) throw new Error(`Không có chứng từ số ${f.voucher.trim()}.`)
      voucherId = found.id
    }
    const body = { policyNo: f.policyNo, kind: f.kind, fromDate: f.from, toDate: f.to, sumInsured: money(f.sum, 'Số tiền bảo hiểm'), premium: money(f.premium, 'Phí bảo hiểm'), insurerPartnerId: f.partnerId || null, insurerName: f.insurer || null, prepaidAssetId: f.prepaid || null, voucherId, note: f.note || null,
      items: f.items.map(i => ({ assetId: i.assetId, sumInsured: i.sum.trim() ? money(i.sum, 'Số tiền bảo hiểm của tài sản') : null })) }
    if (policy) await put(`/assets/insurance/${policy.id}?rowVersion=${policy.rowVersion}`, body); else await post('/assets/insurance', body)
    onClose(`Đã lưu đơn bảo hiểm ${f.policyNo}.`)
  }, { exclusive: true })
  useFormShortcuts({ save, busy })
  return <Modal title={policy ? `Sửa đơn bảo hiểm ${policy.policyNo}` : 'Đơn bảo hiểm mới'} onClose={() => onClose()} busy={busy} dirty={JSON.stringify(start) !== JSON.stringify(f)}
    footer={<><button className="primary" disabled={busy || !f.policyNo.trim() || f.items.length === 0} onClick={save}>Lưu đơn bảo hiểm</button><ModalClose disabled={busy} /></>}>
    <ErrorBox error={error} />
    <div className="form-grid">
      <label>Số đơn, hợp đồng<input aria-label="Số đơn bảo hiểm" value={f.policyNo} maxLength={100} onChange={e => set({ policyNo: e.target.value })} /></label>
      <label>Loại hình<select aria-label="Loại hình bảo hiểm" value={f.kind} onChange={e => set({ kind: e.target.value as InsuranceKind })}>{Object.entries(INSURANCE_KIND_VI).map(([v, l]) => <option key={v} value={v}>{l}</option>)}</select></label>
      <label>Doanh nghiệp bảo hiểm (trong danh mục)<PartnerSelect partners={partners} value={f.partnerId} ariaLabel="Doanh nghiệp bảo hiểm" onChange={partnerId => set({ partnerId })} /></label>
      {!f.partnerId && <label>Hoặc ghi tên<input aria-label="Tên doanh nghiệp bảo hiểm" value={f.insurer} maxLength={200} onChange={e => set({ insurer: e.target.value })} /></label>}
      <label>Hiệu lực từ<input type="date" value={f.from} onChange={e => set({ from: e.target.value })} /></label>
      <label>Đến hết ngày<input type="date" value={f.to} onChange={e => set({ to: e.target.value })} /></label>
      <label>Số tiền bảo hiểm<MoneyInput value={f.sum} onChange={e => set({ sum: e.target.value })} /></label>
      <label>Tổng phí<MoneyInput value={f.premium} onChange={e => set({ premium: e.target.value })} /></label>
      <label>Thẻ phân bổ phí (chi phí trả trước)<ItemSelect ariaLabel="Thẻ phân bổ phí bảo hiểm" items={cards.filter(a => a.status === 'Active' || a.id === f.prepaid || a.status === 'Draft')} value={f.prepaid} onChange={prepaid => set({ prepaid })} empty="— chưa có —" /></label>
      <label>Số chứng từ phí bảo hiểm<input value={f.voucher} onChange={e => set({ voucher: e.target.value })} placeholder="số hóa đơn mua, phiếu chi đã ghi sổ" /></label>
      <label>Ghi chú<input value={f.note} maxLength={500} onChange={e => set({ note: e.target.value })} /></label>
    </div>
    <h4>Tài sản được bảo hiểm</h4>
    <div className="form-row"><label>Thêm tài sản<ItemSelect ariaLabel="Thêm tài sản được bảo hiểm" items={insurable.filter(a => !f.items.some(i => i.assetId === a.id))} value="" onChange={id => { if (id) set({ items: [...f.items, { assetId: id, sum: '' }] }) }} /></label></div>
    {f.items.length > 0 && <table className="grid"><thead><tr><th>Tài sản</th><th className="num">Số tiền bảo hiểm riêng</th><th /></tr></thead>
      <tbody>{f.items.map((i, k) => { const a = assets.find(x => x.id === i.assetId) ?? policy?.items.filter(x => x.assetId === i.assetId).map(x => ({ code: x.assetCode, name: x.assetName }))[0]; return <tr key={i.assetId}><td>{a?.code} – {a?.name}</td>
        <td className="num"><MoneyInput aria-label={`Số tiền bảo hiểm của ${a?.code}`} value={i.sum} placeholder="không tách" onChange={e => set({ items: f.items.map((x, n) => n === k ? { ...x, sum: e.target.value } : x) })} /></td><td><button onClick={() => set({ items: f.items.filter((_, n) => n !== k) })}>Bỏ</button></td></tr> })}</tbody></table>}
  </Modal>
}

function InspectionForm({ cert, assets, onClose }: { cert: Inspection | null; assets: AssetRef[]; onClose: (saved?: string) => void }) {
  const [start] = useState(() => ({ assetId: cert?.assetId ?? '', kind: cert?.kind ?? 'Vehicle' as InspectionKind, certNo: cert?.certNo ?? '', issuer: cert?.issuer ?? '', issuedOn: cert?.issuedOn ?? today(), expiresOn: cert?.expiresOn ?? nextYear(), note: cert?.note ?? '' }))
  const [f, setF] = useState(start)
  const { busy, error, run } = useAction()
  const set = (p: Partial<typeof f>) => setF(x => ({ ...x, ...p }))
  const save = () => run(async () => {
    const body = { ...f, issuer: f.issuer || null, note: f.note || null }
    if (cert) await put(`/assets/inspections/${cert.id}?rowVersion=${cert.rowVersion}`, body); else await post('/assets/inspections', body)
    onClose(`Đã lưu giấy ${f.certNo}.`)
  }, { exclusive: true })
  useFormShortcuts({ save, busy })
  return <Modal title={cert ? `Sửa giấy ${cert.certNo}` : 'Giấy kiểm định, đăng kiểm mới'} onClose={() => onClose()} busy={busy} dirty={JSON.stringify(start) !== JSON.stringify(f)}
    footer={<><button className="primary" disabled={busy || !f.assetId || !f.certNo.trim()} onClick={save}>Lưu giấy kiểm định</button><ModalClose disabled={busy} /></>}>
    <p className="muted">Gia hạn thì thêm giấy mới: giấy cũ được giữ làm lịch sử và thôi nhắc hạn.</p>
    <ErrorBox error={error} />
    <div className="form-grid">
      <label>Tài sản<ItemSelect ariaLabel="Tài sản kiểm định" items={assets.filter(a => a.kind !== 'Prepaid' && (a.status === 'Active' || a.id === f.assetId))} value={f.assetId} onChange={assetId => set({ assetId })} /></label>
      <label>Loại<select aria-label="Loại kiểm định" value={f.kind} onChange={e => set({ kind: e.target.value as InspectionKind })}>{Object.entries(INSPECTION_KIND_VI).map(([v, l]) => <option key={v} value={v}>{l}</option>)}</select></label>
      <label>Số giấy chứng nhận<input aria-label="Số giấy chứng nhận" value={f.certNo} maxLength={100} onChange={e => set({ certNo: e.target.value })} /></label>
      <label>Đơn vị cấp<input value={f.issuer} maxLength={200} onChange={e => set({ issuer: e.target.value })} /></label>
      <label>Ngày cấp<input type="date" value={f.issuedOn} onChange={e => set({ issuedOn: e.target.value })} /></label>
      <label>Hết hạn<input type="date" aria-label="Ngày hết hạn kiểm định" value={f.expiresOn} onChange={e => set({ expiresOn: e.target.value })} /></label>
      <label>Ghi chú<input value={f.note} maxLength={500} onChange={e => set({ note: e.target.value })} /></label>
    </div>
  </Modal>
}
