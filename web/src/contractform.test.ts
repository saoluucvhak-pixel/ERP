import { test } from 'node:test'
import assert from 'node:assert/strict'
import { blankContract, contractBody, contractFormOf, contractLineBlank, contractLineProblems, emptyContractLine, type SavedContract } from './contractform.ts'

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

// ERP 25: dòng chỉ nhập thuế, chiết khấu, ghi chú mà chưa chọn vật tư không bị lặng lẽ bỏ khi lưu hợp đồng mua, bán.
const base = () => ({ ...blankContract('2026-01-01'), name: 'HĐ', partnerId: 'P', expiration: '2026-12-31' })
const full = { ...emptyContractLine(), itemId: 'X', qty: '1', price: '100' }

for (const kind of ['Sales', 'Purchase'] as const) {
  test(`hợp đồng ${kind}: dòng hai chỉ có thuế 10%, chiết khấu 5% thì không gửi, báo đúng dòng và giữ nguyên bản nháp`, () => {
    const form = { ...base(), lines: [full, { ...emptyContractLine(), tax: '10', discount: '5' }] }
    const before = JSON.stringify(form)
    const r = contractBody(form, kind)
    assert.ok('error' in r)
    assert.match(r.error, /^Dòng 2: chưa chọn vật tư \(dòng đã có chiết khấu 5%, thuế 10%\)/)
    assert.equal(JSON.stringify(form), before)
  })

  for (const [field, value, text] of [['tax', '10', 'thuế 10%'], ['discount', '5', 'chiết khấu 5%'], ['notes', 'giao tháng 3', 'ghi chú'], ['qty', '2', 'số lượng 2'], ['price', '50', 'đơn giá 50']] as const)
    test(`hợp đồng ${kind}: dòng chỉ có ${text} là dòng có nhập`, () => {
      const line = { ...emptyContractLine(), [field]: value }
      assert.equal(contractLineBlank(line), false)
      const r = contractBody({ ...base(), lines: [full, line] }, kind)
      assert.ok('error' in r && r.error.includes(`Dòng 2: chưa chọn vật tư (dòng đã có ${text})`), JSON.stringify(r))
    })
}

test('ô trắng khác số 0: gõ 0 ở thuế hay chiết khấu vẫn là dòng có nhập; dòng trắng hoàn toàn (kể cả khoảng trắng) thì bỏ', () => {
  assert.equal(contractLineBlank({ ...emptyContractLine(), tax: '0' }), false)
  assert.equal(contractLineBlank({ ...emptyContractLine(), discount: '0' }), false)
  assert.equal(contractLineBlank({ ...emptyContractLine(), qty: '  ', price: ' ', tax: '', discount: '', notes: '   ' }), true)
  assert.equal(contractLineBlank({ ...emptyContractLine(), notes: null }), true)
  const r = contractBody({ ...base(), lines: [full, emptyContractLine(), { ...emptyContractLine(), qty: ' ' }] }, 'Sales')
  assert.ok('body' in r)
  assert.equal((r.body.lines as unknown[]).length, 1)
})

test('dòng hợp lệ xen dòng dở: báo mọi dòng dở, không gửi dòng nào; chọn vật tư xong thì gửi đủ các dòng', () => {
  const lines = [full, { ...emptyContractLine(), tax: '8' }, { ...full, itemId: 'Y' }, { ...emptyContractLine(), discount: '0' }]
  const r = contractBody({ ...base(), lines }, 'Purchase')
  assert.ok('error' in r)
  assert.deepEqual(contractLineProblems(lines).map(p => [p.row, p.field]), [[2, 'item'], [4, 'item']])
  const fixed = lines.map((l, i) => (i === 1 ? { ...l, itemId: 'Z', qty: '3', price: '10' } : i === 3 ? { ...l, itemId: 'W', qty: '1', price: '1' } : l))
  const ok = contractBody({ ...base(), lines: fixed }, 'Purchase')
  assert.ok('body' in ok)
  assert.deepEqual((ok.body.lines as { itemId: string; taxRate: string; discountRate: string }[]).map(l => [l.itemId, l.taxRate, l.discountRate]), [['X', '0', '0'], ['Z', '8', '0'], ['Y', '0', '0'], ['W', '0', '0']])
})

test('có vật tư mà thiếu số lượng hoặc đơn giá: báo đúng dòng và ô, không báo chung chung', () => {
  const p = contractLineProblems([full, { ...emptyContractLine(), itemId: 'Y', price: '10' }, { ...emptyContractLine(), itemId: 'Z', qty: '1', price: 'abc' }])
  assert.deepEqual(p.map(x => [x.row, x.field]), [[2, 'qty'], [3, 'price']])
  assert.match(p[1].message, /^Dòng 3: đơn giá "abc" không hợp lệ/)
})

test('sửa hợp đồng cũ: thêm một dòng chỉ có thuế thì không lưu được, dòng cũ giữ nguyên', () => {
  const form = contractFormOf(saved('Sales'))
  const r = contractBody({ ...form, lines: [...form.lines, { ...emptyContractLine(), tax: '8' }] }, 'Sales')
  assert.ok('error' in r && r.error.startsWith('Dòng 2: chưa chọn vật tư'))
  const kept = contractBody(form, 'Sales')
  assert.ok('body' in kept)
  assert.deepEqual((kept.body.lines as { itemId: string; taxRate: string }[]).map(l => [l.itemId, l.taxRate]), [['i1', '8']])
})
