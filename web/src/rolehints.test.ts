import test from 'node:test'
import assert from 'node:assert/strict'
import { roleHints, setupFix } from './rolehints.ts'

const a = (code: string, name = '', isPostable = true) => ({ id: `id${code}`, code, name, isPostable, isActive: true })
const codes = (roles: string[], list: ReturnType<typeof a>[]) => Object.fromEntries(Object.entries(roleHints(roles, list)).map(([k, v]) => [k, v.slice(2)]))

test('gợi ý tài khoản cho vai trò theo số hiệu của chế độ đang dùng', () => {
  const tt99 = [a('131'), a('331', '', false), a('3311'), a('3318', 'Hàng về chưa có hóa đơn'), a('1331'), a('1332'), a('33311'), a('511'), a('521'), a('632'), a('641', '', false), a('6411'), a('6421'), a('3385'), a('3386', 'Bảo hiểm thất nghiệp')]
  assert.deepEqual(codes(['AR_TRADE', 'AP_TRADE', 'GRNI', 'VAT_INPUT', 'VAT_OUTPUT', 'SALES_REVENUE', 'SALES_RETURNS', 'COGS', 'PAYROLL_EXPENSE_GENERAL', 'PAYROLL_UI_PAYABLE'], tt99),
    { AR_TRADE: '131', AP_TRADE: '3311', GRNI: '3318', VAT_INPUT: '1331', VAT_OUTPUT: '33311', SALES_REVENUE: '511', SALES_RETURNS: '521', COGS: '632', PAYROLL_EXPENSE_GENERAL: '6421', PAYROLL_UI_PAYABLE: '3386' })
  const tt133 = [a('131'), a('331'), a('6421', 'Chi phí bán hàng'), a('6422'), a('3385', 'Bảo hiểm thất nghiệp'), a('511', '', false), a('5111'), a('5112')]
  assert.deepEqual(codes(['AP_TRADE', 'PAYROLL_EXPENSE_GENERAL', 'PAYROLL_UI_PAYABLE', 'SALES_REVENUE', 'SALES_RETURNS'], tt133), { AP_TRADE: '331', PAYROLL_EXPENSE_GENERAL: '6422', PAYROLL_UI_PAYABLE: '3385' })
})

test('nhóm lương sản xuất, phân xưởng, công trình gợi ý 622, 6271, 2412; TT133 không có 622 thì để trống', () => {
  const roles = ['PAYROLL_EXPENSE_DIRECT_LABOR', 'PAYROLL_EXPENSE_FACTORY_OVERHEAD', 'PAYROLL_EXPENSE_CONSTRUCTION']
  assert.deepEqual(codes(roles, [a('622'), a('627', '', false), a('6271'), a('6272'), a('2411'), a('2412')]), { PAYROLL_EXPENSE_DIRECT_LABOR: '622', PAYROLL_EXPENSE_FACTORY_OVERHEAD: '6271', PAYROLL_EXPENSE_CONSTRUCTION: '2412' })
  assert.deepEqual(codes(roles, [a('154'), a('2412')]), { PAYROLL_EXPENSE_CONSTRUCTION: '2412' })
})

test('tài khoản tổng hợp chỉ có một chi tiết thì gợi ý chi tiết đó; nhiều chi tiết hoặc đã ngừng dùng thì để trống', () => {
  assert.deepEqual(codes(['AR_TRADE'], [a('131', '', false), a('1311')]), { AR_TRADE: '1311' })
  assert.deepEqual(codes(['AR_TRADE'], [a('131', '', false), a('1311'), a('1312')]), {})
  assert.deepEqual(codes(['AR_TRADE'], [{ ...a('131'), isActive: false }]), {})
})

test('lỗi do thiếu thiết lập dẫn đúng tab', () => {
  assert.equal(setupFix('RULE_ROLE_UNMAPPED'), 'roles')
  assert.equal(setupFix('RULE_MISSING'), 'auto')
  assert.equal(setupFix('COSTING_POLICY_MISSING'), 'stock')
  assert.equal(setupFix('PERIOD_NOT_FOUND'), 'years')
  assert.equal(setupFix('FORBIDDEN'), null)
})
