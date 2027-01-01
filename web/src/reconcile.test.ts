import { test } from 'node:test'
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { MODULES } from './appmodules.ts'
import { canOpenScreen } from './screenaccess.ts'
import { DETAIL_COLUMNS, ONE_DAY, SUMMARY_COLUMNS, detailRows, goTo, isCut, scopeQuery, summaryRows, visible, visibleLines, withFull, type ReconcileItem, type ReconcileLine, type ReconcileStatus, type ReconcileTarget } from './reconcile.ts'

const range = { from: '2026-03-01', to: '2026-03-31' }
const target = (t: Partial<ReconcileTarget> & { screen: string }): ReconcileTarget => ({ kind: null, openType: null, openId: null, tab: null, accountId: null, periodId: null, reportId: null, from: null, ...t })
const line = (status: ReconcileStatus, more: Partial<ReconcileLine> = {}): ReconcileLine => ({ status, check: 'Phép', reference: 'CT1', date: '2026-03-05', left: '100', right: '40', difference: '60', unit: null, note: 'Vì sao', target: target({ screen: 'vouchers' }), ...more })
const item = (code: string, status: ReconcileStatus, lines: ReconcileLine[], count = lines.length): ReconcileItem => ({ code, group: 1, title: `Mục ${code}`, status, count, wrongCount: lines.filter(l => l.status === 'Difference').length, amount: '60', pendingAmount: '0', detail: 'Đã so', lines })

test('mỗi dòng lệch mở đúng chứng từ, đúng chiều; không có chứng từ thì mở đúng tab, tài khoản, mẫu, kỳ', () => {
  assert.deepEqual(goTo(target({ screen: 'trade', kind: 'Purchase', openType: 'invoice', openId: 'i1' }), range), { screen: 'trade', kind: 'Purchase', intent: { open: { type: 'invoice', id: 'i1' } } })
  assert.deepEqual(goTo(target({ screen: 'stock', openType: 'stockDocument', openId: 'd1' }), range).intent, { open: { type: 'stockDocument', id: 'd1' }, stockTab: 'docs' })
  assert.deepEqual(goTo(target({ screen: 'ledger', accountId: 'a1' }), range).intent, { ledger: { accountId: 'a1', ...range } })
  assert.deepEqual(goTo(target({ screen: 'reports', reportId: 'r1', from: '2026-01-01' }), range).intent, { report: { definitionId: 'r1', from: '2026-01-01', to: '2026-03-31' } })
  assert.deepEqual(goTo(target({ screen: 'stock', tab: 'costing' }), range).intent, { stockTab: 'costing', list: range })
  assert.deepEqual(goTo(target({ screen: 'bank', tab: 'recon' }), range).intent, { tab: 'recon', list: range })
  assert.deepEqual(goTo(target({ screen: 'setup', tab: 'roles' }), range).intent, { setupTab: 'roles' })
  assert.deepEqual(goTo(target({ screen: 'production', periodId: 'p1' }), range).intent, { periodId: 'p1' })
  assert.equal(goTo(target({ screen: 'payroll' }), range).intent, undefined)
})

