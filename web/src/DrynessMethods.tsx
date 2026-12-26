import { useCallback, useEffect, useState } from 'react'
import { get, post } from './api'
import { ErrorBox } from './common'
import { useAction } from './hooks'
import { formatDate } from './money'

interface Method { id: string; code: string; description: string; drynessDecimals: number; bdmtDecimals: number; effectiveFrom: string; approvalNote: string }
const DIGITS = [0, 1, 2, 3, 4]

/** Cách quy đổi MT sang BDMT của hàng đo độ khô. Chưa khai thì không ghi được kết quả đo. Đổi cách làm tròn thì khai dòng mới, dòng cũ giữ nguyên cho các phiếu trước đó. */
export function DrynessMethods({ needed }: { needed: boolean }) {
  const [rows, setRows] = useState<Method[] | null>(null)
  const [m, setM] = useState({ drynessDecimals: 2, bdmtDecimals: 3, effectiveFrom: '', approvalNote: '' })
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => { setRows(await get<Method[]>('/dryness-methods')) }), [run])
  useEffect(() => { load() }, [load])
  const save = () => run(async () => {
    const used = new Set(rows?.map(r => r.code)); let code = 'DO-KHO'
    for (let n = 2; used.has(code); n++) code = `DO-KHO-${n}`
    await post('/dryness-methods', { ...m, code, description: 'BDMT = MT × độ khô % ÷ 100' })
    setM(x => ({ ...x, effectiveFrom: '', approvalNote: '' })); setInfo('Đã khai cách quy đổi MT sang BDMT.'); setRows(await get<Method[]>('/dryness-methods'))
  })
  const digits = (key: 'drynessDecimals' | 'bdmtDecimals', label: string) => <label>{label} <select value={m[key]} onChange={e => setM(x => ({ ...x, [key]: DIGITS[e.target.selectedIndex] }))}>{DIGITS.map(d => <option key={d} value={d}>{d}</option>)}</select></label>
  return (
    <section className="panel">
      <h3>Quy đổi MT sang BDMT</h3>
      <p className="muted">BDMT = MT × độ khô % ÷ 100, dùng cho hàng có đo độ khô. Công ty không bán, mua theo BDMT thì bỏ qua phần này.</p>
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok">{info}</div>}
      {rows?.length === 0 && (needed ? <div className="msg error">Chưa khai. Hàng có đo độ khô chưa ghi được kết quả đo.</div> : <p className="muted">Chưa khai.</p>)}
      {!!rows?.length && <table className="grid"><thead><tr><th>Mã</th><th>Hiệu lực từ</th><th className="num">Số lẻ độ khô</th><th className="num">Số lẻ BDMT</th><th>Căn cứ, quyết định</th></tr></thead>
        <tbody>{rows.map(r => <tr key={r.id}><td>{r.code}</td><td>{formatDate(r.effectiveFrom)}</td><td className="num">{r.drynessDecimals}</td><td className="num">{r.bdmtDecimals}</td><td>{r.approvalNote}</td></tr>)}</tbody></table>}
      <div className="form-row" style={{ marginTop: 8 }}>
        {digits('drynessDecimals', 'Làm tròn độ khô (số lẻ)')}
        {digits('bdmtDecimals', 'Làm tròn BDMT (số lẻ)')}
        <label>Hiệu lực từ <input type="date" value={m.effectiveFrom} onChange={e => setM(x => ({ ...x, effectiveFrom: e.target.value }))} /></label>
        <label>Căn cứ, quyết định <input value={m.approvalNote} onChange={e => setM(x => ({ ...x, approvalNote: e.target.value }))} /></label>
        <button disabled={busy || rows === null || !m.effectiveFrom || !m.approvalNote.trim()} onClick={save}>Khai cách quy đổi</button>
      </div>
    </section>
  )
}
