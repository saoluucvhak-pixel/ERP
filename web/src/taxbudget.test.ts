import assert from 'node:assert/strict'
import test from 'node:test'
import { signedLines } from './budgetcheck.ts'
import { checkLinks } from './closecheck.ts'
import { roleHints } from './rolehints.ts'
import { canCreateAt, canOpenScreen } from './screenaccess.ts'
import { apportionRows, budgetLinesBody, budgetSteps, centerChoices, currentYear, deferredBody, descendants, emptyBudgetLine, fiscalYearsOf, offsetBody, rateAt, resourceBlocked, withholdingInput,
  type Apportionment, type CostCenter, type DeferredDraft, type ResourceMonth, type ResourceSource } from './taxbudget.ts'

const cc = (id: string, parentId: string | null, level: number, isActive = true): CostCenter => ({ id, code: id.toUpperCase(), name: `Bộ phận ${id}`, parentId, isActive, level, rowVersion: 1 })

test('bộ phận: thụt theo cấp, ẩn bộ phận ngừng dùng trừ bộ phận đang giữ, không chọn con cháu làm cấp trên', () => {
  const all = [cc('a', null, 0), cc('b', 'a', 1), cc('c', 'b', 2), cc('d', null, 0, false)]
  assert.deepEqual(centerChoices(all, '').map(c => c.name), ['Bộ phận a', '· Bộ phận b', '· · Bộ phận c'])
  assert.ok(centerChoices(all, 'd').some(c => c.id === 'd'), 'bộ phận đang gắn vẫn hiện dù đã ngừng dùng')
  assert.deepEqual([...descendants(all, 'a')].sort(), ['a', 'b', 'c'])
  assert.deepEqual([...descendants(all, 'c')], ['c'])
})

test('ngân sách: dòng trống bị bỏ, lỗi báo đúng dòng, kỳ để trống là cả năm', () => {
  const ok = budgetLinesBody([{ accountId: 'A', costCenterId: '', periodNo: '', amount: '1.500.000', note: '' }, emptyBudgetLine(), { accountId: 'B', costCenterId: 'C1', periodNo: '3', amount: '0', note: ' quý 1 ' }])
  assert.deepEqual(ok.errors, [])
  assert.deepEqual(ok.lines, [{ accountId: 'A', costCenterId: null, periodNo: null, amount: '1500000', note: null }, { accountId: 'B', costCenterId: 'C1', periodNo: 3, amount: '0', note: 'quý 1' }])
  const bad = budgetLinesBody([{ accountId: '', costCenterId: '', periodNo: '13', amount: 'abc', note: '' }])
  assert.deepEqual(bad.errors, ['Dòng 1: chưa chọn tài khoản.', 'Dòng 1: số tiền không hợp lệ.', 'Dòng 1: kỳ phải từ 1 đến 12, để trống là cả năm.'])
  assert.deepEqual(budgetLinesBody([emptyBudgetLine()]).errors, ['Chưa có dòng ngân sách nào.'])
})

test('ngân sách: bước được phép theo trạng thái; bản đã duyệt chỉ hủy, bản đã thay không làm gì', () => {
  assert.deepEqual(budgetSteps('Draft'), ['edit', 'submit', 'cancel'])
  assert.deepEqual(budgetSteps('Submitted'), ['return', 'approve', 'cancel'])
  assert.deepEqual(budgetSteps('Approved'), ['cancel'])
  assert.deepEqual([budgetSteps('Superseded'), budgetSteps('Cancelled')], [[], []])
})

test('kiểm tra ngân sách: Nợ là số dương, Có là số âm, dòng thiếu tài khoản hoặc số 0 bị bỏ', () => {
  assert.deepEqual(signedLines([{ accountId: 'X', side: 'D', amount: '100', costCenterId: 'C' }, { accountId: 'Y', side: 'C', amount: '40' }, { accountId: '', side: 'D', amount: '5' }, { accountId: 'Z', side: 'D', amount: '0' }, { accountId: 'W', side: 'D', amount: null }]),
    [{ accountId: 'X', amount: '100', costCenterId: 'C' }, { accountId: 'Y', amount: '-40', costCenterId: null }])
})

