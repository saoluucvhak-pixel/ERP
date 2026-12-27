import { test } from 'node:test'
import assert from 'node:assert/strict'
import { blankContract, contractBody, contractFormOf, type SavedContract } from './contractform.ts'

/** Dự thảo hợp đồng USD, tỷ giá 25.000, có ngày ký và tiền thuế khác 0 (số giả). */
const saved = (kind: 'Sales' | 'Purchase'): SavedContract => ({
  header: { id: 'c1', name: `Hợp đồng ${kind === 'Sales' ? 'bán' : 'mua'} thử`, category: 'Quantity', partnerId: 'p1', currency: 'USD', effectiveDate: '2026-03-01', expirationDate: '2026-12-31', totalAmount: '36000', version: 3 },
  paymentTerms: 'Trả 30 ngày', signedDate: '2026-02-20', exchangeRate: '25000', taxAmount: '2880',
  lines: [{ itemId: 'i1', committedQty: '400', unitPrice: '100', discountRate: '10', taxRate: '8', notes: 'loại 1' }],
  milestones: [{ name: 'Tạm ứng', percentage: '30', dueAmount: '11664', dueDate: '2026-03-10' }],
})

for (const kind of ['Sales', 'Purchase'] as const)
  test(`sửa tên dự thảo hợp đồng ${kind}: loại tiền, tỷ giá, ngày ký, tiền thuế, ghi chú dòng, % mốc giữ nguyên`, () => {
    const form = { ...contractFormOf(saved(kind)), name: 'Tên mới' }
    const r = contractBody(form, kind)
    assert.ok('body' in r)
    const b = r.body as Record<string, unknown>
    assert.equal(b.name, 'Tên mới')
    assert.equal(b.kind, kind)
    assert.deepEqual([b.currency, b.exchangeRate, b.signedDate, b.clearSignedDate, b.taxAmount], ['USD', '25000', '2026-02-20', false, '2880'])
    assert.deepEqual((b.lines as { notes: string; discountRate: string }[]).map(l => [l.notes, l.discountRate]), [['loại 1', '10']])
    assert.equal((b.milestones as { percentage: string }[])[0].percentage, '30')
    assert.equal(form.version, 3)
  })

test('hợp đồng mới để trống là VND, tỷ giá 1, tiền thuế 0, chưa ký', () => {
  const r = contractBody({ ...blankContract('2026-03-01'), name: 'HĐ', partnerId: 'p1', expiration: '2026-12-31' }, 'Sales')
  assert.ok('body' in r)
  const b = r.body as Record<string, unknown>
  assert.deepEqual([b.currency, b.exchangeRate, b.taxAmount, b.signedDate], ['VND', '1', '0', null])
})

test('ngoại tệ thiếu tỷ giá, ngày ký sau hạn: báo trước khi lưu', () => {
  const base = { ...contractFormOf(saved('Sales')) }
  assert.deepEqual(contractBody({ ...base, rate: '' }, 'Sales'), { error: 'Hợp đồng bằng USD: nhập tỷ giá lớn hơn 0.' })
  assert.deepEqual(contractBody({ ...base, signed: '2027-01-01' }, 'Sales'), { error: 'Ngày ký không được sau ngày hết hạn.' })
})

test('đổi sang VND: tỷ giá gửi 1 dù ô tỷ giá còn số cũ; bỏ trống ngày ký thì xóa ngày ký', () => {
  const r = contractBody({ ...contractFormOf(saved('Purchase')), currency: 'VND', signed: '' }, 'Purchase')
  assert.ok('body' in r)
  const b = r.body as Record<string, unknown>
  assert.deepEqual([b.currency, b.exchangeRate, b.signedDate, b.clearSignedDate], ['VND', '1', null, true])
})
