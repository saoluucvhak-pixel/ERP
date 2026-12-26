import { useState } from 'react'
import { get, post } from './api'
import { RULE_STATUS_VI } from './closingrules'
import { ErrorBox } from './common'
import { useAction } from './hooks'
import { formatDate, formatDateTime } from './money'
import { usePermission } from './perms'
import { ruleLines, ruleTitle, testCount, type PostingRule, type RuleTestRun } from './ruletext'

/** Quy tắc định khoản của phiếu thu, chi, báo Có, báo Nợ: chỉ xem và chạy bộ tình huống mẫu. Chạy thử không ghi gì vào sổ. */
export function PostingRules({ roles }: { roles: { code: string; account: string | null }[] }) {
  const allowed = usePermission('config.manage')
  const [rules, setRules] = useState<PostingRule[] | null>(null)
  const [runs, setRuns] = useState<Record<string, RuleTestRun>>({})
  const [all, setAll] = useState(false)
  const { busy, error, run } = useAction()
  const load = () => { if (rules === null) run(async () => setRules(await get<PostingRule[]>('/rules'))) }
  const test = (list: PostingRule[]) => run(async () => {
    for (const r of list) { const result = await post<RuleTestRun>(`/rules/${r.id}/test`); setRuns(x => ({ ...x, [r.id]: result })) }
  })
  const mapped = new Map(roles.map(r => [r.code, r.account]))
  const shown = (rules ?? []).filter(r => all || r.status === 'Active'), hidden = (rules ?? []).length - shown.length
  return (
    <details className="panel" onToggle={e => { if (e.currentTarget.open) load() }}>
      <summary><b>Quy tắc hạch toán mẫu của phiếu thu, chi, báo Có, báo Nợ</b></summary>
      <p className="muted">Mỗi nghiệp vụ tiền có một quy tắc định sẵn bên Nợ, bên Có. Bộ tình huống mẫu dựng thử chứng từ bằng danh mục và vai trò tài khoản hiện nay của công ty rồi so với bút toán mong đợi, không ghi gì vào sổ. Nên chạy lại sau khi đổi tài khoản hoặc vai trò tài khoản.</p>
      <ErrorBox error={error} />
      {rules?.length === 0 && <p className="muted">Công ty chưa có quy tắc nào, nên chưa lập được phiếu thu, chi theo nghiệp vụ. Người triển khai nạp quy tắc cùng bộ tình huống mẫu.</p>}
      {rules !== null && rules.length > 0 && <>
        <div className="form-row">
          <button disabled={busy || !allowed || shown.length === 0} onClick={() => test(shown)}>Chạy bộ test của mọi quy tắc đang hiện</button>
          {(hidden > 0 || all) && <label className="check"><input type="checkbox" checked={all} onChange={e => setAll(e.target.checked)} /> Hiện cả bản nháp và bản đã thay thế</label>}
          {!allowed && <span className="muted">Chạy bộ test cần quyền thiết lập (config.manage).</span>}
        </div>
        <div className="scroll"><table className="grid"><thead><tr><th>Nghiệp vụ</th><th>Mã</th><th>Trạng thái</th><th>Hiệu lực</th><th>Bút toán sinh ra</th><th>Bộ test</th><th /></tr></thead><tbody>
          {shown.length === 0 && <tr><td colSpan={7} className="muted">Không có quy tắc nào đang hiệu lực.</td></tr>}
          {shown.map(r => { const result = runs[r.id], lines = ruleLines(r.definitionJson, mapped)
            return <tr key={r.id}><td style={{ whiteSpace: 'normal' }}>{ruleTitle(r)}</td><td>{r.code} v{r.version}</td><td>{RULE_STATUS_VI[r.status] ?? r.status}</td>
              <td>{formatDate(r.effectiveFrom)}{r.effectiveTo && ` đến ${formatDate(r.effectiveTo)}`}</td>
              <td style={{ whiteSpace: 'normal' }}>{lines ? lines.map((l, i) => <div key={i}>{l}</div>) : 'Không đọc được nội dung quy tắc.'}</td>
              <td style={{ whiteSpace: 'normal' }}>{!result ? <span className="muted">{testCount(r.testCasesJson)} tình huống, chưa chạy lần này</span> : <>
                <span className={`badge ${result.passed ? 'Posted' : 'Locked'}`}>{result.passed ? 'Đạt' : 'Không đạt'}</span> <span className="muted">{formatDateTime(result.ranAt)}</span>
                {result.cases.map((c, i) => <div key={i}>{c.passed ? '✓' : '✗'} {c.name}{c.detail && `: ${c.detail}`}</div>)}
                {result.cases.length === 0 && <div className="muted">Quy tắc chưa có tình huống mẫu nào.</div>}</>}</td>
              <td><button disabled={busy || !allowed} onClick={() => test([r])} aria-label={`Chạy bộ test kiểm tra ${r.code} v${r.version}`}>Chạy bộ test kiểm tra</button></td></tr> })}
        </tbody></table></div></>}
    </details>
  )
}
