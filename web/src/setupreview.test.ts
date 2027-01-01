import test from 'node:test'
import assert from 'node:assert/strict'
import { readdirSync, readFileSync } from 'node:fs'
import type { Account, Period } from './api.ts'
import { canSaveSet, copySteps, setBody, TEMPLATES, stepForms, type RuleSet } from './closingrules.ts'
import { EMPTY_FORM } from './reportdef.ts'
import type { Run } from './reportrun.ts'
import { explainTags, REPORT_TAGS, tagMeaning } from './reporttags.ts'
import { definitionBody, placeProblems, runTroubles, trialPeriods } from './reporttrial.ts'
import { ruleLines, ruleTitle, testCount } from './ruletext.ts'
import { stepTarget } from './setupsteps.ts'

const line = (code: string, name = '', formula: string | null = null) => ({ code, name, formula, indent: 0, bold: false, note: null })
const account = (code: string, more: Partial<Account> = {}) => ({ id: `id-${code}`, code, name: code, isPostable: true, isActive: true, ...more }) as Account

test('Chạy thử: bỏ dòng trống, giữ dòng chỉ có công thức, và báo lỗi về đúng dòng trên màn', () => {
  const d = { ...EMPTY_FORM, lines: [line('10', 'A', 'BAL_D(1*)'), line(' '), line('', '', 'SAI('), line('20', 'B', 'SAI2(')] }
  assert.deepEqual(definitionBody(d).lines.map(l => l.formula), ['BAL_D(1*)', 'SAI(', 'SAI2('])
  const at = placeProblems(d, [
    { area: 'Line', index: 1, code: null, message: 'x' }, { area: 'Line', index: 2, code: '20', message: 'y' }, { area: 'Line', index: 2, code: '20', message: 'z' },
    { area: 'Check', index: 0, code: null, message: 'k' }, { area: 'Header', index: null, code: null, message: 'h' }, { area: 'Line', index: 9, code: null, message: 'lạc' }])
  assert.deepEqual([...at.lines], [[2, ['x']], [3, ['y', 'z']]])
  assert.deepEqual([...at.checks], [[0, ['k']]])
  assert.deepEqual(at.general, ['h', 'lạc'])
})

test('Kỳ chạy thử: năm mới nhất trước, mỗi năm có dòng cả năm kể cả niên độ lệch', () => {
  const p = (fiscalYearId: string, startDate: string, endDate: string) => ({ id: startDate, fiscalYearId, periodNo: 1, startDate, endDate, status: 'Open' }) as Period
  const list = trialPeriods([p('a', '2025-05-01', '2025-05-31'), p('a', '2025-04-01', '2025-04-30'), p('b', '2026-04-01', '2026-04-30')])
  assert.deepEqual(list.map(x => x.label), ['Cả năm tài chính 01/04/2026 đến 30/04/2026', 'Tháng 04/2026', 'Cả năm tài chính 01/04/2025 đến 31/05/2025', 'Tháng 04/2025', 'Tháng 05/2025'])
  assert.deepEqual([list[2].from, list[2].to], ['2025-04-01', '2025-05-31'])
})

test('Lỗi khi có số liệu được gọi theo mã dòng và quy tắc', () => {
  const run = { lines: [{ code: '10', lineNo: 1, error: null }, { code: '20', lineNo: 2, error: 'nhiều Nợ nhiều Có' }], checks: [{ rule: 'LINE(1)=LINE(2)', passed: false, error: null }, { rule: 'ok', passed: true, error: null }] } as unknown as Run
  assert.deepEqual(runTroubles(run), ['Mã số 20: nhiều Nợ nhiều Có', 'Quy tắc LINE(1)=LINE(2): hai vế không bằng nhau'])
})

test('Trợ giúp giải nghĩa mọi nhãn mà bộ mẫu TT99, TT133 đi kèm có dùng', () => {
  const used = new Set<string>()
  for (const dir of ['TT99-2025', 'TT133-2016']) {
    const root = new URL(`../../legal/${dir}/`, import.meta.url)
    for (const f of readdirSync(root).filter(f => /^mau-.*\.json$/.test(f)))
      for (const l of (JSON.parse(readFileSync(new URL(f, root), 'utf8')) as { lines: { formula: string | null }[] }).lines)
        for (const m of (l.formula ?? '').matchAll(/\[([^\]]+)\]/g)) for (const t of m[1].split(',')) used.add(t.trim().replace('!', ''))
  }
  assert.ok(used.size > 10)
  assert.deepEqual([...used].filter(t => !tagMeaning(t)), [])
  assert.deepEqual(REPORT_TAGS.filter(t => t.common).map(t => t.tag), ['DH', 'TDT', 'HCSD', 'DGL', 'TLTS', 'LV', 'KH', 'DT', 'BDSDT'])
  assert.match(explainTags(['LV', 'LA']), /^LV: .+\nLA$/)
})

