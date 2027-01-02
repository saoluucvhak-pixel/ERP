import { useFresh } from './fresh'
import { ExportButton } from './common'
import { choices } from './active'
import { Suspense, lazy, useCallback, useEffect, useState } from 'react'
import { get, post, session, type Period } from './api'
import { askText } from './ask'
import { AccountSelect, ErrorBox } from './common'
import { loadPart } from './loadpart'
import { navStore } from './nav'
import { useAction, useCatalog } from './hooks'
import { addMoney, formatDate, formatMoney, formatMonth, parseMoney } from './money'
import { MoneyInput } from './MoneyInput'
import { ItemSelect } from './ItemSelect'
import { readCapacity } from './capacity'
import { QtyInput } from './QtyInput'

const OverheadAllocationPanel = lazy(() => loadPart(import('./OverheadAllocation')).then(m => ({ default: m.OverheadAllocationPanel })))

interface CostObject { id: string; code: string; name: string; itemId: string; wipAccountId: string; plannedUnitCost: string; isActive: boolean }
interface Item { id: string; code: string; name: string; unit: string }
interface Preview {
  wipBalanceBefore: string; provisionalValue: string; closingWip: string; outputQuantity: string; actualCost: string; unitCost: string; difference: string
  receipts: { documentId: string; documentNumber: string; lineNo: number; date: string; quantity: string; value: string; target: string; adjustment: string }[]
  overhead: { fixedOverhead: string; capacityPercent: string; normalOutput: string | null; unabsorbed: string } | null; suggestedFixedOverhead: string
  sources: { kind: SourceKind; voucherId: string | null; voucherNumber: string | null; date: string | null; description: string; amount: string }[]
  warnings: string[]; fingerprint: string
}
type SourceKind = 'Opening' | 'Material' | 'MaterialReturn' | 'Depreciation' | 'OtherCost' | 'OtherCredit' | 'Output' | 'PriorCosting' | 'Transfer' | 'IdleOverhead' | 'ScrapRecovery'
const SOURCE_VI: Record<SourceKind, string> = { Opening: 'Dở dang đầu kỳ', Material: 'Xuất vật tư', MaterialReturn: 'Trả lại vật tư', Depreciation: 'Khấu hao, phân bổ', OtherCost: 'Chi phí khác (lương, chi phí chung)', OtherCredit: 'Ghi giảm chi phí, thu hồi', Output: 'Thành phẩm đã nhập kho', PriorCosting: 'Bút toán tính giá thành', Transfer: 'Chuyển từ tài khoản tập hợp chi phí', IdleOverhead: 'Dưới công suất, vào thẳng giá vốn', ScrapRecovery: 'Phế liệu thu hồi nhập kho' }
interface Run { id: string; costObjectId: string; periodStart: string; outputQuantity: string; actualCost: string; unitCost: string; closingWip: string; difference: string; capacityPercent: string | null; unabsorbedOverhead: string; status: 'Active' | 'Reversed' }

