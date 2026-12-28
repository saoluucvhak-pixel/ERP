import { useCallback, useEffect, useState } from 'react'
import { get, post, put } from './api'
import { askConfirm, askForm } from './ask'
import { ErrorBox } from './common'
import { useAction } from './hooks'

export interface UnitRow { id: string; code: string; name: string; isActive: boolean; items: number; rowVersion: number }
interface Spelling { text: string; mainItems: number; altItems: number; inCatalog: boolean }
interface UnitGroup { key: string; spellings: Spelling[]; suggested: string | null }
interface Usage { groups: UnitGroup[]; itemsOutsideCatalog: number }

/**
 * Danh mục đơn vị tính và các cách ghi đơn vị đang có trên vật tư. Công ty đã khai danh mục thì vật tư mới, vật tư đổi đơn vị phải dùng mã trong danh mục;
 * vật tư cũ giữ nguyên chữ cho tới khi người dùng bấm gộp. Hệ số quy đổi khai ở từng vật tư, không ở đây.
 */
export function UnitsPanel({ onChange }: { onChange?: (units: UnitRow[]) => void }) {
  const [units, setUnits] = useState<UnitRow[]>([])
  const [usage, setUsage] = useState<Usage | null>(null)
  const [f, setF] = useState({ code: '', name: '' })
  const [target, setTarget] = useState<Record<string, string>>({})
  const [info, setInfo] = useState('')
  const { busy, error, run } = useAction()
  const load = useCallback(() => run(async () => {
    const [u, us] = await Promise.all([get<UnitRow[]>('/units'), get<Usage>('/units/usage')])
    setUnits(u); setUsage(us); onChange?.(u)
  }), [run, onChange])
  useEffect(() => { load() }, [load])
  const act = (fn: () => Promise<unknown>, msg: string) => run(async () => { await fn(); setInfo(msg); await load() })
  const active = units.filter(u => u.isActive)
  const merge = async (s: Spelling, to: string) => {
    const n = s.mainItems + s.altItems
    if (await askConfirm(`Gộp "${s.text}" vào đơn vị ${to}?`, `${n} vật tư đang ghi "${s.text}" sẽ hiện là ${to}. Chỉ đổi chữ đơn vị, không đổi số lượng hay hệ số quy đổi. Chỉ gộp khi hai cách ghi là cùng một đơn vị.`, 'Gộp'))
      act(() => post('/units/map', { from: s.text, to, seenItems: n }), `Đã gộp "${s.text}" vào ${to}.`)
  }
  return <section className="panel" data-section="units" aria-label="Đơn vị tính">
    <h3>Đơn vị tính</h3>
    <ErrorBox error={error} />
    {info && !error && <div className="msg ok">{info}</div>}
    <p className="muted">{units.length === 0 ? 'Chưa khai danh mục: vật tư đang ghi đơn vị tự do. Khai danh mục rồi thì vật tư mới phải chọn đơn vị trong danh mục.' : 'Vật tư mới, hoặc vật tư đổi đơn vị, phải dùng mã trong danh mục. Hệ số quy đổi (1 thùng = 12 cái) khai ở từng vật tư.'}</p>
    <div className="scroll"><table className="grid"><thead><tr><th>Mã</th><th>Tên</th><th className="num">Số vật tư</th><th>Trạng thái</th><th /></tr></thead>
      <tbody>{units.map(u => <tr key={u.id} style={{ opacity: u.isActive ? undefined : 0.55 }}><td>{u.code}</td><td>{u.name}</td><td className="num">{u.items}</td><td>{u.isActive ? 'Đang dùng' : 'Ngừng dùng'}</td>
        <td style={{ display: 'flex', gap: 4 }}>
          <button disabled={busy} onClick={async () => { const r = await askForm({ title: `Sửa đơn vị ${u.code}`, ok: 'Lưu', note: 'Mã giữ nguyên vì vật tư, chứng từ đang ghi theo mã.', fields: [{ key: 'name', label: 'Tên', initial: u.name }] })
            if (r) act(() => put(`/units/${u.id}?rowVersion=${u.rowVersion}`, { code: u.code, name: r.name, isActive: u.isActive }), `Đã lưu ${u.code}.`) }}>Sửa tên</button>
          <button disabled={busy} onClick={() => act(() => put(`/units/${u.id}?rowVersion=${u.rowVersion}`, { code: u.code, name: u.name, isActive: !u.isActive }), u.isActive ? `Đã ngừng dùng ${u.code}.` : `Đã dùng lại ${u.code}.`)}>{u.isActive ? 'Ngừng dùng' : 'Dùng lại'}</button>
        </td></tr>)}
        {units.length === 0 && <tr><td colSpan={5} className="muted">Chưa có đơn vị nào.</td></tr>}</tbody></table></div>
    <div className="form-row" style={{ marginTop: 8 }}>
      <label>Mã <input aria-label="Mã đơn vị tính" value={f.code} size={8} onChange={e => setF(x => ({ ...x, code: e.target.value }))} /></label>
      <label>Tên <input aria-label="Tên đơn vị tính" value={f.name} onChange={e => setF(x => ({ ...x, name: e.target.value }))} /></label>
      <button disabled={busy || !f.code.trim() || !f.name.trim()} onClick={() => act(async () => { await post('/units', { code: f.code.trim(), name: f.name.trim(), isActive: true }); setF({ code: '', name: '' }) }, `Đã thêm đơn vị ${f.code.trim()}.`)}>Thêm đơn vị</button>
    </div>
    {usage && usage.groups.length > 0 && <>
      <h4>Cách ghi đơn vị trên vật tư cần xem lại</h4>
      <p className="muted">Các cách ghi đọc giống nhau khi bỏ dấu, hoa thường, hoặc chưa có trong danh mục{usage.itemsOutsideCatalog ? ` (${usage.itemsOutsideCatalog} vật tư có đơn vị chính chưa thuộc danh mục)` : ''}. Phần mềm không tự gộp: chọn đơn vị đích rồi xác nhận từng cách ghi.</p>
      <div className="scroll"><table className="grid"><thead><tr><th>Cách ghi</th><th className="num">Đơn vị chính</th><th className="num">Đơn vị quy đổi</th><th>Trong danh mục</th><th>Gộp vào</th></tr></thead>
        <tbody>{usage.groups.flatMap(g => g.spellings.map((s, i) => { const k = `${g.key}|${s.text}`, to = target[k] ?? (g.suggested && g.suggested !== s.text ? g.suggested : '')
          return <tr key={k} style={i === 0 ? { borderTop: '2px solid var(--border)' } : undefined}><td>"{s.text}"</td><td className="num">{s.mainItems}</td><td className="num">{s.altItems}</td><td>{s.inCatalog ? 'Có' : 'Chưa'}</td>
            <td>{!s.inCatalog && s.mainItems + s.altItems > 0 && <span style={{ display: 'flex', gap: 4 }}>
              <select aria-label={`Gộp ${s.text} vào`} value={to} onChange={e => setTarget(t => ({ ...t, [k]: e.target.value }))}><option value="">—</option>{active.map(u => <option key={u.id} value={u.code}>{u.code} – {u.name}</option>)}</select>
              <button disabled={busy || !to} onClick={() => merge(s, to)}>Gộp</button></span>}</td></tr> }))}</tbody></table></div>
    </>}
  </section>
}
