import { ExportButton } from './common'
import { navStore } from './nav'
import type { NavIntent } from './navIntents'
import { gapText, incomeRows, monthLabels, partialNote, type Figure, type OverviewData } from './overviewdata'
import { BarChart, Donut, Legend, LineChart } from './charts'
import { CHART_COLORS } from './chartcolors'
import { addMoney, formatDate, formatMoney } from './money'

export interface AgingLite { nature: string; data: { rows: { notDue: string; dueToday: string; noDueDate: string; buckets: string[]; unappliedCredits?: string; net?: string }[] } }

const mil = (v: string) => Number(v) / 1_000_000
const milOrGap = (v: string | null) => (v === null ? null : mil(v))
const milText = (v: string) => mil(v).toLocaleString('vi-VN', { maximumFractionDigits: 2 })
const sum = (vals: string[]) => addMoney(vals)

function Num({ label, value, go, kind, danger, intent }: { label: string; value: string; go?: string; kind?: 'Sales' | 'Purchase'; danger?: boolean; intent?: NavIntent }) {
  return <div className="ov-row" style={{ cursor: go ? 'pointer' : undefined }} onClick={() => go && navStore.go?.(go, kind, intent)}><span>{label}</span><b style={{ color: danger ? 'var(--danger)' : 'var(--accent)' }}>{milText(value)}</b></div>
}
/** Số cộng của kỳ. Chưa đủ thì ghi "chưa đủ số" và tổng tạm có nhãn, không đưa tổng tạm lên như số chính thức. */
function Sum({ f }: { f: Figure }) {
  if (f.total !== null) return <>{Number(f.total) < 0 ? `(${milText(f.total.replace('-', ''))})` : milText(f.total)}</>
  return <span className="muted" title={partialNote(f)} style={{ fontWeight: 400, fontSize: 13 }}>chưa đủ số{f.known !== '0' && <> · tạm {milText(f.known)}</>}</span>
}
function FigureRow({ label, f, onOpen }: { label: string; f: Figure; onOpen: () => void }) {
  return <div className="ov-row" style={{ cursor: 'pointer' }} onClick={onOpen}><span>{label}</span><b style={{ color: Number(f.total) < 0 ? 'var(--danger)' : 'var(--accent)' }}><Sum f={f} /></b></div>
}
function Card({ title, right, children, grow }: { title: string; right?: React.ReactNode; children: React.ReactNode; grow?: number }) {
  return <section className="ov-card" style={{ flex: `${grow ?? 1} 1 340px` }}><div className="ov-head"><h3>{title}</h3>{right}</div>{children}</section>
}