test('Nhân bản bộ kết chuyển: đủ các bước, tài khoản không còn dùng thì để trống và nêu tên', () => {
  const accounts = [account('911'), account('515'), account('635', { isActive: false }), account('4212')]
  const set = { steps: [{ sequence: 1, description: 'CL', sourcePrefixes: '413', targetAccountCode: '515', debitTargetAccountCode: '635' }, { sequence: 2, description: 'DT', sourcePrefixes: '511', targetAccountCode: '911', debitTargetAccountCode: null }] } as RuleSet
  const c = copySteps(accounts, set)
  assert.deepEqual(c.steps.map(s => [s.description, s.sourcePrefixes, s.targetId, s.debitTargetId]), [['CL', '413', 'id-515', ''], ['DT', '511', 'id-911', '']])
  assert.deepEqual(c.missing, ['635'])
  assert.equal(stepForms(accounts, TEMPLATES[0].steps).steps.length, 4)
})

test('Gửi bộ kết chuyển: mã tài khoản lấy từ ô chọn, thiếu bước hoặc ngày ngược thì không lưu', () => {
  const accounts = [account('911')], step = { description: ' DT ', sourcePrefixes: ' 511 ', targetId: 'id-911', debitTargetId: '', group: '' }
  const f = { code: ' KC ', from: '2026-01-01', to: '', note: ' ', steps: [step] }
  assert.ok(canSaveSet(f))
  assert.deepEqual(setBody(accounts, f), { code: 'KC', effectiveFrom: '2026-01-01', effectiveTo: null, description: null, steps: [{ description: 'DT', sourcePrefixes: '511', targetAccountCode: '911', debitTargetAccountCode: null, resultGroup: null }] })
  assert.equal(setBody(accounts, { ...f, steps: [{ ...step, group: 'Revenue' }] }).steps[0].resultGroup, 'Revenue')
  assert.ok(!canSaveSet({ ...f, to: '2025-12-31' }) && !canSaveSet({ ...f, steps: [{ ...step, targetId: '' }] }) && !canSaveSet({ ...f, steps: [] }))
})

test('Quy tắc hạch toán mẫu viết bằng lời, vai trò chưa ánh xạ thì nói rõ', () => {
  const json = JSON.stringify({ lines: [{ side: 'D', account: 'DOC:MAIN_ACCOUNT|ROLE:CASH_DEFAULT' }, { side: 'C', account: 'ROLE:AR_TRADE', partner: 'DOC:PARTNER', settle: 'LINE:SETTLE' }] })
  assert.deepEqual(ruleLines(json, new Map([['AR_TRADE', '131']])), ['Nợ tài khoản tiền chọn trên chứng từ, nếu trống thì vai trò CASH_DEFAULT, chưa ánh xạ', 'Có 131 (vai trò AR_TRADE), theo đối tượng, trừ vào khoản nợ được chọn'])
  assert.equal(ruleLines('hỏng', new Map()), null)
  assert.equal(ruleTitle({ documentType: 'CR', businessEvent: 'CUSTOMER_RECEIPT' }), 'Phiếu thu: Thu tiền khách hàng')
  assert.deepEqual([testCount('[{},{}]'), testCount('x')], [2, 0])
})

test('Danh sách thiết lập: mỗi việc có chỗ xử lý, số dư đầu kỳ đợi năm tài chính', () => {
  for (const k of ['regime', 'accounts', 'roles', 'stock', 'closing', 'approval', 'operation', 'opening']) assert.ok(stepTarget(k, true), k)
  assert.equal(stepTarget('vat', true), null)
  assert.deepEqual(stepTarget('opening', false), { tab: 'years', label: 'Mở Năm tài chính' })
  assert.deepEqual(stepTarget('opening', true), { screen: 'opening', label: 'Mở Số dư ban đầu' })
})
