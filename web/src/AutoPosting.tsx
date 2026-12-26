import { useCallback, useEffect, useState } from 'react'
import { get, type Account } from './api'
import { ClosingSets } from './ClosingSets'
import type { RuleSet } from './closingrules'
import { ErrorBox } from './common'
import { PostingRules } from './PostingRules'
import { useAction } from './hooks'
import { formatDate } from './money'

interface RoleRow { code: string; module: string; description: string; optional: boolean; account: string | null }
interface Warehouse { id: string; code: string; name: string; isActive: boolean; policies: { method: string; effectiveFrom: string; note: string }[] }

const METHOD_VI: Record<string, string> = { Fifo: 'Nhập trước xuất trước', MovingAverage: 'Bình quân tức thời', MonthlyAverage: 'Bình quân cuối tháng' }

/**
 * "Hạch toán tự động": một nơi xem công ty đã thiết lập đủ các bút toán tự động chưa (vai trò tài khoản, kết chuyển, giá xuất kho, khấu hao,
 * duyệt) và cấu hình bộ quy tắc kết chuyển cuối kỳ.
 */
export function AutoPosting({ go }: { go: (tab: 'roles' | 'stock' | 'approval') => void }) {
  const [roles, setRoles] = useState<RoleRow[]>([])
  const [warehouses, setWarehouses] = useState<Warehouse[]>([])
  const [sets, setSets] = useState<RuleSet[]>([])
  const [accounts, setAccounts] = useState<Account[]>([])
  const [distinct, setDistinct] = useState<boolean | null>(null)
  const [info, setInfo] = useState('')
  const { error, run } = useAction()
  const load = useCallback(() => run(async () => {
    setRoles(await get<RoleRow[]>('/rules/account-roles'))
    setWarehouses(await get<Warehouse[]>('/warehouses'))
    setSets(await get<RuleSet[]>('/closing/rule-sets'))
    setAccounts(await get<Account[]>('/accounts'))
    setDistinct((await get<{ requireDistinctApprover: boolean }>('/settings/approval')).requireDistinctApprover)
  }), [run])
  useEffect(() => { load() }, [load])

  const missingRoles = (codes: string[]) => codes.filter(c => !roles.find(r => r.code === c)?.account)
  const activeWarehouses = warehouses.filter(w => w.isActive)
  const noMethod = activeWarehouses.filter(w => w.policies.length === 0)
  const hasActiveClosing = sets.some(s => s.status === 'Active')
  const rows: { label: string; detail: string; ok: boolean; fix?: () => void; fixLabel?: string }[] = [
    { label: 'Hóa đơn mua / bán (công nợ, doanh thu, thuế GTGT)', ok: missingRoles(['AR_TRADE', 'AP_TRADE', 'VAT_INPUT', 'VAT_OUTPUT', 'SALES_REVENUE']).length === 0,
      detail: `Vai trò tài khoản còn thiếu: ${missingRoles(['AR_TRADE', 'AP_TRADE', 'VAT_INPUT', 'VAT_OUTPUT', 'SALES_REVENUE']).join(', ')}`, fix: () => go('roles'), fixLabel: 'Gán vai trò TK' },
    { label: 'Khấu trừ thuế GTGT cuối kỳ', ok: missingRoles(['VAT_INPUT', 'VAT_OUTPUT']).length === 0,
      detail: `Thiếu vai trò: ${missingRoles(['VAT_INPUT', 'VAT_OUTPUT']).join(', ')}. Thực hiện ở Thuế → Khấu trừ thuế cuối kỳ`, fix: () => go('roles'), fixLabel: 'Gán vai trò TK' },
    { label: 'Chênh lệch tỷ giá (đánh giá lại, đã thực hiện)', ok: missingRoles(['FX_REVALUATION', 'FX_REALIZED_GAIN', 'FX_REALIZED_LOSS']).length === 0,
      detail: `Thiếu vai trò: ${missingRoles(['FX_REVALUATION', 'FX_REALIZED_GAIN', 'FX_REALIZED_LOSS']).join(', ')}`, fix: () => go('roles'), fixLabel: 'Gán vai trò TK' },
    { label: 'Kết chuyển cuối kỳ', ok: hasActiveClosing, detail: 'Chưa có bộ quy tắc kết chuyển đang hiệu lực — tạo và kích hoạt ở phần bên dưới' },
    { label: 'Phương pháp tính giá xuất kho', ok: noMethod.length === 0,
      detail: `Kho chưa chọn phương pháp: ${noMethod.map(w => w.code).join(', ')}`, fix: () => go('stock'), fixLabel: 'Chọn ở Kho & vật tư' },
    { label: 'Tài khoản mặc định khi lập thẻ CCDC / TSCĐ (tùy chọn)', ok: missingRoles(['TOOL_COST_DEFAULT', 'TOOL_EXPENSE_DEFAULT']).length === 0,
      detail: 'Chưa đặt tài khoản CCDC (242, 153…) và chi phí phân bổ mặc định — form thẻ mới sẽ để trống, chọn tay từng thẻ', fix: () => go('roles'), fixLabel: 'Gán vai trò TK' },
    { label: 'Chiết khấu thương mại và chiết khấu thanh toán (tùy chọn)', ok: missingRoles(['SALES_TRADE_DISCOUNT', 'PAYMENT_DISCOUNT_INCOME', 'PAYMENT_DISCOUNT_EXPENSE']).length === 0,
      detail: 'Chưa gán đủ: chiết khấu thương mại (giảm trừ doanh thu — nếu để trống dùng chung TK giảm giá hàng bán), chiết khấu thanh toán được hưởng (thu nhập tài chính) và cho khách (chi phí tài chính)', fix: () => go('roles'), fixLabel: 'Gán vai trò TK' },
    { label: 'Quy trình lập và duyệt', ok: distinct !== null, detail: '', fix: () => go('approval'), fixLabel: 'Đổi cách duyệt' },
  ]

  return (
    <>
      <ErrorBox error={error} />
      {info && !error && <div className="msg ok">{info}</div>}
      <section className="panel">
        <h3>Tình trạng thiết lập các bút toán tự động</h3>
        <table className="grid"><thead><tr><th>Nghiệp vụ</th><th>Trạng thái</th><th /></tr></thead><tbody>
          {rows.map(r => <tr key={r.label}><td>{r.label}</td>
            <td style={{ whiteSpace: 'normal' }}>{r.ok ? <span className="badge Posted">Đã sẵn sàng</span> : <><span className="badge Locked">Chưa đủ</span> <span className="muted">{r.detail}</span></>}
              {r.label === 'Quy trình lập và duyệt' && distinct !== null && <span className="muted"> {distinct ? 'Hai người khác nhau' : 'Một người lập và duyệt được'}</span>}</td>
            <td>{r.fix && (!r.ok || r.label === 'Quy trình lập và duyệt') && <button onClick={r.fix}>{r.fixLabel}</button>}</td></tr>)}
        </tbody></table>
      </section>

      <PostingRules roles={roles} />

      <ClosingSets sets={sets} accounts={accounts} reload={async m => { await load(); setInfo(m) }} />

      <section className="panel">
        <h3>Phương pháp tính giá xuất kho</h3>
        <table className="grid"><thead><tr><th>Kho</th><th>Phương pháp hiện hành</th><th>Từ ngày</th></tr></thead><tbody>
          {activeWarehouses.map(w => { const p = w.policies[w.policies.length - 1]
            return <tr key={w.id}><td>{w.code} – {w.name}</td><td>{p ? METHOD_VI[p.method] ?? p.method : <span className="muted">chưa chọn</span>}</td><td>{p ? formatDate(p.effectiveFrom) : ''}</td></tr> })}
        </tbody></table>
        <p className="muted">Phương pháp chỉ đổi được từ ngày đầu một năm tài chính, khi kho chưa có nghiệp vụ từ ngày đó (nguyên tắc nhất quán). <button className="link" onClick={() => go('stock')}>Chọn / đổi ở Kho & vật tư</button></p>
      </section>
    </>
  )
}
