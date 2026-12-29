import { formatDate, formatMoney } from './money'
import { navStore } from './nav'
import { ExportButton } from './common'
import { DEP_COLOR, DEP_STATUS_VI, dependencyRows, type DependencyBoard } from './perioddeps'

/**
 * Bảng phụ thuộc việc cuối kỳ: thứ tự thật từ giá kho đến báo cáo, mỗi bước có trạng thái, số tiền, chứng từ, người chạy, chứng từ ghi sổ sau lần chạy và bước phải chạy lại.
 * Chỉ đọc: không có nút chạy ở đây, chỉ mở đúng màn để người có quyền tự chạy. Kỳ đã khóa thì muốn chạy lại phải mở kỳ có lý do (ghi nhật ký).
 */
export function PeriodDependencies({ board, onClose }: { board: DependencyBoard; onClose: () => void }) {
  const locked = board.periodStatus !== 'Open'
  const bad = board.steps.filter(s => s.status === 'Stale' || s.status === 'Rerun' || s.status === 'NotRun' || s.status === 'Pending').length
  return <div className="panel" data-section="period-dependencies" aria-label={`Thứ tự việc cuối kỳ ${board.periodNo}`}>
    <div className="toolbar"><strong>Thứ tự việc cuối kỳ {board.periodNo} ({formatDate(board.from)} – {formatDate(board.to)})</strong>
      <span style={{ color: bad ? 'var(--danger)' : 'var(--ok, #2f855a)' }}>{bad ? `${bad} bước chưa xong hoặc phải chạy lại.` : 'Các bước đã chạy theo đúng thứ tự, dữ liệu không đổi sau đó.'}</span>
      <ExportButton fileName={`viec-cuoi-ky-${board.periodNo}`} sheet="Việc cuối kỳ" title={`Thứ tự việc cuối kỳ ${board.periodNo}`}
        columns={[{ header: 'Thứ tự' }, { header: 'Bước', width: 40 }, { header: 'Trạng thái', width: 26 }, { header: 'Số tiền', numeric: true }, { header: 'Chứng từ' }, { header: 'Chạy lúc' }, { header: 'Người chạy' }, { header: 'Chứng từ ghi sau', numeric: true }, { header: 'Phải chạy lại vì', width: 40 }, { header: 'Phụ thuộc', width: 40 }, { header: 'Chi tiết', width: 70 }]}
        rows={dependencyRows(board)} />
      <button onClick={onClose}>Đóng</button></div>
    <p className="muted">Chỉ để theo dõi: bảng này không chạy, không hạch toán gì. Chạy lại ở đúng màn theo thứ tự từ trên xuống.{locked ? ' Kỳ đã khóa: muốn chạy lại phải mở lại kỳ, ghi lý do (có nhật ký).' : ''}</p>
    <div className="scroll"><table className="grid">
      <thead><tr><th>#</th><th>Bước</th><th>Trạng thái</th><th className="num">Số tiền</th><th>Chứng từ</th><th>Lần chạy</th><th>Chứng từ ghi sau lần chạy</th><th>Phải chạy lại vì</th><th>Chi tiết</th><th /></tr></thead>
      <tbody>{board.steps.map(s => <tr key={s.code}>
        <td>{s.order}</td><td style={{ whiteSpace: 'normal' }}>{s.title}{s.dependsOn.length > 0 && <div className="muted">Sau: {s.dependsOn.join(', ')}</div>}</td>
        <td style={{ color: DEP_COLOR[s.status], fontWeight: 600 }}>{DEP_STATUS_VI[s.status] ?? s.status}</td>
        <td className="num">{s.amount == null ? '' : formatMoney(s.amount)}</td>
        <td>{s.voucherId ? <button className="link" onClick={() => navStore.go?.('vouchers', undefined, { open: { type: 'voucher', id: s.voucherId! } })}>{s.voucherNumber}</button> : ''}</td>
        <td>{s.ranAt ? `${new Date(s.ranAt).toLocaleString('vi-VN')}${s.ranBy ? ` · ${s.ranBy}` : ''}` : ''}</td>
        <td>{s.changedAfter ? `${s.changedAfter} chứng từ${s.changedExample ? `, ví dụ ${s.changedExample}` : ''}` : ''}</td>
        <td style={{ whiteSpace: 'normal' }}>{s.rerunBecause.join(', ')}</td>
        <td style={{ whiteSpace: 'normal', minWidth: 220 }}>{s.detail}</td>
        <td>{s.status !== 'Ok' && s.status !== 'NotApplicable' && (s.canAct ? <button onClick={() => navStore.go?.(s.screen)}>Mở màn chạy</button> : <span className="muted">Cần quyền {s.permission}</span>)}</td></tr>)}</tbody>
    </table></div>
  </div>
}
