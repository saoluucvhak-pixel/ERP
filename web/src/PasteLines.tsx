import { useMemo, useState } from 'react'
import { Modal } from './common'
import { readPaste, type DotMeaning, type PasteColumn, type PasteRow } from './pastetable'

/** Nút "Dán từ Excel": xem trước theo từng ô, sửa ngay trong khung dán, chỉ thêm khi mọi dòng hợp lệ; thêm xong hoàn tác được. */
export function PasteLines({ columns, onAdd, onUndo, disabled }: { columns: PasteColumn[]; onAdd: (rows: PasteRow[]) => void; onUndo?: () => void; disabled?: boolean }) {
  const [open, setOpen] = useState(false)
  const [text, setText] = useState('')
  const [added, setAdded] = useState(0)
  const [dots, setDots] = useState<DotMeaning | ''>('')
  const [picks, setPicks] = useState<Record<string, number>>({})
  const { rows, mapped, missing, conflicts, total, blank } = useMemo(() => readPaste(text, columns, dots || undefined, picks), [text, columns, dots, picks])
  const dotted = rows.flatMap(r => Object.values(r.cells)).filter(c => c.dotted)
  const bad = rows.filter(r => r.error)
  const add = () => { onAdd(rows); setAdded(rows.length); setOpen(false); setText(''); setDots(''); setPicks({}) }
  return (
    <>
      <button style={{ marginTop: 8, marginLeft: 8 }} disabled={disabled} onClick={() => setOpen(true)}>Dán từ Excel</button>
      {onUndo && added > 0 && <button style={{ marginTop: 8, marginLeft: 8 }} disabled={disabled} onClick={() => { onUndo(); setAdded(0) }}>Hoàn tác dán {added} dòng</button>}
      {open && <Modal title="Dán dòng từ Excel" onClose={() => setOpen(false)} footer={<>
        <button onClick={() => setOpen(false)}>Đóng</button>
        <button className="primary" disabled={rows.length === 0 || bad.length > 0 || missing.length > 0 || conflicts.length > 0} onClick={add}>Thêm {rows.length} dòng</button></>}>
        <p className="muted">Chép vùng ô trong Excel rồi dán vào khung. Thứ tự cột: {columns.map(c => c.label + (c.optional ? ' (có thể trống)' : '')).join(', ')}. Có dòng tiêu đề thì cột được nhận theo tên.</p>
        <textarea aria-label="Bảng dán từ Excel" rows={6} style={{ width: '100%', fontFamily: 'monospace' }} value={text} onChange={e => { setText(e.target.value); setDots(''); setPicks({}) }} />
        {conflicts.map(c => <label key={c.key}>Có {c.columns.length} cột “{c.label}” khác số liệu, dùng cột
          <select aria-label={`Chọn cột ${c.label}`} value={picks[c.key] ?? ''} onChange={e => setPicks(p => ({ ...p, [c.key]: Number(e.target.value) }))}>
            <option value="">— chọn —</option>{c.columns.map(x => <option key={x.index} value={x.index}>cột thứ {x.index + 1} ({x.header})</option>)}</select></label>)}
        {dotted.length > 0 && <label>{dotted.length} ô viết như “{dotted[0].text}” có hai cách hiểu, dấu chấm là
          <select aria-label="Cách hiểu dấu chấm" value={dots} onChange={e => setDots(e.target.value as DotMeaning | '')}>
            <option value="">— chọn —</option><option value="thousand">ngăn nghìn (1.500 là một nghìn năm trăm)</option><option value="decimal">phần thập phân (1.500 là 1,5)</option></select></label>}
        {missing.length > 0 && <div className="msg error">Thiếu cột: {missing.join(', ')}.</div>}
        {rows.length > 0 && <>
          <p className={bad.length ? 'msg error' : 'muted'} role="status">{total} dòng có chữ{mapped ? ', dòng đầu là tiêu đề' : ''}, {rows.length} dòng dữ liệu{blank ? `, bỏ qua ${blank} dòng trống` : ''}. {bad.length ? `${bad.length} dòng có ô sai (dòng ${bad.slice(0, 10).map(r => r.no).join(', ')}${bad.length > 10 ? '…' : ''}). Sửa ngay trong khung dán.` : 'Mọi dòng đọc được.'}</p>
          <div className="scroll" style={{ maxHeight: 320 }}><table className="grid"><thead><tr><th>#</th>{columns.map(c => <th key={c.key} className={c.kind === 'money' || c.kind === 'quantity' ? 'num' : undefined}>{c.label}</th>)}</tr></thead>
            <tbody>{[...bad, ...rows.filter(r => !r.error)].slice(0, 200).map(r => <tr key={r.no}><td>{r.no}{r.extra && <div style={{ color: 'var(--danger)' }}>{r.extra}</div>}</td>{columns.map(c => { const x = r.cells[c.key]
              return <td key={c.key} className={c.kind === 'money' || c.kind === 'quantity' ? 'num' : undefined} style={x.error ? { color: 'var(--danger)' } : undefined}>{c.kind === 'code' ? <>{x.text} <span className="muted">{c.codes?.find(k => k.id === x.value)?.name}</span></> : x.value || x.text}{x.error && <div>{x.error}</div>}</td> })}</tr>)}</tbody></table></div>
        </>}
      </Modal>}
    </>
  )
}
