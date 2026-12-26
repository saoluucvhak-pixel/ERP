import { eventLabel } from './cashevents.ts'
import { TYPE_VI } from './labels.ts'

export interface PostingRule { id: string; code: string; version: number; documentType: string; businessEvent: string; effectiveFrom: string; effectiveTo: string | null; status: string; definitionJson: string; testCasesJson: string; description: string | null }
export interface RuleTestRun { ruleId: string; version: number; passed: boolean; ranAt: string; cases: { name: string; passed: boolean; detail: string | null }[] }
interface RuleLine { side: string; account: string; partner?: string | null; settle?: string | null }

/** Một nguồn tài khoản của quy tắc, viết bằng lời. `roles`: vai trò → tài khoản công ty đã ánh xạ. */
function sourceText(source: string, roles: ReadonlyMap<string, string | null>) {
  if (source === 'DOC:MAIN_ACCOUNT') return 'tài khoản tiền chọn trên chứng từ'
  if (source === 'LINE:COUNTER_ACCOUNT') return 'tài khoản đối ứng của từng dòng'
  if (!source.startsWith('ROLE:')) return source
  const role = source.slice(5), account = roles.get(role)
  return account ? `${account} (vai trò ${role})` : `vai trò ${role}, chưa ánh xạ`
}
/** "Nợ …" và "Có …" của một quy tắc. Nội dung không đọc được thì trả null để màn hình nói rõ, không đoán. */
export function ruleLines(definitionJson: string, roles: ReadonlyMap<string, string | null>): string[] | null {
  try {
    const lines = (JSON.parse(definitionJson) as { lines?: RuleLine[] }).lines
    if (!Array.isArray(lines) || lines.length === 0) return null
    return lines.map(l => `${l.side === 'D' ? 'Nợ' : 'Có'} ${l.account.split('|').map(a => sourceText(a.trim(), roles)).join(', nếu trống thì ')}${l.partner ? ', theo đối tượng' : ''}${l.settle ? ', trừ vào khoản nợ được chọn' : ''}`)
  } catch { return null }
}
export const ruleTitle = (r: Pick<PostingRule, 'documentType' | 'businessEvent'>) => `${TYPE_VI[r.documentType] ?? r.documentType}: ${eventLabel(r.documentType, r.businessEvent)}`
export const testCount = (testCasesJson: string) => { try { const t = JSON.parse(testCasesJson) as unknown; return Array.isArray(t) ? t.length : 0 } catch { return 0 } }
