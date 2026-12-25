import { useCallback, useEffect, useState } from 'react'
import { get, post } from './api'
import { askText } from './ask'
import { confirmDiscard } from './unsaved'
import { ErrorBox, Modal } from './common'
import { useAction } from './hooks'
import { useFresh } from './fresh'
import { formatMoney, parseMoney } from './money'
import { hasPermission } from './perms'
import { QtyInput } from './QtyInput'
import { mayTax } from './taxlib'

interface Incentive { id: string; kind: string; unitName: string; condition: string; projectName: string | null; revenue: string; cost: string; taxableIncome: string; standardTax: string; incentiveRate: string; totalSaving: string; payable: string; otherProvince: boolean }
interface Unit { id: string; kind: string; name: string; province: string | null; cost: string; priorOverpaid: string; paidInYear: string }
interface Extras { incentives: Incentive[]; units: Unit[] }
const UNIT_KIND: Record<string, string> = { HeadOffice: 'Tỉnh nơi đóng trụ sở chính', Dependent: 'Đơn vị phụ thuộc, địa điểm kinh doanh', Hydropower: 'Nhà máy thủy điện nằm trên nhiều tỉnh' }

/** Dữ liệu cho phụ lục 03-3A (ưu đãi) và 03-8 (phân bổ). Không khai thì hồ sơ không có hai phụ lục này. */
export function CitExtras({ year }: { year: number }) {
  const [adding, setAdding] = useState<'incentives' | 'units' | null>(null)
  const { value, load } = useFresh<Extras>(String(year))
  const { busy, error, run } = useAction()
  const reload = useCallback(() => run(() => load(() => get(`/tax/cit/${year}/extras`))), [run, load, year])
  useEffect(() => { reload() }, [reload])
  const may = mayTax('tax.prepare', hasPermission)
  const cancel = async (kind: string, id: string) => { const reason = await askText('Lý do hủy'); if (reason) void run(async () => { await post(`/tax/cit/${kind}/${id}/void`, { reason }); await reload() }, { exclusive: true }) }
  return <><ErrorBox error={error} />
    <section className="panel" aria-label="Ưu đãi thuế"><div className="toolbar"><h3>Thu nhập được hưởng ưu đãi (phụ lục 03-3A)</h3>{may && <button disabled={busy} onClick={() => setAdding('incentives')}>Khai ưu đãi…</button>}</div>
      <p className="muted">Mức ưu đãi, thời gian và điều kiện do kế toán khai theo căn cứ pháp lý. Phần mềm chỉ tính các cột có công thức và không tự điền [C10] đến [C13] của tờ khai.</p>
      {value && value.incentives.length > 0 && <div className="scroll"><table className="grid"><thead><tr><th>Đơn vị, dự án</th><th>Điều kiện</th><th className="num">Doanh thu</th><th className="num">Chi phí</th><th className="num">Thu nhập tính thuế</th><th className="num">Thuế được ưu đãi</th><th className="num">Còn phải nộp</th><th /></tr></thead>
        <tbody>{value.incentives.map(x => <tr key={x.id}><td style={{ whiteSpace: 'normal' }}>{x.unitName}{x.projectName && ` – ${x.projectName}`}<div className="muted">{x.kind}{x.otherProvince ? ', khác tỉnh' : ''}</div></td><td style={{ whiteSpace: 'normal' }}>{x.condition}</td><td className="num">{formatMoney(x.revenue)}</td><td className="num">{formatMoney(x.cost)}</td>
          <td className="num">{formatMoney(x.taxableIncome)}</td><td className="num">{formatMoney(x.totalSaving)}</td><td className="num">{formatMoney(x.payable)}</td><td>{may && <button disabled={busy} onClick={() => cancel('incentive', x.id)}>Hủy dòng…</button>}</td></tr>)}</tbody></table></div>}</section>
    <section className="panel" aria-label="Phân bổ thuế"><div className="toolbar"><h3>Phân bổ thuế theo tỉnh (phụ lục 03-8)</h3>{may && <button disabled={busy} onClick={() => setAdding('units')}>Khai đơn vị…</button>}</div>
      <p className="muted">Chỉ khai khi công ty có đơn vị phụ thuộc hoặc địa điểm kinh doanh ở tỉnh khác thuộc diện phân bổ. Thuế chia theo tỷ lệ chi phí, không gồm chi phí của hoạt động được ưu đãi.</p>
      {value && value.units.length > 0 && <div className="scroll"><table className="grid"><thead><tr><th>Đơn vị</th><th>Loại</th><th>Tỉnh</th><th className="num">Chi phí</th><th className="num">Nộp thừa kỳ trước</th><th className="num">Đã tạm nộp</th><th /></tr></thead>
        <tbody>{value.units.map(x => <tr key={x.id}><td>{x.name}</td><td>{UNIT_KIND[x.kind]}</td><td>{x.province}</td><td className="num">{formatMoney(x.cost)}</td><td className="num">{formatMoney(x.priorOverpaid)}</td><td className="num">{formatMoney(x.paidInYear)}</td><td>{may && <button disabled={busy} onClick={() => cancel('unit', x.id)}>Hủy dòng…</button>}</td></tr>)}</tbody></table></div>}</section>
    {adding && <ExtraModal kind={adding} year={year} hasHead={!!value?.units.some(u => u.kind === 'HeadOffice')} onClose={() => setAdding(null)} onSaved={() => { setAdding(null); void reload() }} />}
  </>
}

