import { useEffect, useState } from 'react'
import { get, post, type Period } from './api'
import { askText } from './ask'
import { ErrorBox, ExportButton } from './common'
import { useFresh } from './fresh'
import { useAction } from './hooks'
import { formatDate, formatMoney, formatMonth, today } from './money'
import { hasPermission } from './perms'

interface Row { assetId: string; code: string; name: string; originalCost: string; taxOriginalCostCap: string | null; taxUsefulLifeMonths: number | null; booked: string; deductible: string; nonDeductible: string; reason: string | null }
interface Report { from: string; to: string; rows: Row[]; booked: string; deductible: string; nonDeductible: string; fiscalYearId: string | null; year: number | null; adjustmentId: string | null; adjustmentAmount: string | null; notes: string[]; fingerprint: string }

/** Khấu hao kế toán so với khấu hao được trừ khi tính thuế TNDN, theo kỳ hoặc cả năm tài chính; số cả năm đưa được vào [B4] của tờ khai quyết toán. */
export function TaxDepreciationPanel({ periods }: { periods: Period[] }) {
  const years = [...new Set(periods.map(p => p.fiscalYearId))].map(id => { const own = periods.filter(p => p.fiscalYearId === id); return { id, from: own.map(p => p.startDate).sort()[0], to: own.map(p => p.endDate).sort().at(-1)! } }).sort((a, b) => b.from.localeCompare(a.from))
  const current = years.find(y => y.from <= today() && today() <= y.to) ?? years[0]
  const [range, setRange] = useState('')
  const key = range || (current ? `${current.from}|${current.to}` : '')
  const { value: report, load } = useFresh<Report>(key)
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  const [from, to] = key.split('|')
  useEffect(() => { if (key) void run(() => load(() => get<Report>(`/assets/tax-depreciation?from=${key.split('|')[0]}&to=${key.split('|')[1]}`))) }, [key, load, run])
  const send = async () => {
    if (!report?.fiscalYearId) return
    const legalBasis = await askText('Căn cứ (văn bản, điều khoản áp dụng):', '', { note: `Đưa ${formatMoney(report.nonDeductible)} vào chỉ tiêu [B4] của tờ khai quyết toán năm ${report.year}. Không tạo bút toán.` })
    if (legalBasis) run(async () => { await post('/assets/tax-depreciation/adjustment', { fiscalYearId: report.fiscalYearId, legalBasis, fingerprint: report.fingerprint }); setInfo(`Đã đưa vào [B4] năm ${report.year}.`); await load(() => get<Report>(`/assets/tax-depreciation?from=${from}&to=${to}`)) }, { exclusive: true })
  }
  return <section className="panel" data-section="tax-dep" aria-label="Khấu hao tính thuế">
    <div className="toolbar"><h3>Khấu hao tính thuế TNDN</h3>
      <label>Khoảng <select aria-label="Khoảng khấu hao tính thuế" value={key} onChange={e => { setInfo(''); setRange(e.target.value) }}>{years.map(y => <option key={y.id} value={`${y.from}|${y.to}`}>Cả năm {formatDate(y.from)} đến {formatDate(y.to)}</option>)}{[...periods].sort((a, b) => b.startDate.localeCompare(a.startDate)).map(p => <option key={p.id} value={`${p.startDate}|${p.endDate}`}>Kỳ {formatMonth(p.startDate)}</option>)}</select></label>
      <ExportButton disabled={!report} fileName={`Khau_hao_tinh_thue_${from}_${to}`} sheet="Khấu hao tính thuế" title="Khấu hao kế toán và khấu hao được trừ" subtitle={from ? `Từ ${formatDate(from)} đến ${formatDate(to)}` : ''}
        columns={[{ header: 'Mã' }, { header: 'Tên', width: 30 }, { header: 'Nguyên giá', numeric: true }, { header: 'Nguyên giá tối đa', numeric: true }, { header: 'Số tháng tối thiểu', numeric: true }, { header: 'Khấu hao kế toán', numeric: true }, { header: 'Được trừ', numeric: true }, { header: 'Không được trừ', numeric: true }, { header: 'Lý do', width: 40 }]}
        rows={(report?.rows ?? []).map(r => [r.code, r.name, r.originalCost, r.taxOriginalCostCap, r.taxUsefulLifeMonths == null ? null : String(r.taxUsefulLifeMonths), r.booked, r.deductible, r.nonDeductible, r.reason])} />
      {report?.fiscalYearId && report.nonDeductible !== '0' && !report.adjustmentId && (hasPermission('tax.prepare') || hasPermission('config.manage')) && <button className="primary" disabled={busy} onClick={send}>Đưa vào [B4] quyết toán {report.year}</button>}</div>
    <p className="muted">Mức nguyên giá tối đa và số tháng tối thiểu khai ở từng thẻ, mục Thông tin ghi sổ. Khấu hao kế toán không đổi.</p>
    <ErrorBox error={error} />{info && !error && <div className="msg ok">{info}</div>}
    {report?.notes.map(n => <div key={n} className="msg">{n}</div>)}
    {report?.adjustmentId && <div className={`msg ${report.adjustmentAmount === report.nonDeductible ? 'ok' : 'error'}`}>[B4] năm {report.year} đang có {formatMoney(report.adjustmentAmount)} từ bảng này{report.adjustmentAmount === report.nonDeductible ? '.' : `, khác số hiện tại ${formatMoney(report.nonDeductible)}. Hủy khoản điều chỉnh ở Hồ sơ thuế rồi đưa lại.`}</div>}
    {report && <div className="scroll"><table className="grid"><thead><tr><th>Mã</th><th>Tên</th><th className="num">Nguyên giá</th><th className="num">Nguyên giá tối đa</th><th className="num">Tháng tối thiểu</th><th className="num">Khấu hao kế toán</th><th className="num">Được trừ</th><th className="num">Không được trừ</th><th>Lý do</th></tr></thead>
      <tbody>{report.rows.map(r => <tr key={r.assetId}><td>{r.code}</td><td>{r.name}</td><td className="num">{formatMoney(r.originalCost)}</td><td className="num">{formatMoney(r.taxOriginalCostCap)}</td><td className="num">{r.taxUsefulLifeMonths ?? ''}</td><td className="num">{formatMoney(r.booked)}</td><td className="num">{formatMoney(r.deductible)}</td><td className="num">{formatMoney(r.nonDeductible)}</td><td style={{ whiteSpace: 'normal' }}>{r.reason}</td></tr>)}
        {report.rows.length === 0 && <tr><td colSpan={9} className="muted">Chưa có khấu hao tài sản cố định đã ghi sổ trong khoảng này.</td></tr>}
        {report.rows.length > 0 && <tr><td colSpan={5}><b>Cộng</b></td><td className="num"><b>{formatMoney(report.booked)}</b></td><td className="num"><b>{formatMoney(report.deductible)}</b></td><td className="num"><b>{formatMoney(report.nonDeductible)}</b></td><td /></tr>}</tbody></table></div>}
  </section>
}