export function PeriodCostingView() {
  const { accounts } = useCatalog()
  const [objects, setObjects] = useState<CostObject[]>([])
  const [items, setItems] = useState<Item[]>([])
  const [periods, setPeriods] = useState<Period[]>([])
  const [runs, setRuns] = useState<Run[]>([])
  const [form, setForm] = useState({ code: '', name: '', itemId: '', wipAccountId: '', plannedUnitCost: '' })
  const [pick, setPick] = useState({ costObjectId: '', periodId: navStore.intent?.periodId ?? '', closingWip: '0', note: '', basis: 'percent' as 'percent' | 'output', capacity: '100', fixed: '' })
  const { value: preview, ready: previewReady, load: fetchPreview, clear: clearPreview } = useFresh<Preview>(JSON.stringify([session.companyId, session.userId, pick.costObjectId, pick.periodId, pick.closingWip, pick.basis, pick.capacity, pick.fixed]))
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()

  const load = useCallback(() => run(async () => {
    setObjects(await get<CostObject[]>('/production/cost-objects'))
    setItems(await get<Item[]>('/items'))
    setPeriods(await get<Period[]>('/periods'))
    setRuns(await get<Run[]>('/production/cost-runs'))
  }), [run])
  useEffect(() => { load() }, [load])

  const body = () => {
    const w = parseMoney(pick.closingWip)
    if (w == null) throw new Error('Chi phí dở dang cuối kỳ không hợp lệ.')
    return { costObjectId: pick.costObjectId, periodId: pick.periodId, closingWip: w, note: pick.note, capacity: readCapacity(pick.basis, pick.capacity, pick.fixed) }
  }
  const idle = !!preview?.overhead && preview.overhead.unabsorbed !== '0'
  const objName = (id: string) => objects.find(o => o.id === id)?.code ?? ''
  const latest = (r: Run) => !runs.some(x => x.costObjectId === r.costObjectId && x.status === 'Active' && x.periodStart > r.periodStart)

  return (
    <>
      <div className="toolbar"><h2>Giá thành sản xuất</h2><button onClick={() => load()}>Tải lại</button></div>
      <p className="muted">Chi phí tập hợp vào TK dở dang của từng đối tượng (xuất nguyên liệu đối ứng TK dở dang; chi phí ghi ở 621, 622, 627 thì chuyển sang TK dở dang ở Kỳ kế toán, Xem trước kết chuyển, trước khi tính giá thành). Thành phẩm nhập kho trong kỳ theo giá kế hoạch (phiếu nhập đối ứng TK dở dang). Cuối kỳ nhập dở dang cuối kỳ (cách đánh giá do kế toán trưởng quyết định) → giá thành thực tế; chênh lệch so với giá kế hoạch: phần còn tồn vào tồn kho, phần đã xuất vào giá vốn.</p>
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok">{info}</div>}

      <section className="panel">
        <h3>Đối tượng tính giá thành</h3>
        <table className="grid"><thead><tr><th>Mã</th><th>Tên</th><th>Thành phẩm</th><th>TK dở dang</th><th className="num">Giá kế hoạch / đơn vị</th></tr></thead>
          <tbody>{objects.map(o => <tr key={o.id}><td>{o.code}</td><td>{o.name}</td><td>{items.find(i => i.id === o.itemId)?.code}</td>
            <td>{accounts.find(a => a.id === o.wipAccountId)?.code}</td><td className="num">{formatMoney(o.plannedUnitCost)}</td></tr>)}</tbody></table>
        <div className="form-row" style={{ marginTop: 8 }}>
          <label>Mã <input value={form.code} onChange={e => setForm(f => ({ ...f, code: e.target.value }))} /></label>
          <label>Tên <input value={form.name} onChange={e => setForm(f => ({ ...f, name: e.target.value }))} /></label>
          <label>Thành phẩm <ItemSelect ariaLabel="Thành phẩm" items={choices(items, form.itemId)} value={form.itemId} onChange={itemId => setForm(f => ({ ...f, itemId }))} /></label>
          <label>TK dở dang <AccountSelect accounts={accounts} value={form.wipAccountId} onChange={v => setForm(f => ({ ...f, wipAccountId: v }))}
            filter={a => a.cashKind === 'None' && a.openItemNature === 'None'} ariaLabel="TK dở dang" /></label>
          <label>Giá kế hoạch / đơn vị <MoneyInput value={form.plannedUnitCost} onChange={e => setForm(f => ({ ...f, plannedUnitCost: e.target.value }))} /></label>
          <button disabled={busy || !form.code || !form.itemId || !form.wipAccountId} onClick={() => run(async () => {
            const planned = parseMoney(form.plannedUnitCost || '0'); if (planned == null) throw new Error('Giá kế hoạch không hợp lệ.')
            await post('/production/cost-objects', { ...form, plannedUnitCost: planned }); setForm({ code: '', name: '', itemId: '', wipAccountId: '', plannedUnitCost: '' }); await load()
          })}>Thêm đối tượng</button>
        </div>
      </section>

      {objects.length > 1 ? <Suspense fallback={null}><OverheadAllocationPanel periods={periods} /></Suspense>
        : <section className="panel" data-section="overhead"><h3>Phân bổ chi phí sản xuất chung cho nhiều sản phẩm</h3><p className="muted">Dùng khi có từ hai đối tượng tính giá thành trở lên. Khai thêm đối tượng ở trên thì phần này mở ra để chọn cách chia.</p></section>}

      <section className="panel">
        <h3>Tính giá thành cuối kỳ</h3>
        <div className="form-row">
          <label>Đối tượng <select value={pick.costObjectId} onChange={e => { setPick(p => ({ ...p, costObjectId: e.target.value })) }}><option value="">— chọn —</option>
            {objects.map(o => <option key={o.id} value={o.id}>{o.code} – {o.name}</option>)}</select></label>
          <label>Kỳ <select value={pick.periodId} onChange={e => { setPick(p => ({ ...p, periodId: e.target.value })) }}><option value="">— chọn —</option>
            {periods.filter(p => p.status === 'Open').map(p => <option key={p.id} value={p.id}>{formatMonth(p.startDate)}</option>)}</select></label>
          <label>Dở dang cuối kỳ <MoneyInput value={pick.closingWip} onChange={e => { setPick(p => ({ ...p, closingWip: e.target.value })) }} /></label>
          <label>Công suất theo <select value={pick.basis} onChange={e => { setPick(p => ({ ...p, basis: e.target.value as typeof p.basis, capacity: e.target.value === 'percent' ? '100' : '' })) }}>
            <option value="percent">Tỷ lệ thực tế (%)</option><option value="output">Sản lượng bình thường</option></select></label>
          <label title="100% là đủ công suất: phân bổ hết. Dưới 100% thì phần chi phí chung cố định không phân bổ vào thẳng giá vốn.">{pick.basis === 'percent' ? 'Công suất thực tế (%)' : 'Sản lượng ở công suất bình thường'} <QtyInput className="num" value={pick.capacity} onChange={e => { setPick(p => ({ ...p, capacity: e.target.value })) }} /></label>
          <label>Chi phí chung cố định trong kỳ <MoneyInput value={pick.fixed} onChange={e => { setPick(p => ({ ...p, fixed: e.target.value })) }} placeholder="chỉ cần khi dưới công suất" /></label>
          <label>Căn cứ đánh giá dở dang <input value={pick.note} onChange={e => setPick(p => ({ ...p, note: e.target.value }))} placeholder="Biên bản kiểm kê dở dang…" /></label>
          <button disabled={busy || !pick.costObjectId || !pick.periodId} onClick={() => run(async () => fetchPreview(() => post<Preview>('/production/cost-runs/preview', body())))}>Xem trước</button>
          <button className="primary" disabled={busy || !previewReady} onClick={() => run(async () => {
            await post('/production/cost-runs', { ...body(), fingerprint: preview?.fingerprint }).catch(e => { clearPreview(); throw e }); clearPreview(); setInfo('Đã tính giá thành và ghi sổ.'); await load()
          })}>Tính giá thành</button>
        </div>
        {previewReady && preview && <>
          <ExportButton showCurrency fileName="Gia_thanh_ky" sheet="Giá thành kỳ" title="Bảng tính giá thành"
            subtitle={objName(pick.costObjectId) + ' · ' + periods.find(p => p.id === pick.periodId)?.startDate + ' · Xem trước'} warnings={preview.warnings}
            columns={[{ header: 'Khoản mục' }, { header: 'Giá trị', numeric: true }]}
            rows={[['Dư trước khi tính', preview.wipBalanceBefore], ['Dở dang cuối kỳ', preview.closingWip], ['Định phí không hấp thụ', preview.overhead?.unabsorbed ?? '0'], ['Sản lượng', preview.outputQuantity], ['Tổng giá thành', preview.actualCost], ['Giá thành đơn vị', preview.unitCost], ['Chênh lệch', preview.difference]]}
            sections={[{ name: 'Nguồn chi phí', columns: [{ header: 'Chứng từ' }, { header: 'Ngày' }, { header: 'Diễn giải' }, { header: 'Số tiền', numeric: true }],
              rows: preview.sources.map(x => [x.voucherNumber, x.date, x.description, x.amount]) },
            { name: 'Nhập thành phẩm', columns: [{ header: 'Phiếu' }, { header: 'Ngày' }, { header: 'Tạm tính', numeric: true }, { header: 'Thực tế', numeric: true }, { header: 'Điều chỉnh', numeric: true }],
              rows: preview.receipts.map(r => [r.documentNumber, r.date, r.value, r.target, r.adjustment]) }]} />
          <table className="grid"><tbody>
            <tr><td>Số dư TK dở dang cuối kỳ (trước khi tính)</td><td className="num">{formatMoney(preview.wipBalanceBefore)}</td></tr>
            <tr><td>Giá trị thành phẩm đã nhập theo giá kế hoạch</td><td className="num">{formatMoney(preview.provisionalValue)}</td></tr>
            <tr><td>Dở dang cuối kỳ</td><td className="num">{formatMoney(preview.closingWip)}</td></tr>
            {idle && <tr><td>Chi phí chung cố định không phân bổ (công suất {formatMoney(preview.overhead!.capacityPercent)}% của {formatMoney(preview.overhead!.fixedOverhead)}), vào thẳng giá vốn</td><td className="num">{formatMoney(preview.overhead!.unabsorbed)}</td></tr>}
            <tr><td><strong>Tổng giá thành thực tế</strong> · sản lượng {formatMoney(preview.outputQuantity)}</td><td className="num"><strong>{formatMoney(preview.actualCost)}</strong></td></tr>
            <tr><td>Giá thành đơn vị</td><td className="num">{formatMoney(preview.unitCost)}</td></tr>
            <tr><td>Chênh lệch so với giá kế hoạch (chia cho từng phiếu nhập ở bảng dưới)</td><td className="num">{formatMoney(preview.difference)}</td></tr>
          </tbody></table>
          {preview.suggestedFixedOverhead !== '0' && !preview.overhead && <div className="msg">Chi phí chung cố định đã chuyển trong kỳ: {formatMoney(preview.suggestedFixedOverhead)}. Nếu chạy dưới công suất, <button className="link" onClick={() => { setPick(p => ({ ...p, fixed: formatMoney(preview.suggestedFixedOverhead) })); clearPreview() }}>dùng số này</button>, nhập công suất rồi xem trước lại.</div>}
          {preview.warnings.map(w => <div key={w} className={/^Chưa chạy khấu hao/.test(w) ? 'msg error' : 'msg'}>{w}</div>)}
          <h4>Nguồn chi phí của tài khoản dở dang</h4>
          <div className="scroll"><table className="grid"><thead><tr><th>Loại</th><th>Chứng từ</th><th>Ngày</th><th>Diễn giải</th><th className="num">Số tiền</th></tr></thead>
            <tbody>{preview.sources.filter(x => x.kind !== 'IdleOverhead').map((x, i) => <tr key={i}><td>{SOURCE_VI[x.kind]}</td><td>{x.voucherNumber}</td><td>{x.date ? formatDate(x.date) : ''}</td><td style={{ whiteSpace: 'normal' }}>{x.description}</td><td className="num">{formatMoney(x.amount)}</td></tr>)}
              <tr><td colSpan={4}><strong>Số dư trước khi tính</strong></td><td className="num"><strong>{formatMoney(preview.wipBalanceBefore)}</strong></td></tr>
              {preview.sources.filter(x => x.kind === 'IdleOverhead').map(x => <tr key={x.kind}><td>{SOURCE_VI[x.kind]}</td><td /><td>{x.date ? formatDate(x.date) : ''}</td><td style={{ whiteSpace: 'normal' }}>{x.description}</td><td className="num">{formatMoney(x.amount)}</td></tr>)}
              {idle && <tr><td colSpan={4}><strong>Số dư sau khi tách</strong></td><td className="num"><strong>{formatMoney(addMoney(preview.sources.map(x => x.amount)))}</strong></td></tr>}</tbody></table></div>
          <h4>Giá trị từng phiếu nhập</h4>
          <div className="scroll"><table className="grid"><thead><tr><th>Phiếu nhập thành phẩm</th><th>Ngày</th><th className="num">Số lượng</th><th className="num">Đang ghi</th><th className="num">Sau khi tính</th><th className="num">Điều chỉnh</th></tr></thead>
            <tbody>{preview.receipts.map(r => <tr key={`${r.documentId}|${r.lineNo}`}><td>{r.documentNumber}</td><td>{formatDate(r.date)}</td><td className="num">{formatMoney(r.quantity)}</td><td className="num">{formatMoney(r.value)}</td><td className="num">{formatMoney(r.target)}</td><td className="num">{formatMoney(r.adjustment)}</td></tr>)}</tbody></table></div>
        </>}
      </section>

      <section className="panel">
        <h3>Các lần tính giá thành</h3>
        <ExportButton showCurrency fileName="Lich_su_gia_thanh" sheet="Lịch sử giá thành" title="Các lần tính giá thành" subtitle="Số liệu từng lần tính, bao gồm lần đã hủy"
          columns={[{ header: 'Đối tượng' }, { header: 'Ngày đầu kỳ' }, { header: 'Trạng thái' }, { header: 'Sản lượng', numeric: true }, { header: 'Tổng giá thành', numeric: true }, { header: 'Đơn giá', numeric: true }, { header: 'Dở dang cuối', numeric: true }, { header: 'Chênh lệch', numeric: true }, { header: 'Định phí không hấp thụ', numeric: true }, { header: 'Công suất (%)', numeric: true }]}
          rows={runs.map(r => [objName(r.costObjectId), r.periodStart, r.status === 'Active' ? 'Hiệu lực' : 'Đã hủy', r.outputQuantity, r.actualCost, r.unitCost, r.closingWip, r.difference, r.unabsorbedOverhead, r.capacityPercent])} />
        <div className="scroll"><table className="grid"><thead><tr><th>Đối tượng</th><th>Kỳ</th><th className="num">Sản lượng</th><th className="num">Giá thành</th><th className="num">Đơn vị</th><th className="num">Dở dang cuối</th><th className="num">Dưới công suất</th><th>Trạng thái</th><th /></tr></thead>
          <tbody>{runs.map(r => <tr key={r.id}><td>{objName(r.costObjectId)}</td><td>{formatMonth(r.periodStart)}</td><td className="num">{formatMoney(r.outputQuantity)}</td>
            <td className="num">{formatMoney(r.actualCost)}</td><td className="num">{formatMoney(r.unitCost)}</td><td className="num">{formatMoney(r.closingWip)}</td><td className="num">{r.unabsorbedOverhead !== '0' && `${formatMoney(r.unabsorbedOverhead)} (${formatMoney(r.capacityPercent ?? '')}%)`}</td>
            <td>{r.status === 'Active' ? 'Hiệu lực' : 'Đã hủy'}</td>
            <td>{r.status === 'Active' && latest(r) && <button disabled={busy} onClick={async () => {
              const reason = await askText('Lý do hủy tính giá thành:')
              if (reason) run(async () => { await post(`/production/cost-runs/${r.id}/reverse`, { reason }); setInfo('Đã hủy lần tính giá thành.'); await load() })
            }}>Hủy</button>}</td></tr>)}</tbody></table></div>
      </section>
    </>
  )
}
