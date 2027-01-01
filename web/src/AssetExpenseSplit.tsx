import { useCallback, useEffect, useState } from 'react'
import { get, put, type Account } from './api'
import { askConfirm } from './ask'
import { AccountSelect, ErrorBox, ExportButton } from './common'
import { useAction } from './hooks'
import { SmartFilter } from './SmartFilter'
import { useFilterState } from './filterstate'
import { addMoney, formatDate, formatMoney, formatMonth, parseMoney } from './money'
import { QtyInput } from './QtyInput'
import { CostCenterSelect } from './CostCenterSelect'
import { useCostCenters } from './costcenters'

interface SplitView { expenseAccountId: string; accountCode: string; accountName: string; label: string | null; percent: string; effectiveFrom: string; costCenterId?: string | null; costCenterCode?: string | null }
/** Máy chủ trả lời: đặt tỷ lệ từ ngày này thì bộ nào bị thay, bộ nào đã đặt cho ngày sau còn giữ. */
interface Plan { from: string; until: string | null; replaced: SplitView[]; kept: SplitView[] }
interface Row { expenseAccountId: string; accountCode: string; accountName: string; label: string | null; amount: string; costCenterCode?: string | null; centerKnown?: boolean }
interface DetailRow { assetCode: string; assetName: string; group: string; periodStart: string; postingDate: string; isDisposal: boolean; accountCode: string; label: string | null; costCenterCode: string | null; centerKnown: boolean; amount: string; voucherId: string | null; voucherNumber: string | null }
const centerText = (r: { costCenterCode?: string | null; centerKnown?: boolean }) => r.centerKnown === false ? 'chưa xác định' : r.costCenterCode ?? ''
interface Draft { accountId: string; label: string; percent: string; centerId: string }

/** Tổng tỷ lệ bằng chuỗi/BigInt-an toàn: tính theo đơn vị 1/10000 %, không dùng float. */
function sumPercent(rows: Draft[]): { total: bigint; bad: boolean } {
  let total = 0n; let bad = false
  for (const r of rows) {
    const p = parseMoney(r.percent)
    if (p == null) { bad = true; continue }
    const [i, f = ''] = p.split('.')
    total += BigInt(i) * 10000n + BigInt(f.padEnd(4, '0').slice(0, 4))
  }
  return { total, bad }
}

const day = (d: string) => d <= '0001-01-01' ? 'từ đầu' : `từ ${formatDate(d)}`
const setsText = (list: SplitView[]) => [...new Set(list.map(x => x.effectiveFrom))].map(d => `${day(d)}: ${list.filter(x => x.effectiveFrom === d).map(x => `${x.accountCode}${x.label ? ` ${x.label}` : ''} ${formatMoney(x.percent)}%`).join(', ')}`).join('; ')

