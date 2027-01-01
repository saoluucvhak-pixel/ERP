import { test } from 'node:test'
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { MODULES } from './appmodules.ts'
import { canOpenScreen } from './screenaccess.ts'
import { DETAIL_COLUMNS, ONE_DAY, SUMMARY_COLUMNS, detailRows, differs, gaps, goTo, isCut, openingFull, scopeQuery, sumStrings, summaryRows, visible, visibleLines, withFull, type ReconcileItem, type ReconcileLine, type ReconcileStatus, type ReconcileTarget } from './reconcile.ts'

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
  const items = withFull([cut, item('B', 'Matched', [])], { A: { scope: 'k', item: full } }, 'k')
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

test('ERP 26: tổng hợp theo lọc cộng được từ chi tiết theo lọc (mục có lệch 100 và chờ 30)', () => {
  const a = { ...item('A', 'Difference', [line('Difference', { difference: '100' }), line('CarryOver', { difference: '30', target: target({ screen: 'stock', openType: 'stockDocument', openId: 'd1' }) })]), wrongCount: 1, amount: '100', pendingAmount: '30', netAmount: '100' }
  const at = (h: string) => SUMMARY_COLUMNS.findIndex(c => c.header.startsWith(h))
  const [pending] = summaryRows([a], 'pending'), details = detailRows([a], 'pending')
  assert.deepEqual([pending[at('Chứng từ')], pending[at('Tổng số dòng')], pending[at('Tiền chênh lệch')], pending[at('Chênh ròng')], pending[at('Tiền chờ')]], ['0', '1', '0', '0', '30'])
  assert.equal(details.length, 1); assert.equal(details[0][7], '30')
  assert.match(String(pending[at('Số liệu')]), /theo bộ lọc Chờ xử lý/)
  const [all] = summaryRows([a])
  assert.deepEqual([all[at('Chứng từ')], all[at('Tổng số dòng')], all[at('Tiền chênh lệch')], all[at('Tiền chờ')]], ['1', '2', '100', '30'])
  assert.equal(sumStrings(['0.5', '-1.25', '10']), '9.25'); assert.equal(sumStrings([]), '0'); assert.equal(sumStrings(['-3', '1']), '-2')
})

test('ERP 26: mục tải đủ chỉ thay vào đúng kỳ và đúng phiên bản dữ liệu; phản hồi của kỳ cũ hay dữ liệu đã đổi bị bỏ', () => {
  const a = item('A', 'Difference', [line('Difference')], 2), full = { ...item('A', 'Difference', [line('Difference'), line('Warning')]), amount: '800', dataVersion: 'v1' }
  assert.equal(withFull([a], { A: { scope: 'period=A', item: full } }, 'period=B', 'v1')[0], a)
  assert.equal(withFull([a], { A: { scope: 'period=B', item: full } }, 'period=B', 'v1')[0], full)
  assert.equal(withFull([a], { A: { scope: 'period=B', item: full } }, 'period=B', 'v2')[0], a)
  assert.equal(differs(full, 'v2'), true); assert.equal(differs(full, 'v1'), false); assert.equal(differs(full, null), false)
})

test('ERP 26: mục thiếu dòng ở ngưỡng 199/200/201, 4.999/5.000/5.001 nhờ cờ của máy chủ; biên bản thiếu ghi rõ và không ký', () => {
  const sized = (n: number, count: number, truncated = false) => ({ ...item('A', 'Warning', Array.from({ length: n }, () => line('Warning')), count), truncated })
  assert.deepEqual([sized(199, 200), sized(200, 200), sized(200, 201)].map(isCut), [true, false, true])
  assert.deepEqual([sized(4999, 5000), sized(5000, 5000), sized(5000, 5000, true)].map(isCut), [true, false, true])
  assert.deepEqual(gaps([sized(5000, 5000)]), [])
  const g = gaps([{ ...sized(5000, 5000, true), title: 'Kho và sổ cái' }])
  assert.match(g[0], /không dùng để ký/); assert.match(g[1], /Kho và sổ cái: đã xuất 5000 trên 5000 dòng, máy chủ chưa liệt kê hết/)
})

test('ERP 26: đi tới công nợ mang tài khoản và đối tượng để chọn đúng dòng', () => {
  assert.deepEqual(goTo(target({ screen: 'arap', kind: 'Sales', accountId: 'a1', partnerId: 'p1' }), range), { screen: 'arap', kind: 'Sales', intent: { debt: { accountId: 'a1', partnerId: 'p1' }, list: range } })
  assert.deepEqual(goTo(target({ screen: 'arap', kind: 'Purchase', accountId: 'a2' }), range).intent, { debt: { accountId: 'a2' }, list: range })
  const screen = readFileSync(new URL('./Reports.tsx', import.meta.url), 'utf8')
  assert.match(screen, /navStore\.intent\?\.debt/); assert.match(screen, /useState\(debt\?\.accountId/); assert.match(screen, /useState\(debt\?\.partnerId/)
})

test('ERP 26: biên bản số dư ban đầu tải đủ mục dùng lại của trung tâm tại ngày cắt (dòng 201 không mất)', async () => {
  const cut = { ...item('OPENING_SUBLEDGER', 'Difference', Array.from({ length: 200 }, () => line('Difference')), 201), title: 'Công nợ đầu kỳ' }
  const own = item('OPENING_CUTOFF', 'Matched', [])
  const asked: string[] = []
  const all = await openingFull([cut, own], '2026-01-01', async (code, day) => { asked.push(`${code}@${day}`); return item(code, 'Difference', Array.from({ length: 201 }, () => line('Difference'))) })
  assert.deepEqual(asked, ['SUBLEDGER@2026-01-01'])
  assert.deepEqual([all[0].code, all[0].title, all[0].lines.length, detailRows(all, 'all').length], ['OPENING_SUBLEDGER', 'Công nợ đầu kỳ', 201, 201])
})

test('ERP31: từ chối phiên bản kho mới cùng số dòng', async () => {
  const i = { ...item('OPENING_INVENTORY', 'Difference', [line('Difference')], 2), dataVersion: 'A' }
  await assert.rejects(openingFull([i], '2026-01-01', async () => ({ ...i, dataVersion: 'B' })), /thay đổi/)
})
