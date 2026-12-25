import test from 'node:test'
import assert from 'node:assert/strict'
import { changeSource, dropForeignSources, emptyLine, lineInput, sourceCandidates, type Candidate, type InvoiceSource, type LineDraft, pastedLines, sourceCode } from './invoiceLines.ts'
import { readPaste, type PasteColumn } from './pastetable.ts'

const src = (p: Partial<InvoiceSource> = {}): InvoiceSource => ({ stockDocumentId: 'd1', stockDocumentNumber: 'PXK-1', postingDate: '2026-03-10', isDraft: false, lineNo: 1, itemCode: 'PHU', itemName: 'Phụ gia', unit: 'kg',
  quantity: '100', invoicedQuantity: '40', remainingQuantity: '60', canSplit: true, tracksDryness: false, bdmt: null, canUseBdmt: false, partnerId: 'A', partnerCode: 'KH01', partnerName: 'Khách A', defaultVatRate: null,
  orderId: null, orderNumber: null, orderLineNo: null, orderCurrency: null, orderUnitPrice: null, orderBasis: null, orderVatRate: null, orderDiscountPercent: null, orderDescription: null, ...p })
const order = { orderId: 'o1', orderNumber: 'DBH-1', orderLineNo: 1, orderUnitPrice: '80000', orderBasis: 'Quantity' as const, orderVatRate: '0', orderDescription: 'Theo đơn' }
const cands = (...s: InvoiceSource[]) => sourceCandidates(s, [])
const pick = (l: LineDraft, c?: Candidate, currency = '') => changeSource(l, c, currency)
const payload = (l: LineDraft, c: Candidate[], all: LineDraft[] = [l]) => lineInput(l, all.indexOf(l), all, c)

test('nguồn hiện tổng, đã lập và còn lại; số lượng gửi đi là số còn lại do máy chủ tính, không phải tổng', () => {
  const [c] = cands(src(order))
  assert.match(c.label, /100 kg · đã lập 40 · còn 60/)
  const { line, lost } = pick(emptyLine(), c)
  assert.deepEqual(lost, [])
  assert.equal(line.qty, '60')
  const p = payload(line, [c])
  assert.equal(p.stockQuantity, '60'); assert.equal(p.basis, 'Quantity'); assert.equal(p.unitPrice, '80000'); assert.equal(p.vatRate, '0'); assert.equal(p.description, 'Theo đơn')
})
test('lập một phần chiều bán được, vượt phần còn lại thì chặn; phiếu nhập còn nháp phải trọn dòng', () => {
  const [c] = cands(src(order)); const { line } = pick(emptyLine(), c)
  assert.equal(payload({ ...line, qty: '25' }, [c]).stockQuantity, '25')
  assert.throws(() => payload({ ...line, qty: '60,5' }, [c]), /vượt số còn lại 60/)
  assert.throws(() => payload({ ...line, qty: '' }, [c]), /số lượng/)
  const [m] = cands(src({ ...order, canSplit: false, invoicedQuantity: '0', remainingQuantity: '100' }))
  assert.throws(() => payload({ ...pick(emptyLine(), m).line, qty: '30' }, [m]), /trọn dòng/)
})
test('BDMT chỉ dùng khi dòng đủ điều kiện; giá theo BDMT của đơn không được áp cho số lượng', () => {
  const bd = { ...order, tracksDryness: true, orderBasis: 'Bdmt' as const, orderUnitPrice: '2000000' }
  const [no] = cands(src(bd)), [yes] = cands(src({ ...bd, bdmt: '52.35', canUseBdmt: true, invoicedQuantity: '0', remainingQuantity: '100' }))
  assert.equal(pick(emptyLine(), no).line.price, ''); assert.equal(pick(emptyLine(), no).line.basis, 'Quantity')
  assert.match(pick(emptyLine(), no).note ?? '', /BDMT/)
  const l = pick(emptyLine(), yes).line
  assert.deepEqual([l.basis, l.price, l.qty], ['Bdmt', '2.000.000', '100'])
  assert.throws(() => payload({ ...l, qty: '40' }, [yes]), /trọn dòng/)
  assert.throws(() => payload({ ...pick(emptyLine(), no).line, price: '1', basis: 'Bdmt' }, [no]), /BDMT/)
})
test('0% khác không chịu thuế: không có nguồn thuế thì để trống, thuế suất 0 giữ là 0', () => {
  assert.equal(pick(emptyLine(), cands(src({ ...order, orderVatRate: null, defaultVatRate: '8' }))[0]).line.vat, '')   // đơn ghi không chịu thuế
  assert.equal(pick(emptyLine(), cands(src({ defaultVatRate: '8' }))[0]).line.vat, '8')                                 // không có đơn: theo vật tư
  assert.equal(pick(emptyLine(), cands(src(order))[0]).line.vat, '0')
})
test('đơn khác loại tiền của hóa đơn thì không điền đơn giá', () => {
  const r = pick(emptyLine(), cands(src({ ...order, orderCurrency: 'USD', orderUnitPrice: '180' }))[0])
  assert.equal(r.line.price, ''); assert.match(r.note ?? '', /USD/)
  assert.equal(pick(emptyLine(), cands(src({ ...order, orderCurrency: 'USD', orderUnitPrice: '180' }))[0], 'USD').line.price, '180')
})
test('đổi nguồn A sang B rồi bỏ nguồn: trường kế thừa tính lại, chỉ báo mất phần người dùng tự sửa', () => {
  const [a, b] = cands(src(order), src({ stockDocumentId: 'd2', stockDocumentNumber: 'PXK-2' }))
  const onA = pick(emptyLine(), a).line
  const toB = pick(onA, b)
  assert.deepEqual([toB.lost, toB.line.price, toB.line.description], [[], '', ''])            // giá của A không theo sang B
  const edited = { ...onA, price: '79.000' }
  assert.deepEqual(pick(edited, b).lost, ['đơn giá'])
  const none = pick(onA, undefined).line
  assert.deepEqual([none.candidate, none.qty, none.price, none.vat], ['', '', '', ''])
})
test('khóa nguồn không còn trong danh sách thì chặn, không rơi vào dòng dịch vụ tự nhập', () => {
  const [a] = cands(src(order)); const l = { ...pick(emptyLine(), a).line, accountId: 'REV' }
  assert.throws(() => payload(l, []), /không còn/)
})
test('không chọn lặp một dòng nguồn trong cùng hóa đơn', () => {
  const [a] = cands(src(order)); const l1 = pick(emptyLine(), a).line, l2 = { ...l1 }
  assert.throws(() => lineInput(l2, 1, [l1, l2], [a]), /trùng nguồn với dòng 1/)
})
test('dịch vụ đã nghiệm thu: giữ đơn, không gửi phiếu kho, không vượt phần nghiệm thu', () => {
  const [s] = sourceCandidates([], [{ orderId: 'o9', orderNumber: 'DBH-9', orderLineNo: 2, itemCode: 'VC', itemName: 'Vận chuyển', unit: 'chuyến', ordered: '100', accepted: '60', invoiced: '40', remaining: '20', unitPrice: '500000', vatRate: '8', description: 'Vận chuyển', partnerId: 'A', currency: null }])
  assert.match(s.label, /nghiệm thu 60 · đã lập 40 · còn 20/)
  const l = pick(emptyLine(), s).line; const p = payload(l, [s])
  assert.deepEqual([p.orderId, p.orderLineNo, p.quantity, p.stockDocumentId], ['o9', 2, '20', undefined])
  assert.throws(() => payload({ ...l, qty: '21' }, [s]), /vượt số còn lại 20/)
})
test('đổi đối tượng: chỉ giữ dòng không gắn nguồn hoặc nguồn cùng đối tượng', () => {
  const list = cands(src(order), src({ stockDocumentId: 'd2', partnerId: 'B' }), src({ stockDocumentId: 'd3', partnerId: null }))
  const lines = list.map(c => pick(emptyLine(), c).line)
  assert.deepEqual(dropForeignSources([...lines, { ...emptyLine(), description: 'tự nhập' }], list, 'A').map(l => l.candidate || l.description), [list[0].key, list[2].key, 'tự nhập'])
})