const draft = (p: Partial<DeferredDraft>): DeferredDraft => ({ direction: 'Expense', sourceAccountId: 'S', journalLineId: 'L', totalAmount: '12.000.000', startDate: '2026-01-01', months: '12', endDate: '', method: 'Monthly', targetAccountId: 'T', costCenterId: '', description: 'Bảo hiểm', contractRef: '', ...p })
test('lịch phân bổ: khai số kỳ hoặc ngày kết thúc, không cả hai; số tiền đọc theo cách chung', () => {
  assert.deepEqual(deferredBody(draft({})).body, { direction: 'Expense', journalLineId: 'L', totalAmount: '12000000', startDate: '2026-01-01', targetAccountId: 'T', description: 'Bảo hiểm', endDate: null, months: 12, method: 'Monthly', contractRef: null, costCenterId: null })
  assert.deepEqual(deferredBody(draft({ months: '', endDate: '' })).errors, ['Khai số kỳ hoặc ngày kết thúc.'])
  assert.deepEqual(deferredBody(draft({ endDate: '2026-12-31' })).errors, ['Chỉ khai một trong hai: số kỳ hoặc ngày kết thúc.'])
  assert.deepEqual(deferredBody(draft({ months: '0', journalLineId: '' })).errors, ['Chọn dòng chứng từ gốc.', 'Số kỳ phải là số nguyên dương.'])
  assert.equal(deferredBody(draft({ months: '', endDate: '2026-06-30', method: 'Daily' })).body?.endDate, '2026-06-30')
})

test('khấu trừ GTGT: gửi kèm dấu của lần xem trước và chế độ quyết toán năm', () => {
  assert.deepEqual(offsetBody({ periodId: 'P', quarterly: false, annual: true, inputs: [], outputs: ['O'], fingerprint: 'F' }), { periodId: 'P', quarterly: false, annual: true, inputAccountIds: null, outputAccountIds: ['O'], fingerprint: 'F' })
  const a: Apportionment = { from: '2026-01-01', to: '2026-12-31', annual: true, taxableRevenue: '600', exemptRevenue: '400', totalRevenue: '1000', deductiblePercent: '60', sharedVat: '100', exemptVat: '10', target: '50', alreadyBooked: '20', nonDeductible: '30', note: '' }
  const rows = apportionRows(a)
  assert.equal(rows.length, 8)
  assert.deepEqual(rows.at(-1), ['Kết chuyển vào chi phí lần này', '30'])
})

test('thuế tài nguyên: biểu giá hiệu lực là biểu mới nhất chưa hủy, tháng thiếu số liệu hoặc đã có chứng từ thì không lập chứng từ', () => {
  const s = { rates: [{ id: '1', effectiveFrom: '2025-01-01', voided: false }, { id: '2', effectiveFrom: '2026-07-01', voided: false }, { id: '3', effectiveFrom: '2026-03-01', voided: true }] } as unknown as ResourceSource
  assert.equal(rateAt(s, '2026-06-30')?.id, '1')
  assert.equal(rateAt(s, '2026-07-01')?.id, '2')
  assert.equal(rateAt(s, '2024-12-31'), null)
  const m = (problem: string | null, voucherId: string | null) => ({ rows: [{ problem }], voucherId }) as unknown as ResourceMonth
  assert.deepEqual([resourceBlocked(m(null, null)), resourceBlocked(m('Chưa có biểu giá', null)), resourceBlocked(m(null, 'V'))], [false, true, true])
})

test('thuế nhà thầu: tiền đồng gửi số tiền, ngoại tệ gửi nguyên tệ và tỷ giá', () => {
  const base = { termId: 'T', taxDate: '2026-12-01', amount: '', currency: '', foreignAmount: '', exchangeRate: '', description: '' }
  assert.deepEqual(withholdingInput({ ...base, amount: '100.000.000' }).input, { termId: 'T', taxDate: '2026-12-01', amount: '100000000', currency: null, foreignAmount: null, exchangeRate: null, description: null })
  assert.deepEqual(withholdingInput({ ...base, currency: 'usd', foreignAmount: '1.000', exchangeRate: '25.400' }).input, { termId: 'T', taxDate: '2026-12-01', amount: null, currency: 'USD', foreignAmount: '1000', exchangeRate: '25400', description: null })
  assert.deepEqual(withholdingInput({ ...base, termId: '', currency: 'USD' }).errors, ['Chọn điều khoản thuế nhà thầu.', 'Khai số nguyên tệ và tỷ giá.'])
})

