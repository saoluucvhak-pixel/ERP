import { useMemo, useRef, useState } from 'react'
import { ErrorBox, Modal } from './common'
import { isNumber, type FormDefinition, type Row } from './formcalc'
import { useAction } from './hooks'
import { loadPart } from './loadpart'
import { formatDate, formatMoney } from './money'
import type { DotMeaning } from './pastetable'
import { choicesOf, excelNumber, fileDifferences, fileFields, fileTyped, readFileLines, type FormSetup, type Typed } from './recordinput'
import { readSheetFile } from './sheetread'

/** Nhập các dòng của một mẫu từ tệp Excel: xem trước từng ô, báo số khác với số phần mềm tính, rồi mới đưa vào biểu mẫu. Không tự lưu. */
export function RecordFile({ def, setup, header, foreign, known, onRows }: { def: FormDefinition; setup: FormSetup; header: Row; foreign: boolean; /** Chỉ nhận nhân viên trong tập này (người có trong bảng lương). */ known?: Set<string>; onRows: (rows: Typed[], replace: boolean) => void }) {
  const [grid, setGrid] = useState<{ name: string; rows: string[][] } | null>(null), [dots, setDots] = useState<DotMeaning | ''>('')
  const pick = useRef<HTMLInputElement>(null), seq = useRef(0)
  const { busy, error, run } = useAction()
  const file = useMemo(() => (grid ? readFileLines(grid.rows, def, setup, { foreign, dots: dots || undefined }) : null), [grid, def, setup, foreign, dots])
  const rows = file?.rows ?? [], strangers = known ? rows.filter(r => r.cells.employee?.value && !known.has(r.cells.employee.value)) : []
  const bad = rows.filter(r => r.error || strangers.includes(r)), dotted = rows.flatMap(r => Object.values(r.cells)).filter(c => c.dotted)
  const notes = useMemo(() => (file && !file.rows.some(r => r.error) ? fileDifferences(def, file, header, setup.decimals) : []), [file, def, header, setup.decimals])
  const close = () => setGrid(null), take = (replace: boolean) => { onRows(rows.map(r => fileTyped(def, r)), replace); close() }
  const codeName = (r: (typeof rows)[number], key: string) => { const f = def.lines.find(x => x.key === key)!, list = choicesOf(setup, f); return list?.find(c => c.id === r.cells[key].value)?.name }
  return <>
    <button disabled={busy} onClick={() => pick.current?.click()}>Nhập từ Excel</button>
    <input ref={pick} type="file" hidden aria-label="Tệp Excel của bảng" accept=".xlsx,.csv,.txt" onChange={e => {
      const f = e.target.files?.[0], mine = ++seq.current; e.target.value = ''
      if (f) void run(async () => { const g = await readSheetFile(f, excelNumber); if (mine === seq.current) { setDots(''); setGrid({ name: f.name, rows: g }) } })
    }} />
    <button disabled={busy} onClick={() => run(async () => { const { downloadXlsx } = await loadPart(import('./xlsx')); downloadXlsx(`Mau_nhap_${def.no}`, def.no, fileFields(def).map(f => ({ header: f.label, numeric: isNumber(f), width: isNumber(f) ? 16 : 24 })), []) })}>Tải tệp mẫu</button>
    <ErrorBox error={error} />
    {grid && <Modal title={`Nhập từ tệp ${grid.name}`} onClose={close} quick footer={<><button onClick={close}>Đóng</button>
      <button disabled={!rows.length || bad.length > 0} onClick={() => take(true)}>Thay toàn bộ dòng đang có</button><button className="primary" disabled={!rows.length || bad.length > 0} onClick={() => take(false)}>Thêm {rows.length} dòng</button></>}>
      {!file ? <div className="msg error">Không thấy dòng tiêu đề. Cần ít nhất hai cột trùng tên với tệp mẫu; bấm Tải tệp mẫu để lấy đúng tên cột.</div> : <>
        <p>{rows.length} dòng. Cột đọc được: {file.fields.map(f => f.label).join(', ')}.{file.unknown.length > 0 && <span className="muted"> Bỏ qua cột: {file.unknown.join(', ')}.</span>}</p>
        {file.missing.length > 0 && <p className="muted">Tệp không có cột: {file.missing.join(', ')}. Nhập bổ sung trên màn trước khi chốt.</p>}
        {dotted.length > 0 && <label>{dotted.length} ô viết như “{dotted[0].text}” có hai cách hiểu, dấu chấm là <select aria-label="Cách hiểu dấu chấm" value={dots} onChange={e => setDots(e.target.value as DotMeaning | '')}>
          <option value="">— chọn —</option><option value="thousand">ngăn nghìn (1.500 là một nghìn năm trăm)</option><option value="decimal">phần thập phân (1.500 là 1,5)</option></select></label>}
        {strangers.length > 0 && <div className="msg error">Không có trong bảng lương đã nhận: {strangers.slice(0, 10).map(r => r.cells.employee.text).join(', ')}.</div>}
        {bad.length > 0 && <div className="msg error">{bad.length} dòng có ô sai (dòng {bad.slice(0, 10).map(r => r.line).join(', ')}{bad.length > 10 ? '…' : ''}). Sửa trong tệp rồi chọn lại.</div>}
        {notes.length > 0 && <div className="msg error" role="status"><b>{notes.length} số trong tệp khác số phần mềm tính.</b> Đưa vào biểu mẫu thì dùng số phần mềm tính:<ul>{notes.slice(0, 20).map(n => <li key={n}>{n}</li>)}</ul>{notes.length > 20 && <p>Còn {notes.length - 20} chỗ nữa.</p>}</div>}
        <div className="scroll" style={{ maxHeight: 320 }}><table className="grid"><thead><tr><th>Dòng</th>{file.fields.map(f => <th key={f.key} className={isNumber(f) ? 'num' : undefined}>{f.label}</th>)}</tr></thead>
          <tbody>{[...bad, ...rows.filter(r => !bad.includes(r))].slice(0, 200).map(r => <tr key={r.line}><td>{r.line}</td>{file.fields.map(f => { const c = r.cells[f.key], name = codeName(r, f.key)
            return <td key={f.key} className={isNumber(f) ? 'num' : undefined} style={c.error ? { color: 'var(--danger)' } : undefined}>{name ? `${c.text} ${name}` : f.type === 'date' ? formatDate(c.value) || c.text : c.value && isNumber(f) ? c.value : c.text}{c.error && <div>{c.error}</div>}</td> })}</tr>)}</tbody></table></div>
        {rows.length > 200 && <p className="muted">Đang hiện 200 dòng đầu; {formatMoney(String(rows.length))} dòng đều được đưa vào.</p>}
      </>}
    </Modal>}
  </>
}