test('mọi màn đích máy chủ có thể trả về đều có thật và có khai quyền', () => {
  const dir = new URL('../../src/Hak.Application/Reconciliation/', import.meta.url)
  const code = ['', '.Ledger', '.Documents', '.Reports'].map(p => readFileSync(new URL(`ReconciliationCenterService${p}.cs`, dir), 'utf8')).join('\n')
  const named = new Set([...code.matchAll(/(?:new\(|new ReconcileTarget\(|=> )"([a-z]+)"/g)].map(m => m[1]))
  assert.ok(named.size >= 15, [...named].join())
  const screens = new Set(MODULES.flatMap(m => m.screens))
  assert.deepEqual([...named].filter(s => !screens.has(s)), [])
  assert.equal(canOpenScreen('reconciliation', p => p === 'report.view'), true); assert.equal(canOpenScreen('reconciliation', p => p === 'voucher.view'), false)
  assert.ok(MODULES.find(m => m.key === 'ledger')!.screens.includes('reconciliation'))
})

test('lọc: mục lệch gồm chênh lệch và cảnh báo; khoản chuyển kỳ nằm trong mục lệch vẫn tìm được', () => {
  const mixed = item('A', 'Difference', [line('Difference'), line('CarryOver')]), clean = item('B', 'Matched', []), warn = item('C', 'Warning', [line('Warning')])
  const codes = (f: Parameters<typeof visible>[1]) => [mixed, clean, warn].filter(i => visible(i, f)).map(i => i.code).join('')
  assert.deepEqual([codes('all'), codes('wrong'), codes('pending'), codes('matched')], ['ABC', 'AC', 'A', 'B'])
  assert.deepEqual(visibleLines(mixed.lines, 'wrong').map(l => l.status), ['Difference'])
  assert.deepEqual(visibleLines(mixed.lines, 'pending').map(l => l.status), ['CarryOver'])
})

test('lọc Chờ xử lý: mục có 101 dòng lệch và 1 dòng chờ ở phần chưa tải vẫn hiện, nhờ số đếm của máy chủ', () => {
  const lines = Array.from({ length: 100 }, () => line('Difference'))
  const cut = { ...item('A', 'Difference', lines, 102), carryOverCount: 1 }
  assert.equal(visible(cut, 'pending'), true)
  assert.equal(visible({ ...cut, carryOverCount: 0 }, 'pending'), false)
  assert.equal(isCut(cut), true)
})

test('biên bản Excel: đủ cột, số giữ nguyên từ máy chủ, đơn vị ghi rõ, mục rút gọn được thay bằng bản đủ dòng', () => {
  const cut = item('A', 'Difference', [line('Difference')], 2), full = item('A', 'Difference', [line('Difference'), line('Warning', { unit: 'kg', left: '1234567890123.5' })])
  assert.ok(isCut(cut) && !isCut(full))
  const items = withFull([cut, item('B', 'Matched', [])], { A: full })
  assert.ok(summaryRows(items).every(r => r.length === SUMMARY_COLUMNS.length))
  const rows = detailRows(items, 'all')
  assert.equal(rows.length, 2); assert.ok(rows.every(r => r.length === DETAIL_COLUMNS.length))
  assert.deepEqual([rows[0][8], rows[1][8], rows[1][5]], ['Tiền hạch toán', 'kg', '1234567890123.5'])
})

test('phạm vi: kỳ kế toán, một ngày hoặc khoảng ngày, mỗi lần chỉ gửi một loại', () => {
  const v = { from: '2026-03-01', to: '2026-03-10' }
  assert.deepEqual([scopeQuery({ ...v, periodId: 'p1' }), scopeQuery({ ...v, periodId: ONE_DAY }), scopeQuery({ ...v, periodId: '' })], ['periodId=p1', 'asOf=2026-03-10', 'from=2026-03-01&to=2026-03-10'])
})

test('ERP 26: biên bản tách tiền chênh lệch theo trị tuyệt đối và chênh ròng; mục thiếu chênh ròng ghi 0', () => {
  const swapped = { ...item('LEDGER', 'Difference', [line('Difference', { difference: '-25000000', incident: 'v1' }), line('Difference', { difference: '25000000', incident: 'v1' })]), wrongCount: 1, amount: '25000000', netAmount: '0' }
  const at = (h: string) => SUMMARY_COLUMNS.findIndex(c => c.header.startsWith(h))
  const [row] = summaryRows([swapped])
  assert.deepEqual([row[at('Chứng từ')], row[at('Tiền chênh lệch')], row[at('Chênh ròng')]], ['1', '25000000', '0'])
  assert.equal(summaryRows([item('A', 'Matched', [])])[0][at('Chênh ròng')], '0')
})