/** Các thẻ tổng quan kiểu MISA. Đơn vị Triệu đồng; số đầy đủ xem ở các màn chi tiết. */
/** `aging` null: tuổi nợ chưa tải, lỗi hoặc thiếu quyền, lý do ở `agingNote`; thẻ công nợ theo hạn không hiện số 0 thay cho số chưa có. `vatNote` là lý do khi chưa có số thuế GTGT. */
export function OverviewCards({ data, aging, agingNote, vat, vatNote }: { data: OverviewData | null; aging: AgingLite[] | null; agingNote?: string | null; vat: string | null; vatNote?: string | null }) {
  if (!data) return <p className="muted">Đang tải số liệu tổng quan…</p>
  const { totals } = data
  const range = `${formatDate(data.from)} – ${formatDate(data.asOf)}`
  const unit = <span className="muted">{range} · Đvt: Triệu đồng</span>
  const gaps = data.income.filter(m => m.state !== 'Complete')
  // Mở báo cáo và danh sách đúng khoảng ngày đang xem.
  const openIncome = () => navStore.go?.('reports', undefined, data.incomeDefinitionId ? { report: { definitionId: data.incomeDefinitionId, from: data.from, to: data.asOf } } : undefined)
  const list = { from: data.from, to: data.asOf }
  const totalCashIn = sum(data.cashFlow.map(c => c.inflow)); const totalCashOut = sum(data.cashFlow.map(c => c.outflow))
  const costReady = data.costBreakdown.every(c => c.amount.total !== null)
  const costParts = data.costBreakdown.map((c, i) => ({ name: c.name, value: mil(c.amount.total ?? c.amount.known), color: CHART_COLORS[i % CHART_COLORS.length], partial: c.amount.total === null }))
  const debt = (n: 'Receivable' | 'Payable') => {
    const rows = (aging ?? []).filter(x => x.nature === n).flatMap(x => x.data.rows)
    const late = sum(rows.flatMap(r => r.buckets)); const inTerm = sum(rows.flatMap(r => [r.notDue, r.dueToday])); const undated = sum(rows.map(r => r.noDueDate)); const total = sum([late, inTerm, undated])
    const credits = sum(rows.map(r => r.unappliedCredits ?? '0'))
    return { late, undated, inTerm, total, credits, net: sum(rows.map(r => r.net ?? '0')), pct: Number(total) === 0 ? 0 : Math.min(100, Math.round((Number(late) / Number(total)) * 100)) }
  }
  return (
    <>
      {gaps.length > 0 && <div className="msg error" role="status">Doanh thu, chi phí, lợi nhuận của kỳ {range} chưa đủ số: {gapText(gaps)}. Nạp hoặc sửa mẫu ở Tổng hợp → Báo cáo theo mẫu; không cần nhập lại số. <button className="link" style={{ color: 'var(--accent)' }} onClick={openIncome}>Mở Báo cáo theo mẫu</button></div>}
      {data.hasIncomeTemplate && !data.incomeTemplateVerified && <p className="muted">Doanh thu, chi phí, lợi nhuận lấy từ mẫu {data.incomeForm} chưa xác minh — chỉ để tham khảo.</p>}
      <div className="ov-grid">
        <Card title="Tình hình tài chính" grow={2} right={<span className="muted">Đvt: Triệu đồng</span>}>
          <div className="ov-two">
            <div>
              <div className="ov-sum" onClick={() => navStore.go?.('ledger')}><span>TỔNG TIỀN</span><b>{milText(data.cash)}</b></div>
              <div className="ov-sub"><Num label="Tiền mặt" value={data.cashOnHand} go="ledger" /><Num label="Tiền gửi" value={data.bank} go="ledger" /></div>
              <Num label="Phải thu" value={data.receivable} go="arap" kind="Sales" intent={{ list: { to: data.asOf } }} />
              <Num label="Phải trả" value={data.payable} go="arap" kind="Purchase" intent={{ list: { to: data.asOf } }} />
            </div>
            <div>
              <FigureRow label="Tổng thu nhập" f={totals.revenue} onOpen={openIncome} />
              <FigureRow label="Chi phí" f={totals.cost} onOpen={openIncome} />
              <FigureRow label="Lãi gộp" f={totals.grossProfit} onOpen={openIncome} />
              <FigureRow label="Lợi nhuận" f={totals.profit} onOpen={openIncome} />
              <Num label="Hàng tồn kho" value={data.inventory} go="stock" intent={{ stockTab: 'summary', list }} />
              {vat != null ? <Num label="Thuế GTGT phát sinh tháng này (dự thảo)" value={vat} go="vat" /> : <div className="ov-row"><span>Thuế GTGT phát sinh tháng này</span><b className="muted" title={vatNote ?? undefined}>{vatNote ? '—' : 'chưa đủ dữ liệu'}</b></div>}
            </div>
          </div>
          <div className="muted ov-foot">Số dư đến {formatDate(data.asOf)}. Thu nhập, chi phí, lợi nhuận: {range}. Tổng thu nhập gồm doanh thu thuần, doanh thu tài chính và thu nhập khác.</div>
        </Card>
        {(['Receivable', 'Payable'] as const).map(n => { const d = debt(n); return (
          <Card key={n} title={n === 'Receivable' ? 'Nợ phải thu theo hạn nợ' : 'Nợ phải trả theo hạn nợ'} right={<span className="muted">đến {formatDate(data.asOf)}</span>}>
            {aging == null ? <p className="muted" role="status">{agingNote ?? 'Đang tải tuổi nợ…'}</p> : <>
            <div className="muted">Tổng</div><div className="ov-big">{milText(d.total)} <small>Triệu đồng</small></div>
            <div className="ov-two" style={{ marginTop: 8 }}><div><div className="muted">Quá hạn</div><b style={{ color: 'var(--warn)' }}>{milText(d.late)}</b></div><div style={{ textAlign: 'right' }}><div className="muted">Trong hạn</div><b>{milText(d.inTerm)}</b></div></div>
            {d.undated !== '0' && <div className="muted">Chưa có hạn thanh toán: <b>{milText(d.undated)}</b></div>}
            {d.credits !== '0' && <div className="muted">Trả trước chưa đối trừ: <b>{milText(d.credits)}</b>, sau đối trừ <b>{milText(d.net)}</b></div>}
            <div className="debt-bar" aria-label={`Quá hạn ${d.pct}%`}><div style={{ width: `${d.pct}%` }} /></div></>}
          </Card>) })}
      </div>

      <div className="ov-grid">
        <Card title="Thu nhập, chi phí, lợi nhuận" grow={2} right={<span>{unit} <ExportButton fileName={`Ket_qua_theo_thang_${data.from}_${data.asOf}`} sheet="Theo tháng" title="Thu nhập, chi phí, lợi nhuận theo tháng" subtitle={`${range}${data.incomeComplete ? '' : ' · CHƯA ĐỦ SỐ'}`}
          columns={[{ header: 'Tháng', width: 20 }, { header: 'Tổng thu nhập', numeric: true }, { header: 'Doanh thu thuần', numeric: true }, { header: 'Chi phí', numeric: true }, { header: 'Lãi gộp', numeric: true }, { header: 'Lợi nhuận', numeric: true }, { header: 'Ghi chú', width: 44 }]} rows={incomeRows(data)} /></span>}>
          <div className="ov-totals"><div><span className="muted">TỔNG THU NHẬP</span><b style={{ color: 'var(--accent)' }}><Sum f={totals.revenue} /></b></div>
            <div><span className="muted">CHI PHÍ</span><b><Sum f={totals.cost} /></b></div>
            <div><span className="muted">LỢI NHUẬN</span><b style={{ color: Number(totals.profit.total) < 0 ? 'var(--danger)' : undefined }}><Sum f={totals.profit} /></b></div></div>
          <BarChart label="Thu nhập, chi phí, lợi nhuận theo tháng" labels={monthLabels(data.income)}
            series={[{ name: 'Tổng thu nhập', color: CHART_COLORS[0], values: data.income.map(i => milOrGap(i.revenue)) }, { name: 'Chi phí', color: CHART_COLORS[3], values: data.income.map(i => milOrGap(i.cost)) }, { name: 'Lợi nhuận', color: CHART_COLORS[1], values: data.income.map(i => milOrGap(i.profit)) }]} />
          <Legend items={[{ name: 'Tổng thu nhập', color: CHART_COLORS[0] }, { name: 'Chi phí', color: CHART_COLORS[3] }, { name: 'Lợi nhuận', color: CHART_COLORS[1] }]} />
        </Card>
        <Card title="Hàng hóa tồn kho" right={<span className="muted">Đvt: Triệu đồng</span>}>
          <div className="muted">Tổng cộng</div><div className="ov-big">{milText(data.inventory)} <small>Triệu đồng</small></div>
          <table className="grid"><thead><tr><th>Tên</th><th className="num">Số lượng</th><th className="num">Giá trị</th></tr></thead>
            <tbody>{data.inventoryTop.map((i, k) => <tr key={i.code}><td><span className="dot" style={{ background: CHART_COLORS[k % CHART_COLORS.length] }} />{i.name}</td><td className="num">{formatMoney(i.quantity)}</td><td className="num">{formatMoney(i.value)}</td></tr>)}
              {data.inventoryTop.length === 0 && <tr><td colSpan={3} className="muted">Chưa có tồn kho.</td></tr>}</tbody></table>
          <div style={{ textAlign: 'right' }}><button className="link" style={{ color: 'var(--accent)' }} onClick={() => navStore.go?.('stock', undefined, { stockTab: 'summary', list })}>Xem thêm</button></div>
        </Card>
      </div>

      <div className="ov-grid">
        <Card title="Doanh thu thuần" grow={2} right={unit}>
          <div className="ov-big"><Sum f={totals.netSales} /> {totals.netSales.total !== null && <small>Triệu đồng</small>}</div>
          <LineChart label="Doanh thu thuần theo tháng" labels={monthLabels(data.income)} series={[{ name: 'Doanh thu thuần', color: CHART_COLORS[0], values: data.income.map(i => milOrGap(i.netSales)) }]} />
        </Card>
        <Card title="Mặt hàng bán chạy" right={<span className="muted">{range}</span>}>
          <table className="grid"><thead><tr><th>Tên</th><th className="num">Số lượng</th><th className="num">Giá trị</th></tr></thead>
            <tbody>{data.bestSellers.map((i, k) => <tr key={i.code}><td><span className="dot" style={{ background: CHART_COLORS[k % CHART_COLORS.length] }} />{i.name}</td><td className="num">{formatMoney(i.quantity)}</td><td className="num">{formatMoney(i.value)}</td></tr>)}
              {data.bestSellers.length === 0 && <tr><td colSpan={3} className="muted">Chưa có hóa đơn bán trong kỳ.</td></tr>}</tbody></table>
          <div style={{ textAlign: 'right' }}><button className="link" style={{ color: 'var(--accent)' }} onClick={() => navStore.go?.('revenue', 'Sales', { list })}>Xem thêm</button></div>
        </Card>
      </div>

      <div className="ov-grid">
        <Card title="Dòng tiền" grow={2} right={unit}>
          <div className="ov-totals"><div><span className="muted">THU</span><b style={{ color: CHART_COLORS[0] }}>{milText(totalCashIn)}</b></div><div><span className="muted">CHI</span><b>{milText(totalCashOut)}</b></div><div><span className="muted">TỒN</span><b style={{ color: CHART_COLORS[1] }}>{milText(data.cash)}</b></div></div>
          <LineChart label="Dòng tiền theo tháng" labels={monthLabels(data.cashFlow)} series={[{ name: 'Thu', color: CHART_COLORS[0], values: data.cashFlow.map(c => mil(c.inflow)) }, { name: 'Chi', color: '#9aa5b4', values: data.cashFlow.map(c => mil(c.outflow)) }, { name: 'Tồn', color: CHART_COLORS[1], values: data.cashFlow.map(c => mil(c.closing)) }]} />
          <Legend items={[{ name: 'Thu', color: CHART_COLORS[0] }, { name: 'Chi', color: '#9aa5b4' }, { name: 'Tồn', color: CHART_COLORS[1] }]} />
        </Card>
        <Card title="Chi phí" right={unit}>
          <div className="ov-big"><Sum f={totals.cost} /> {totals.cost.total !== null && <small>Triệu đồng</small>}</div>
          {costReady ? <div style={{ display: 'flex', justifyContent: 'center' }}><Donut label="Cơ cấu chi phí" parts={costParts} /></div> : <p className="muted">Chưa vẽ cơ cấu chi phí vì còn khoản chưa đủ số.</p>}
          <Legend items={costParts.map(p => ({ name: `${p.name} (${p.value.toLocaleString('vi-VN', { maximumFractionDigits: 2 })}${p.partial ? ', tạm tính' : ''})`, color: p.color }))} />
          {costParts.length === 0 && <p className="muted" style={{ textAlign: 'center' }}>Chưa có chi phí trong kỳ.</p>}
        </Card>
      </div>
    </>
  )
}
