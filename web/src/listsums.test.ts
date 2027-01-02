import { test } from 'node:test'
import assert from 'node:assert/strict'
import { checkedPage, appendPage, sumsRows, sumsText, type ListSum } from './listpages.ts'

// Đợt 6 (28/12/2026): chân danh sách, Excel, bản in dùng tổng máy chủ cộng trên toàn bộ kết quả lọc; nguyên tệ mỗi loại tiền một dòng.
const sums: ListSum[] = [
  { key: 'goods', currency: null, amount: '9750000' }, { key: 'vat', currency: null, amount: '975000' },
  { key: 'foreign', currency: 'EUR', amount: '20' }, { key: 'foreign', currency: 'USD', amount: '150' },
]

test('Dòng cộng: đủ các phần theo thứ tự nhãn, nguyên tệ không cộng chung', () => {
  assert.equal(sumsText(1250, sums, { goods: 'tiền hàng', vat: 'thuế', foreign: 'nguyên tệ' }),
    'Cộng 1.250 dòng khớp bộ lọc: tiền hàng 9.750.000; thuế 975.000; nguyên tệ 20 EUR, 150 USD')
  assert.equal(sumsText(3, [{ key: 'goods', currency: null, amount: '0' }], { goods: 'tiền hàng', foreign: 'nguyên tệ' }), 'Cộng 3 dòng khớp bộ lọc: tiền hàng 0')
  assert.equal(sumsText(3, null, { goods: 'tiền hàng' }), null)   // máy chủ cũ không trả tổng: không tự cộng phần đang tải
})

test('Excel, bản in: cùng số, cột tiền đúng chỗ, mỗi loại tiền một dòng', () => {
  assert.deepEqual(sumsRows(4, [{ key: 'amount', currency: null, amount: '5000000' }, { key: 'outstanding', currency: null, amount: '1200000' }], 5, { amount: 2, outstanding: 4 }),
    [['Cộng 4 dòng', null, '5000000', null, '1200000']])
  assert.deepEqual(sumsRows(2, [{ key: 'amount', currency: 'USD', amount: '100' }, { key: 'amount', currency: 'VND', amount: '3500000' }], 3, { amount: 2 }),
    [['Cộng 2 dòng, USD', null, '100'], ['Cộng VND', null, '3500000']])
  assert.deepEqual(sumsRows(2, undefined, 3, { amount: 2 }), [])
})

test('Tải thêm: trang sau không mang tổng thì giữ tổng của lần đầu', () => {
  const first = { items: [{ id: 'a' }], total: 2, next: 'x', sums: [{ key: 'debit', currency: null, amount: '700' }] }
  const both = appendPage(first, { items: [{ id: 'b' }], total: 2, next: null })
  assert.deepEqual(both.sums, first.sums)
  assert.deepEqual(appendPage(first, { items: [], total: 2, next: null, sums: [{ key: 'debit', currency: null, amount: '900' }] }).sums, [{ key: 'debit', currency: null, amount: '900' }])
})

test('tải thêm không ghép tổng 300 với dòng vừa đổi từ 200 sang 250', async () => {
  let version = 'v1'
  const read = async () => version
  const first = await checkedPage(read, async () => ({ items: [{ id: 'A', amount: 100 }], total: 2, next: 'A',
    sums: [{ key: 'amount', currency: 'VND', amount: '300' }] }))
  const second = async () => ({ items: [{ id: 'B', amount: 200 }], total: 2, next: null })
  assert.deepEqual(appendPage(first, await checkedPage(read, second, first.version)).sums, first.sums)
  version = 'v2'
  const changed = async () => ({ ...await second(), items: [{ id: 'B', amount: 250 }] })
  await assert.rejects(checkedPage(read, changed, first.version), /tải lại/)
  assert.throws(() => appendPage(first, { ...secondPage(), version }), /tải lại/)
  function secondPage() { return { items: [{ id: 'B', amount: 250 }], total: 2, next: null } }
})