/** Chia chi phí khấu hao / phân bổ của một thẻ (ví dụ bảo hiểm, tiền thuê nhà xưởng trả trước) cho nhiều tài khoản chi phí, bộ phận. Chỉ áp dụng từ kỳ chạy sau. */
export function ExpenseSplitEditor({ assetId, assetLabel, accounts, onClose }: { assetId: string; assetLabel: string; accounts: Account[]; onClose: () => void }) {
  const centers = useCostCenters()
  const [rows, setRows] = useState<Draft[]>([])
  const [history, setHistory] = useState<SplitView[]>([])
  const [from, setFrom] = useState('')
  const [replaceLater, setReplaceLater] = useState(false)
  const [info, setInfo] = useState('')
  const { busy, error, run, setError } = useAction()
  const load = useCallback(() => run(async () => {
    const s = await get<SplitView[]>(`/assets/${assetId}/expense-splits`)
    setHistory(s)
    // Bộ đang có hiệu lực ở kỳ chưa chạy đầu tiên, không phải bộ đặt cho ngày xa nhất.
    const start = (await get<Plan>(`/assets/${assetId}/expense-splits/plan`)).from
    const current = s.find(x => x.effectiveFrom <= start)?.effectiveFrom
    setRows(s.filter(x => x.effectiveFrom === current).map(x => ({ accountId: x.expenseAccountId, label: x.label ?? '', percent: formatMoney(x.percent), centerId: x.costCenterId ?? '' })))
  }), [run, assetId])
  useEffect(() => { load() }, [load])
  const set = (i: number, p: Partial<Draft>) => setRows(rs => rs.map((r, k) => (k === i ? { ...r, ...p } : r)))
  const { total, bad } = sumPercent(rows)
  const ok = rows.length === 0 || (!bad && total === 1000000n)
  const sumText = `${total / 10000n}${total % 10000n ? ',' + String(total % 10000n).padStart(4, '0').replace(/0+$/, '') : ''}`
  return (
    <section className="panel" aria-label="Chia chi phí theo bộ phận">
      <div className="toolbar"><h3>Chia chi phí khấu hao / phân bổ: {assetLabel}</h3><button onClick={onClose}>Đóng</button></div>
      <p className="muted">Mỗi kỳ chạy, chi phí của thẻ được ghi Nợ vào các tài khoản dưới đây theo tỷ lệ (tổng đúng 100%); phần lẻ do làm tròn dồn vào dòng có tỷ lệ lớn nhất, bằng nhau thì dòng có mã tài khoản nhỏ hơn. Không khai dòng nào thì dùng tài khoản chi phí của thẻ. Tỷ lệ mới áp dụng từ kỳ chưa chạy đầu tiên (hoặc từ đầu kỳ được chọn); các kỳ trước ngày đó giữ tỷ lệ cũ, kể cả khi hủy và chạy lại.</p>
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok">{info}</div>}
      <table className="grid"><thead><tr><th>Tài khoản chi phí</th><th>Bộ phận hưởng lợi</th><th title="Dòng khấu hao, phân bổ ghi sổ mang trung tâm này để báo cáo kết quả và ngân sách theo bộ phận">Trung tâm chi phí</th><th className="num">Tỷ lệ %</th><th /></tr></thead>
        <tbody>{rows.map((r, i) => <tr key={i}>
          <td><AccountSelect accounts={accounts} value={r.accountId} onChange={v => set(i, { accountId: v })} filter={a => a.cashKind === 'None' && a.openItemNature === 'None' && !a.requiresPartner} ariaLabel={`TK chi phí dòng ${i + 1}`} /></td>
          <td><input aria-label={`Bộ phận dòng ${i + 1}`} value={r.label} onChange={e => set(i, { label: e.target.value })} /></td>
          <td><CostCenterSelect centers={centers} value={r.centerId} onChange={v => set(i, { centerId: v })} ariaLabel={`Trung tâm chi phí dòng ${i + 1}`} /></td>
          <td><QtyInput className="num" aria-label={`Tỷ lệ dòng ${i + 1}`} inputMode="decimal" size={8} value={r.percent} onChange={e => set(i, { percent: e.target.value })} /></td>
          <td><button onClick={() => setRows(rs => rs.filter((_, k) => k !== i))}>Bỏ</button></td></tr>)}
          {rows.length === 0 && <tr><td colSpan={5} className="muted">Chưa chia: dùng tài khoản chi phí của thẻ.</td></tr>}</tbody></table>
      <div className="toolbar" style={{ marginTop: 8 }}>
        <button onClick={() => setRows(rs => [...rs, { accountId: '', label: '', percent: rs.length === 0 ? '100' : '', centerId: '' }])}>+ Thêm dòng</button>
        <span className={ok ? 'muted' : 'msg error'} style={{ padding: '2px 8px' }}>Tổng: {sumText}%{rows.length > 0 && !ok ? ' — phải đúng 100%' : ''}</span>
        <label>Áp dụng từ đầu kỳ <input type="date" aria-label="Ngày hiệu lực tỷ lệ chia" value={from} onChange={e => setFrom(e.target.value)} title="Để trống: từ kỳ chưa chạy đầu tiên" /></label>
        {history.some(h => h.effectiveFrom > '0001-01-01') && <label title="Bỏ chọn: các bộ tỷ lệ đã đặt cho ngày sau vẫn giữ"><input type="checkbox" checked={replaceLater} onChange={e => setReplaceLater(e.target.checked)} /> Thay luôn các bộ đã đặt cho ngày sau</label>}
        <button className="primary" disabled={busy || !ok || rows.some(r => !r.accountId)} onClick={() => {
          const body = rows.map(r => ({ expenseAccountId: r.accountId, label: r.label.trim() || null, percent: parseMoney(r.percent), costCenterId: r.centerId || null }))
          if (body.some(b => b.percent == null)) { setError(new Error('Tỷ lệ không hợp lệ.')); return }
          const query = `?replaceLater=${replaceLater}${from ? '&from=' + from : ''}`
          run(async () => {
            const plan = await get<Plan>(`/assets/${assetId}/expense-splits/plan${query}`)
            const notes = [
              `Tỷ lệ mới áp dụng ${day(plan.from)}${plan.until ? ` đến ${formatDate(plan.until)}` : ' trở đi'}.`,
              plan.replaced.length ? `Bị thay: ${setsText(plan.replaced)}.` : '',
              plan.kept.length ? `Giữ nguyên bộ đã đặt sau đó: ${setsText(plan.kept)}.` : '',
            ].filter(Boolean)
            if ((plan.replaced.length || plan.kept.length) && !await askConfirm('Đổi tỷ lệ chia?', notes.join(' '), 'Lưu tỷ lệ')) return
            await put(`/assets/${assetId}/expense-splits${query}`, body); setFrom(''); setReplaceLater(false); setInfo(rows.length ? 'Đã lưu cách chia chi phí.' : 'Đã bỏ cách chia, dùng tài khoản chi phí của thẻ.'); await load() })
        }}>Lưu</button>
      </div>
      {new Set(history.map(h => h.effectiveFrom)).size > 1 && <table className="grid" aria-label="Lịch sử tỷ lệ chia"><thead><tr><th>Hiệu lực từ</th><th>Tài khoản</th><th>Bộ phận</th><th>Trung tâm</th><th className="num">Tỷ lệ %</th></tr></thead>
        <tbody>{history.map((h, i) => <tr key={i}><td>{h.effectiveFrom <= '0001-01-01' ? 'từ đầu' : formatDate(h.effectiveFrom)}</td><td>{h.accountCode} – {h.accountName}</td><td>{h.label ?? ''}</td><td>{h.costCenterCode ?? ''}</td><td className="num">{formatMoney(h.percent)}</td></tr>)}</tbody></table>}
    </section>
  )
}