const pasteCols = (list: ReturnType<typeof cands>): PasteColumn[] => [
  { key: 'source', label: 'Số phiếu/dòng', kind: 'code', optional: true, codes: list.map(c => ({ id: c.key, code: sourceCode(c) })) }, { key: 'qty', label: 'Số lượng', kind: 'quantity', optional: true },
  { key: 'price', label: 'Đơn giá', kind: 'money', optional: true }, { key: 'vat', label: 'Thuế suất %', kind: 'rate' }, { key: 'disc', label: 'CK %', kind: 'rate' },
  { key: 'account', label: 'TK', kind: 'code', optional: true, codes: [{ id: 'acc', code: '511' }] }, { key: 'note', label: 'Diễn giải', kind: 'text', optional: true }]
test('dán từ Excel: ô trống lấy theo nguồn, ô đã ghi lấy theo người dùng, KCT khác ô trống', () => {
  const list = cands(src(order), src({ stockDocumentId: 'd2', stockDocumentNumber: 'PXK-2' }))
  const { rows } = readPaste(`${sourceCode(list[0])}\t\t\t\t\t\t\n${sourceCode(list[1])}\t2\t1.500.000\tKCT\t5\t\tGỗ\n\t1\t200.000\t8\t\t511\tVận chuyển`, pasteCols(list))
  assert.equal(rows.some(r => r.error), false)
  const made = pastedLines(rows, [], list, '', '')
  const auto = pick(emptyLine(), list[0]).line
  assert.deepEqual(made.lines[0], auto)
  assert.deepEqual([made.lines[1].candidate, made.lines[1].qty, made.lines[1].price, made.lines[1].vat, made.lines[1].discPct], [list[1].key, '2', '1.500.000', '', '5'])
  assert.deepEqual([made.lines[2].candidate, made.lines[2].accountId, made.lines[2].vat], ['', 'acc', '8'])
  assert.equal(made.partnerId, list[0].partnerId)
})
test('dán từ Excel: nguồn trùng dòng đã có hoặc của đối tượng khác thì từ chối cả lần dán', () => {
  const list = cands(src(order), src({ stockDocumentId: 'd2', stockDocumentNumber: 'PXK-2', partnerId: 'B' }))
  const one = readPaste(`${sourceCode(list[0])}\t1`, pasteCols(list)).rows, two = readPaste(`${sourceCode(list[1])}\t1`, pasteCols(list)).rows
  assert.throws(() => pastedLines(one, [pick(emptyLine(), list[0]).line], list, '', ''), /đã có ở dòng khác/)
  assert.throws(() => pastedLines(two, [], list, '', 'A'), /đối tượng khác/)
})
