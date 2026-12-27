import test from 'node:test'
import assert from 'node:assert/strict'
import { yearResultsToShow, type YearResultRow } from './yearresults.ts'

const row = (yearCode: string, state: YearResultRow['state'], balance = '100'): YearResultRow =>
  ({ fiscalYearId: yearCode, yearCode, startDate: `${yearCode}-01-01`, previousYearCode: null, balance, fromOpeningEntry: false, message: '', warning: null, fingerprint: 'x', state, lines: [], vouchers: [] })
const shown = (...rows: YearResultRow[]) => yearResultsToShow(rows, '2026-12-26').map(r => r.yearCode)

test('Chuyển lãi lỗ đầu năm: chỉ hiện năm đã bắt đầu và còn việc phải làm', () => {
  assert.deepEqual(shown(row('2027', 'WaitingForLock'), row('2026', 'Ready')), ['2026'], 'năm sau chưa bắt đầu thì chưa nhắc')
  assert.deepEqual(shown(row('2026', 'Nothing', '0'), row('2025', 'Nothing', '0')), [])
  assert.deepEqual(shown(row('2026', 'NotConfigured', '0')), [], 'công ty không tách 421 thì không nhắc khai tài khoản')
  assert.deepEqual(shown(row('2026', 'NotConfigured')), ['2026'])
})

test('Chuyển lãi lỗ đầu năm: năm cũ đã xong hoặc đã khóa thì ẩn, năm cũ lệch số vẫn hiện', () => {
  assert.deepEqual(shown(row('2024', 'Done'), row('2026', 'Done'), row('2025', 'FirstPeriodLocked')), ['2026'])
  assert.deepEqual(shown(row('2026', 'Done'), row('2025', 'Mismatch')), ['2026', '2025'])
})

test('Chuyển lãi lỗ đầu năm: mở đúng mục này từ ô tìm kiếm thì năm gần nhất luôn hiện', () => {
  const asked = (...rows: YearResultRow[]) => yearResultsToShow(rows, '2026-12-26', true).map(r => r.yearCode)
  assert.deepEqual(asked(row('2025', 'Nothing', '0'), row('2026', 'Nothing', '0'), row('2027', 'Nothing', '0')), ['2026'])
})