/** Chi phí khấu hao / phân bổ đã ghi sổ theo tài khoản chi phí và bộ phận trong khoảng ngày. */
export function ExpenseAllocationReport() {
  const [f, pf, cf] = useFilterState('asset-allocation')
  const [rows, setRows] = useState<Row[]>([])
  const { error, run } = useAction()
  useEffect(() => { if (f.from && f.to) run(async () => setRows(await get<Row[]>(`/assets/expense-allocation?from=${f.from}&to=${f.to}`))) }, [run, f.from, f.to])
  const [detail, setDetail] = useState<{ owner: string; rows: DetailRow[] } | null>(null)
  const range = `from=${f.from}&to=${f.to}`
  const total = addMoney(rows.map(r => r.amount))
  const shownDetail = detail?.owner === range ? detail.rows : null
  return (
    <section className="panel" data-section="expense" aria-label="Chi phí theo bộ phận">
      <h3>Chi phí khấu hao, phân bổ theo bộ phận <span className="muted">· theo ngày ghi sổ (cuối kỳ chạy khấu hao hoặc ngày ghi giảm), không tính kỳ đã hủy</span></h3>
      <SmartFilter label="Lọc chi phí theo bộ phận" dateLabel="ngày ghi sổ" state={f} patch={pf} clear={cf} shown={rows.length} total={rows.length} noSearch />
      <ErrorBox error={error} />
      <table className="grid"><thead><tr><th>Tài khoản chi phí</th><th>Bộ phận</th><th>Trung tâm chi phí</th><th className="num">Số tiền</th></tr></thead>
        <tbody>{rows.map((r, i) => <tr key={i}><td>{r.accountCode} – {r.accountName}</td><td>{r.label ?? ''}</td><td>{centerText(r)}</td><td className="num">{formatMoney(r.amount)}</td></tr>)}
          {rows.length === 0 && <tr><td colSpan={4} className="muted">Chưa có khấu hao, phân bổ trong khoảng ngày này.</td></tr>}
          {rows.length > 0 && <tr><td colSpan={3}><b>Cộng</b></td><td className="num"><b>{formatMoney(total)}</b></td></tr>}</tbody></table>
      <div className="toolbar">
        <button disabled={!f.from || !f.to} onClick={() => run(async () => setDetail({ owner: range, rows: await get<DetailRow[]>(`/assets/expense-allocation/detail?from=${f.from}&to=${f.to}`) }))}>Chi tiết theo thẻ</button>
        {shownDetail && <ExportButton fileName={`Chi_phi_theo_the_${f.from}_${f.to}`} sheet="Chi tiết theo thẻ" title="Chi phí khấu hao, phân bổ theo thẻ" subtitle={`Từ ${formatDate(f.from)} đến ${formatDate(f.to)}`}
          columns={[{ header: 'Mã thẻ' }, { header: 'Tên', width: 30 }, { header: 'Loại' }, { header: 'Kỳ' }, { header: 'Ngày ghi sổ' }, { header: 'TK' }, { header: 'Bộ phận' }, { header: 'Trung tâm' }, { header: 'Số tiền', numeric: true }, { header: 'Chứng từ' }]}
          rows={shownDetail.map(r => [r.assetCode, r.assetName, r.group, formatMonth(r.periodStart), r.postingDate, r.accountCode, r.label, centerText(r), r.amount, r.voucherNumber])}
          totals={[['Cộng', null, null, null, null, null, null, null, addMoney(shownDetail.map(r => r.amount)), null]]} />}
      </div>
      {shownDetail && <div className="scroll"><table className="grid" aria-label="Chi phí chi tiết theo thẻ"><thead><tr><th>Mã thẻ</th><th>Tên</th><th>Loại</th><th>Kỳ</th><th>Ngày ghi sổ</th><th>TK</th><th>Bộ phận</th><th>Trung tâm</th><th className="num">Số tiền</th><th>Chứng từ</th></tr></thead>
        <tbody>{shownDetail.map((r, i) => <tr key={i}><td>{r.assetCode}</td><td>{r.assetName}</td><td>{r.group}</td><td>{formatMonth(r.periodStart)}{r.isDisposal ? ' · ghi giảm' : ''}</td><td>{formatDate(r.postingDate)}</td><td>{r.accountCode}</td><td>{r.label ?? ''}</td><td>{centerText(r)}</td><td className="num">{formatMoney(r.amount)}</td><td>{r.voucherNumber ?? ''}</td></tr>)}</tbody></table></div>}
    </section>
  )
}
