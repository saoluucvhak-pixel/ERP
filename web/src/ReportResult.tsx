import { lineCode, plainSource } from './legalform'
import { formatDate, formatMoney } from './money'
import { cells, hasValue, valueHeaders, type Run, type RunLine } from './reportrun'

/** Bảng kết quả một lần chạy mẫu: chỉ tiêu, lỗi từng dòng và các kiểm tra. Dùng cho màn chạy báo cáo, bản đã chốt và màn soạn mẫu. */
export function ResultTable({ r, onPick, picked }: { r: Run; onPick?: (l: RunLine) => void; picked?: string }) {
  const compare = r.compareFrom !== null
  return (
    <>
      {!r.verified && <div className="msg error">MẪU CHƯA XÁC MINH — số liệu chỉ để kiểm tra nội bộ, không dùng nộp cơ quan nhà nước.</div>}
      {r.regimeNotes?.map((n, i) => <div key={i} className="msg">{n}</div>)}
      <p><b>{r.companyName}</b> · {r.name} ({r.code} {r.version === 0 ? 'bản đang soạn, chưa lưu' : `v${r.version}`}{r.legalReference ? ` · ${plainSource(r.legalReference)}` : ''}) · kỳ {formatDate(r.fromDate)} → {formatDate(r.toDate)}
        {compare && <> · so sánh {formatDate(r.compareFrom)} → {formatDate(r.compareTo)}</>}</p>
      <div className="scroll"><table className="grid">
        <thead><tr><th>Chỉ tiêu</th><th>Mã số</th><th>Thuyết minh, cách lấy số</th>{valueHeaders(r).map(h => <th key={h} className="num">{h}</th>)}</tr></thead>
        <tbody>{r.lines.map(l => <tr key={l.lineNo} onClick={() => onPick?.(l)} style={{ cursor: onPick && hasValue(l) ? 'pointer' : undefined,
          fontWeight: l.bold ? 600 : undefined, background: picked === l.code ? 'var(--hover, #eef3fb)' : undefined }}>
          <td style={{ paddingLeft: 8 + 16 * l.indent }}>{l.name}{l.error && <div className="msg error" style={{ margin: 0 }}>{l.error}</div>}</td>
          <td>{lineCode(l)}</td><td>{plainSource(l.note)}</td>
          {cells(r, l).map((v, i) => <td key={i} className="num">{v === null ? '' : formatMoney(v)}</td>)}</tr>)}</tbody></table></div>
      {r.checks.length > 0 && <><h4>Kiểm tra</h4><ul>{r.checks.map((c, i) => <li key={i} className={c.passed && c.comparePassed !== false ? '' : 'msg error'}>
        {c.passed && c.comparePassed !== false ? '✓' : '✗'} {c.message} — {c.rule}: {formatMoney(c.left)} / {formatMoney(c.right)}
        {c.compareLeft !== null && <> · kỳ so sánh {formatMoney(c.compareLeft)} / {formatMoney(c.compareRight)}</>}{c.error && ` — ${c.error}`}</li>)}</ul></>}
    </>
  )
}
