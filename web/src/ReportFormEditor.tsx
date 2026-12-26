import { useEffect, useState } from 'react'
import { get, post, type Period } from './api'
import { ErrorBox } from './common'
import { useFresh } from './fresh'
import { useAction } from './hooks'
import { usePermission } from './perms'
import type { DefInput, LineInput } from './reportdef'
import { ResultTable } from './ReportResult'
import { REPORT_TAGS } from './reporttags'
import { definitionBody, placeProblems, runTroubles, trialPeriods, type ReportTrial, type TrialPeriod } from './reporttrial'
import { useFormShortcuts } from './shortcuts'
import { confirmDiscard, useUnsavedWhenChanged } from './unsaved'

/** Soạn mẫu báo cáo. Nút "Kiểm tra công thức" gửi đúng nội dung sẽ lưu để máy chủ xét và chạy thử, không ghi gì xuống cơ sở dữ liệu. */
export function ReportFormEditor({ initial, onDone }: { initial: DefInput; onDone: () => void }) {
  const [d, setD] = useState<DefInput>(initial)
  const { busy, error, run } = useAction()
  const canRun = usePermission('report.view')
  const [periods, setPeriods] = useState<TrialPeriod[]>([])
  const [period, setPeriod] = useState('')
  useEffect(() => { if (canRun) get<Period[]>('/periods').then(p => setPeriods(trialPeriods(p))).catch(() => setPeriods([])) }, [canRun])
  // Sửa mẫu hoặc đổi kỳ thì kết quả kiểm tra cũ mất ngay, không để lời "không có lỗi" của nội dung trước đứng cạnh nội dung mới.
  const trial = useFresh<ReportTrial>(JSON.stringify([d, period]))
  const dirty = useUnsavedWhenChanged(d)
  const close = async () => { if (await confirmDiscard(dirty)) onDone() }
  const addLine = () => setD(x => ({ ...x, lines: [...x.lines, { code: '', name: '', formula: '', indent: 0, bold: false, note: null }] }))
  const save = () => run(async () => {
    if (!d.code.trim() || !d.name.trim()) throw new Error('Cần nhập mã mẫu và tên mẫu trước khi lưu.')
    await post('/report-definitions', definitionBody(d)); onDone()
  })
  const check = () => run(async () => {
    const chosen = periods.find(p => p.value === period)
    await trial.load(() => post<ReportTrial>('/report-definitions/try', { definition: definitionBody(d), fromDate: chosen?.from ?? null, toDate: chosen?.to ?? null }))
  })
  useFormShortcuts({ save, addLine, close, busy })
  const found = trial.value, at = placeProblems(d, found?.problems ?? []), troubles = found?.run ? runTroubles(found.run) : []
  const setLine = (i: number, k: keyof LineInput, v: string | number | boolean) => setD(x => ({ ...x, lines: x.lines.map((l, j) => (j === i ? { ...l, [k]: v } : l)) }))
  const move = (i: number, by: number) => setD(x => {
    const lines = [...x.lines]; const j = i + by
    if (j < 0 || j >= lines.length) return x
    ;[lines[i], lines[j]] = [lines[j], lines[i]]
    return { ...x, lines }
  })
  return (
    <>
      <ErrorBox error={error} />
      <section className="panel">
        <h3>{initial.code ? `Soạn mẫu ${initial.code}` : 'Mẫu mới'}</h3>
        <div className="form-row">
          <label>Mã mẫu <input value={d.code} onChange={e => setD(x => ({ ...x, code: e.target.value.toUpperCase() }))} /></label>
          <label style={{ flex: 1 }}>Tên <input value={d.name} onChange={e => setD(x => ({ ...x, name: e.target.value }))} /></label>
          <label>Nhóm <input value={d.category} onChange={e => setD(x => ({ ...x, category: e.target.value }))} /></label>
          <label>Căn cứ (mẫu số, phụ lục) <input value={d.legalReference ?? ''} onChange={e => setD(x => ({ ...x, legalReference: e.target.value || null }))} /></label>
        </div>
        <div className="form-row"><label style={{ flex: 1 }}>Cột số liệu (để trống = một cột; nhiều cột ngăn bởi |, vd Đầu năm|Tăng|Giảm|Cuối năm)
          <input value={(d.columns ?? []).join('|')} onChange={e => setD(x => ({ ...x, columns: e.target.value ? e.target.value.split('|') : null }))} /></label></div>
        <details><summary>Cú pháp công thức</summary><ul className="muted">
          <li><code>BAL_D(111*, 112*)</code> dư Nợ cuối kỳ (thuần theo từng TK); <code>BAL_C</code> dư Có; <code>BAL_NET</code> số dư có dấu (Nợ dương); <code>OPEN_D/OPEN_C/OPEN_NET</code> đầu kỳ.</li>
          <li><code>GROSS_D(131*)</code> / <code>GROSS_C</code> dư theo từng đối tượng (TK lưỡng tính); <code>OPEN_GROSS_D/C</code> đầu kỳ.</li>
          <li><code>MOV_D(632*)</code> / <code>MOV_C</code> phát sinh trong kỳ; <code>MOV_C(511* ; 131*)</code> chỉ phần đối ứng với TK 131* (chứng từ nhiều Nợ – nhiều Có bị báo lỗi, không đoán).</li>
          <li><code>YTD(…)</code> lũy kế từ ngày đầu năm tài chính đến hết kỳ báo cáo, vd <code>YTD(NET_C(511*))</code> cho cột lũy kế của báo cáo tháng, quý. Bên trong, <code>OPEN_…</code> là số dư ngày đầu năm; không đặt được <code>LINE()</code> hay một <code>YTD</code> khác ở trong.</li>
          <li><code>NET_D(632*)</code> / <code>NET_C</code> phát sinh thuần không tính kết chuyển (CLS); <code>PS_D</code> / <code>PS_C</code> phát sinh trừ bút toán đảo, <code>PS_D(421* ; 421*)</code> chỉ phần đối ứng; <code>VT_D(p ; loại)</code> / <code>VT_C</code> phát sinh trên một loại chứng từ, vd <code>VT_C(214* ; DEP)</code>; <code>FXR(131*)</code> phần đánh giá lại tỷ giá; <code>CF(01, 02)</code> luồng tiền theo mã B03; <code>MAX0(…)</code> phần dương.</li>
          <li>Nhãn TK: <code>131*[DH]</code> chỉ lấy TK có nhãn, <code>131*[!DH]</code> chỉ lấy TK không có nhãn, <code>128*[TDT,!HCSD]</code> kết hợp. Gắn nhãn ở Thiết lập → Hệ thống tài khoản. Các nhãn bộ mẫu TT99, TT133 đang dùng:
            <ul>{REPORT_TAGS.map(t => <li key={t.tag}><code>{t.tag}</code> {t.meaning}{!t.common && ' (ít gặp)'}</li>)}</ul></li>
          <li><code>!1388*</code> loại trừ; <code>LINE(110)</code> chỉ tiêu khác; dùng được <code>+ - *</code> và ngoặc. Để trống công thức = dòng tiêu đề.</li>
          <li>Kiểm tra: <code>LINE(270) = LINE(440)</code>.</li>
          <li>Mẫu nhiều cột: mỗi công thức gồm một phần cho mỗi cột, ngăn bởi <code>|</code> (bỏ trống = ô trống), vd <code>OPEN_D(211*) | PS_D(211*) | PS_C(211*) | BAL_D(211*)</code>;
            công thức không có <code>|</code> dùng cho mọi cột; <code>LINE()</code> lấy cùng cột; quy tắc kiểm tra áp dụng cho từng cột.</li></ul></details>
        <div className="scroll"><table className="grid">
          <thead><tr><th>Mã số</th><th>Chỉ tiêu</th><th>Công thức</th><th>Thụt lề</th><th>Đậm</th><th>Thuyết minh</th><th /></tr></thead>
          <tbody>{d.lines.map((l, i) => <tr key={i}>
            <td><input value={l.code} onChange={e => setLine(i, 'code', e.target.value.toUpperCase())} style={{ width: 70 }} aria-label={`Mã số dòng ${i + 1}`} /></td>
            <td><input value={l.name} onChange={e => setLine(i, 'name', e.target.value)} style={{ minWidth: 240 }} aria-label={`Tên dòng ${i + 1}`} /></td>
            <td><input value={l.formula ?? ''} onChange={e => setLine(i, 'formula', e.target.value)} style={{ minWidth: 260, fontFamily: 'monospace' }} aria-label={`Công thức dòng ${i + 1}`} aria-invalid={at.lines.has(i) || undefined} />
              {at.lines.get(i)?.map(m => <div key={m} className="msg error" style={{ margin: '4px 0 0', whiteSpace: 'normal' }}>{m}</div>)}</td>
            <td><input type="number" min={0} max={6} value={l.indent} onChange={e => setLine(i, 'indent', Number(e.target.value))} style={{ width: 50 }} /></td>
            <td><input type="checkbox" checked={l.bold} onChange={e => setLine(i, 'bold', e.target.checked)} /></td>
            <td><input value={l.note ?? ''} onChange={e => setLine(i, 'note', e.target.value)} style={{ width: 80 }} /></td>
            <td><button onClick={() => move(i, -1)}>↑</button><button onClick={() => move(i, 1)}>↓</button>
              <button onClick={() => setD(x => ({ ...x, lines: x.lines.filter((_, j) => j !== i) }))}>Bỏ</button></td></tr>)}</tbody></table></div>
        <button onClick={addLine}>+ Chỉ tiêu</button>
        <h4>Quy tắc kiểm tra</h4>
        {d.checks.map((c, i) => <div key={i}><div className="form-row">
          <label style={{ flex: 1 }}>Quy tắc <input value={c.rule} onChange={e => setD(x => ({ ...x, checks: x.checks.map((y, j) => (j === i ? { ...y, rule: e.target.value } : y)) }))} style={{ fontFamily: 'monospace' }} /></label>
          <label style={{ flex: 1 }}>Thông báo <input value={c.message} onChange={e => setD(x => ({ ...x, checks: x.checks.map((y, j) => (j === i ? { ...y, message: e.target.value } : y)) }))} /></label>
          <button onClick={() => setD(x => ({ ...x, checks: x.checks.filter((_, j) => j !== i) }))}>Bỏ</button></div>
          {at.checks.get(i)?.map(m => <div key={m} className="msg error">{m}</div>)}</div>)}
        <button onClick={() => setD(x => ({ ...x, checks: [...x.checks, { rule: '', message: '' }] }))}>+ Quy tắc</button>
        <h4>Kiểm tra trước khi lưu</h4>
        <div className="form-row">
          <label>Chạy thử với số liệu <select value={period} onChange={e => setPeriod(e.target.value)} disabled={!canRun}>
            <option value="">Không, chỉ xét công thức</option>{periods.map(p => <option key={p.value} value={p.value}>{p.label}</option>)}</select></label>
          <button disabled={busy} onClick={check}>Kiểm tra công thức</button>
          {!canRun && <span className="muted">Xem số liệu chạy thử cần quyền xem báo cáo.</span>}
        </div>
        {found && <div role="status">
          {found.valid ? <div className="msg ok">Công thức và quy tắc kiểm tra đều hợp lệ.{found.run ? '' : ' Chọn một kỳ để xem thử giá trị.'}</div>
            : <div className="msg error">Có {found.problems.length} lỗi cần sửa trước khi lưu:<ul>{found.problems.map((p, i) => <li key={i}>{p.message}</li>)}</ul></div>}
          {troubles.length > 0 && <div className="msg error">Chạy với số liệu có {troubles.length} điểm cần xem:<ul>{troubles.map((t, i) => <li key={i}>{t}</li>)}</ul></div>}
          {found.run && <ResultTable r={found.run} />}
        </div>}
        <div className="toolbar">
          <button className="primary" disabled={busy || !d.code || !d.name} onClick={save}>Lưu nháp</button>
          <button onClick={close}>Hủy</button>
        </div>
      </section>
    </>
  )
}
