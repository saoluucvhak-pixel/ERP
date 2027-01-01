import assert from 'node:assert/strict'
import test from 'node:test'
import { suggestOpeningDate } from './openingdate.ts'

const p = (fy: string, start: string, end: string) => ({ fiscalYearId: fy, startDate: start, endDate: end })

test('ERP-23: ngày số dư gợi ý theo năm tài chính chứa hôm nay, kể cả niên độ lệch, không ép 01/01', () => {
  const periods = [p('a', '2025-04-01', '2025-04-30'), p('a', '2026-03-01', '2026-03-31'), p('b', '2026-04-01', '2026-04-30'), p('b', '2027-03-01', '2027-03-31')]
  assert.equal(suggestOpeningDate(periods, '2026-05-10').date, '2026-04-01')
  assert.equal(suggestOpeningDate(periods, '2026-02-10').date, '2025-04-01')
})

test('ERP-23: hôm nay ngoài mọi năm đã mở thì lấy năm gần nhất trước đó; chưa có năm thì để trống', () => {
  assert.equal(suggestOpeningDate([p('a', '2026-01-01', '2026-12-31')], '2027-02-01').date, '2026-01-01')
  assert.equal(suggestOpeningDate([p('a', '2031-01-01', '2031-12-31')], '2027-02-01').date, '2031-01-01')
  assert.deepEqual(suggestOpeningDate([], '2027-02-01').date, '')
})