test('năm tài chính suy từ kỳ, năm mới nhất đứng đầu; năm không trùng năm dương lịch ghi hai mốc', () => {
  const p = (fy: string, n: number, start: string, end: string) => ({ id: `${fy}${n}`, fiscalYearId: fy, periodNo: n, startDate: start, endDate: end, status: 'Open' })
  const years = fiscalYearsOf([p('A', 2, '2025-02-01', '2025-02-28'), p('A', 1, '2025-01-01', '2025-01-31'), p('A', 12, '2025-12-01', '2025-12-31'), p('B', 1, '2026-04-01', '2026-04-30'), p('B', 12, '2027-03-01', '2027-03-31')])
  assert.deepEqual(years.map(y => [y.id, y.label]), [['B', '2026-04 đến 2027-03'], ['A', 'Năm 2025']])
  assert.deepEqual(years[1].periods.map(x => x.periodNo), [1, 2, 12])
  assert.equal(currentYear(years, '2025-06-15')?.id, 'A')
  assert.equal(currentYear(years, '2030-01-01')?.id, 'B')
})

test('bảng kiểm đóng kỳ mở Lịch phân bổ đúng kỳ', () => {
  assert.deepEqual(checkLinks('DEFERRED_SCHEDULE', 'deferred', { id: 'P', startDate: '2026-03-01', endDate: '2026-03-31' }), [{ label: 'Mở', screen: 'deferred', kind: undefined, intent: { periodId: 'P' } }])
})

test('gợi ý vai trò thuế tài nguyên, phí thu hộ, tiền phạt, thuế GTGT nhà thầu theo số hiệu; chi phí thuế không được khấu trừ và TNDN nhà thầu để trống', () => {
  const a = (code: string) => ({ id: `id${code}`, code, name: '', isPostable: true, isActive: true })
  const hints = roleHints(['RESOURCE_TAX_PAYABLE', 'PASSTHROUGH_FEE_PAYABLE', 'TAX_PENALTY_EXPENSE', 'FCT_VAT_PAYABLE', 'FCT_CIT_PAYABLE', 'VAT_NON_DEDUCTIBLE_EXPENSE'], [a('3336'), a('3339'), a('811'), a('33311'), a('3338'), a('632')])
  assert.deepEqual(hints, { RESOURCE_TAX_PAYABLE: 'id3336', PASSTHROUGH_FEE_PAYABLE: 'id3339', TAX_PENALTY_EXPENSE: 'id811', FCT_VAT_PAYABLE: 'id33311' })
})

test('quyền mở màn mới khớp quyền máy chủ đòi khi đọc; người chỉ xem báo cáo không lập được', () => {
  const has = (...p: string[]) => (x: string) => p.includes(x)
  for (const s of ['costpnl', 'budgets', 'deferred', 'resourcetax', 'withholding']) assert.ok(canOpenScreen(s, has('report.view')), s)
  assert.ok(canOpenScreen('costcenters', has('catalog.manage')) && canCreateAt('costcenters', has('catalog.manage')))
  assert.ok(!canCreateAt('costcenters', has('report.view')) && !canCreateAt('deferred', has('report.view')) && !canCreateAt('budgets', has('report.view')))
  assert.ok(canOpenScreen('resourcetax', has('tax.prepare')) && canCreateAt('resourcetax', has('tax.prepare')))
  assert.ok(!canOpenScreen('costpnl', has('voucher.create')), 'báo cáo theo bộ phận đòi quyền xem báo cáo')
})

test('dòng hóa đơn bán là khoản thu hộ: gửi mặt hàng phí, không gửi tài khoản, không nhận thuế suất; bộ phận đi theo dòng', async () => {
  const { emptyLine, lineInput } = await import('./invoiceLines.ts')
  const fee = { ...emptyLine(), price: '5.000', qty: '10', feeItemId: 'FEE', costCenterId: 'C1' }
  assert.deepEqual(lineInput(fee, 0, [fee], []), { unitPrice: '5000', vatRate: null, description: null, discountPercent: null, discountAmount: null, costCenterId: 'C1', basis: 'Quantity', quantity: '10', accountId: null, itemId: 'FEE', isPassThroughFee: true })
  assert.throws(() => lineInput({ ...fee, vat: '5' }, 0, [fee], []), /không chịu thuế GTGT/)
  const plain = { ...emptyLine(), price: '1', qty: '1', accountId: 'A' }
  assert.ok(!('costCenterId' in lineInput(plain, 0, [plain], [])), 'dòng không gắn bộ phận giữ nguyên nội dung gửi cũ')
})