type Field = [key: string, label: string, kind: 'text' | 'money' | 'rate' | 'year', required?: boolean]
const INCENTIVE: Field[] = [['kind', 'Loại ưu đãi', 'text', true], ['unitName', 'Tên đơn vị có ưu đãi', 'text', true], ['unitTaxCode', 'Mã số thuế, mã địa điểm', 'text'], ['taxAuthority', 'Cơ quan thuế quản lý', 'text'], ['condition', 'Điều kiện hưởng, căn cứ pháp lý', 'text', true],
  ['projectName', 'Tên dự án', 'text'], ['projectCode', 'Mã dự án', 'text'], ['field', 'Lĩnh vực hoạt động', 'text'], ['expansionCriteria', 'Tiêu chí dự án mở rộng', 'text'], ['rateYears', 'Ưu đãi thuế suất: số năm', 'year'], ['rateFrom', 'Ưu đãi thuế suất: từ năm', 'year'],
  ['reliefYears', 'Miễn giảm: số năm', 'year'], ['reliefFrom', 'Miễn giảm: từ năm', 'year'], ['revenue', 'Doanh thu tính thuế', 'money', true], ['cost', 'Chi phí tính thuế', 'money', true], ['exemptIncome', 'Thu nhập miễn thuế', 'money'], ['lossOffset', 'Chuyển lỗ, bù trừ lãi lỗ', 'money'],
  ['standardRate', 'Thuế suất phổ thông (%)', 'rate', true], ['incentiveRate', 'Thuế suất ưu đãi (%)', 'rate', true], ['reliefPercent', 'Tỷ lệ miễn, giảm (%); 100 là miễn', 'rate'], ['priorOverpaid', 'Nộp thừa kỳ trước (đơn vị khác tỉnh)', 'money'], ['paidInYear', 'Đã tạm nộp (đơn vị khác tỉnh)', 'money']]
const UNIT: Field[] = [['name', 'Tên đơn vị, địa điểm', 'text', true], ['taxCode', 'Mã số thuế, mã địa điểm', 'text'], ['ward', 'Xã, phường', 'text'], ['province', 'Tỉnh, thành phố', 'text', true], ['taxAuthority', 'Cơ quan thuế nhận phân bổ', 'text'], ['cost', 'Chi phí trong năm', 'money', true], ['priorOverpaid', 'Nộp thừa kỳ trước', 'money'], ['paidInYear', 'Đã tạm nộp trong năm', 'money']]

/** Giá trị gửi đi của một ô; undefined = ô gõ sai. */
function sent([, , kind, required]: Field, text: string): string | number | null | undefined {
  const v = text.trim()
  if (!v) return required ? undefined : kind === 'money' || kind === 'rate' ? '0' : null
  if (kind === 'text') return v
  if (kind === 'year') return /^\d{1,4}$/.test(v) ? Number(v) : undefined
  const m = parseMoney(v)
  if (kind === 'rate') return m && !m.startsWith('-') && Number(m) <= 100 ? m : undefined
  return m && !m.startsWith('-') && !m.includes('.') ? m : undefined
}

function ExtraModal({ kind, year, hasHead, onClose, onSaved }: { kind: 'incentives' | 'units'; year: number; hasHead: boolean; onClose: () => void; onSaved: () => void }) {
  const [values, setValues] = useState<Record<string, string>>({}), [other, setOther] = useState(false), [unitKind, setUnitKind] = useState(hasHead ? 'Dependent' : 'HeadOffice')
  const { busy, error, run } = useAction()
  const fields = kind === 'incentives' ? INCENTIVE : UNIT
  const body = Object.fromEntries(fields.map(f => [f[0], sent(f, values[f[0]] ?? '')]))
  const wrong = fields.filter(f => body[f[0]] === undefined && (values[f[0]] ?? '').trim())
  const ready = fields.every(f => body[f[0]] !== undefined)
  const close = async () => { if (await confirmDiscard(Object.values(values).some(v => v.trim()))) onClose() }
  const save = () => { if (ready) void run(async () => { await post(`/tax/cit/${kind}`, { ...body, year, ...(kind === 'incentives' ? { otherProvince: other } : { kind: unitKind }) }); onSaved() }, { exclusive: true }) }
  return <Modal title={kind === 'incentives' ? `Ưu đãi thuế TNDN năm ${year}` : `Đơn vị được phân bổ thuế TNDN năm ${year}`} busy={busy} onClose={close} footer={<><button disabled={busy} onClick={close}>Đóng</button><button className="primary" disabled={!ready || busy} onClick={save}>Lưu</button></>}>
    <ErrorBox error={error} />{wrong.length > 0 && <div className="msg error" role="alert">Xem lại số ở ô: {wrong.map(f => f[1]).join('; ')}.</div>}
    <div className="form-grid">
      {kind === 'units' && <label>Loại đơn vị<select value={unitKind} onChange={e => setUnitKind(e.target.value)}>{Object.entries(UNIT_KIND).map(([k, v]) => <option key={k} value={k} disabled={k === 'HeadOffice' && hasHead}>{v}</option>)}</select></label>}
      {fields.map(([key, label, type, required]) => <label key={key}>{label}{required ? ' *' : ''}{type === 'rate' ? <QtyInput value={values[key] ?? ''} onChange={e => setValues({ ...values, [key]: e.target.value })} /> : <input className={type === 'text' ? undefined : 'num'} value={values[key] ?? ''} maxLength={type === 'text' ? 300 : 25} onChange={e => setValues({ ...values, [key]: e.target.value })} />}</label>)}</div>
    {kind === 'incentives' && <label><input type="checkbox" checked={other} onChange={e => setOther(e.target.checked)} /> Đơn vị phụ thuộc, địa điểm kinh doanh khác tỉnh (lên thêm mục B của phụ lục)</label>}
  </Modal>
}
