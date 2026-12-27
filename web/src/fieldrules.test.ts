import { test } from 'node:test'
import assert from 'node:assert/strict'
import { cleanTyped, moneyOnBlur, optionalDays, parseMoney, parseSignedMoney, parseWholeNumber, subMoney } from './money.ts'
import { readCell, readPaste, type PasteColumn } from './pastetable.ts'
import { draftTotals, lineAmount, quantitiesText, totalsNote } from './linetotals.ts'
import { itemLabel, openRows, searchItems, settled, startRow, step, type SearchItem } from './itemsearch.ts'
import { isSaveKey, shortcutOf } from './shortcuts.ts'
import { readCitField } from './citfields.ts'

const NBSP = '\u00a0', MINUS = '\u2212'

test('số chép từ Excel hoặc web: dấu trừ kiểu chữ in, khoảng trắng không ngắt và ký tự ẩn được đọc như số thường', () => {
  assert.equal(cleanTyped(`${MINUS}1${NBSP}234\u200b`), '-1 234')
  assert.equal(parseSignedMoney(`${MINUS}1.234,5`), '-1234.5')
  assert.equal(parseMoney(`${NBSP}1${NBSP}234${NBSP}567${NBSP}`), '1234567')
  assert.equal(parseMoney(`12\u202f000`), '12000')
  assert.equal(parseWholeNumber(`30${NBSP}`), 30)
  assert.equal(parseMoney(`${MINUS}5`), null)          // ô không nhận số âm vẫn từ chối, không bỏ dấu trừ
  assert.equal(parseMoney('1–5'), null)                 // gạch ngang không phải dấu trừ
})

test('subMoney trừ đúng đến từng chữ số thập phân', () => {
  assert.equal(subMoney('0.3', '0.1'), '0.2')
  assert.equal(subMoney('99999999999999.9999', '0.0001'), '99999999999999.9998')
  assert.equal(subMoney('100', '-5'), '105')
  assert.equal(subMoney('5', '7'), '-2')
  assert.equal(subMoney('5', '0'), '5')
})

test('rời ô tiền: số hợp lệ được tách nhóm nghìn, chữ gõ sai giữ nguyên để sửa', () => {
  assert.equal(moneyOnBlur('1500000000'), '1.500.000.000')
  assert.equal(moneyOnBlur('1234567,5'), '1.234.567,5')
  assert.equal(moneyOnBlur('1.500.000.000'), '1.500.000.000')
  assert.equal(moneyOnBlur('12.34.5'), '12.34.5')
  assert.equal(moneyOnBlur('-500000'), '-500000')
  assert.equal(moneyOnBlur(`${MINUS}500000`, true), '-500.000')
  assert.equal(moneyOnBlur(''), '')
  // tách nhóm nghìn không được đổi giá trị
  for (const t of ['0,5', '0.500', '1000', '1234,5678', '007']) assert.equal(parseMoney(moneyOnBlur(t)), parseMoney(t)!.replace(/(\.\d*?)0+$/, '$1').replace(/\.$/, ''))
})

test('số ngày chiết khấu: trống là không có, gõ sai thì báo lỗi có tên ô', () => {
  assert.equal(optionalDays('', 'Số ngày'), null)
  assert.equal(optionalDays(' 10 ', 'Số ngày'), 10)
  assert.equal(optionalDays('0', 'Số ngày'), 0)
  for (const bad of ['10 ngày', '1,5', '-3', '1e2']) assert.throws(() => optionalDays(bad, 'Số ngày'), /Số ngày "/)
})

const items = [
  { id: 'a', code: 'DAM', name: 'Dăm gỗ keo', unit: 'tấn' }, { id: 'b', code: 'DAMX', name: 'Dăm xuất khẩu', unit: 'tấn' },
  { id: 'c', code: 'GO01', name: 'Gỗ keo tròn', unit: 'm3' }, { id: 'd', code: '1000', name: 'Dầu diesel', unit: 'lít' },
] satisfies SearchItem[]
const ids = (q: string) => searchItems(items, q).hits.map(i => i.id)

test('tìm vật tư theo mã hoặc tên, không cần dấu, đúng mã đứng đầu', () => {
  assert.deepEqual(ids('dam'), ['a', 'b'])
  assert.deepEqual(ids('go keo'), ['a', 'c'])     // cùng hạng thì giữ thứ tự danh mục
  assert.deepEqual(ids('xuat dam'), ['b'])
  assert.deepEqual(ids('DẦU'), ['d'])
  assert.deepEqual(ids('khongco'), [])
  assert.deepEqual(ids(''), ['a', 'b', 'c', 'd'])
  assert.equal(itemLabel(items[0]), 'DAM – Dăm gỗ keo (tấn)')
  const many = Array.from({ length: 120 }, (_, i) => ({ id: `${i}`, code: `V${i}`, name: 'Vật tư' }))
  assert.deepEqual([searchItems(many, 'vat tu').hits.length, searchItems(many, 'vat tu').more], [50, 70])
})

test('rời ô vật tư chỉ nhận khi chữ gõ chỉ đúng một mục', () => {
  assert.equal(settled(items, 'dam')?.id, 'a')     // đúng mã, dù DAMX cũng khớp
  assert.equal(settled(items, 'diesel')?.id, 'd')
  assert.equal(settled(items, 'keo'), null)
  assert.equal(settled(items, ' '), null)
  assert.deepEqual([step('ArrowDown', 3, 4), step('ArrowUp', 0, 4), step('PageDown', 0, 4), step('ArrowDown', 0, 0)], [3, 0, 3, -1])
})

test('phím tắt form: Ctrl+S, Insert, Esc; nhường phím cho hộp thoại và ô đang gõ', () => {
  assert.equal(shortcutOf({ key: 's', ctrlKey: true }, 'INPUT', false), 'save')
  assert.equal(shortcutOf({ key: 'S', ctrlKey: true }, 'BODY', false), 'save')
  assert.equal(shortcutOf({ key: 's', ctrlKey: true, repeat: true }, 'INPUT', false), null)      // giữ phím không lưu nhiều lần
  assert.equal(shortcutOf({ key: 's', ctrlKey: true, defaultPrevented: true }, 'INPUT', false), null)
  assert.equal(shortcutOf({ key: 'Insert' }, 'INPUT', false), 'add')
  assert.equal(shortcutOf({ key: 'Insert', shiftKey: true }, 'INPUT', false), null)              // Shift+Insert là dán
  assert.equal(shortcutOf({ key: 'Escape' }, 'BODY', false), 'close')
  assert.equal(shortcutOf({ key: 'Escape' }, 'INPUT', false), null)
  for (const e of [{ key: 's', ctrlKey: true }, { key: 'Insert' }, { key: 'Escape' }]) assert.equal(shortcutOf(e, 'BODY', true), null)
  assert.equal(isSaveKey({ key: 's', ctrlKey: true, altKey: true }), false)
})

test('tổng tạm tính: số lượng cộng riêng từng đơn vị, tiền làm tròn từng dòng như hóa đơn', () => {
  const t = draftTotals([
    { quantity: '10', price: '1500000', discount: '5', tax: '10', unit: 'tấn' },
    { quantity: '2.5', price: '1000', tax: '8', unit: 'tấn' },
    { quantity: '3', price: '200', tax: '0', unit: 'cái' },
    { quantity: '4', price: null, unit: 'cái' },
    { quantity: '7', price: '900', unit: 'tấn', unpriced: true },
  ])
  assert.deepEqual([t.net, t.tax, t.total, t.missing, t.unpriced], ['14253100', '1425200', '15678300', 1, 1])
  assert.equal(quantitiesText(t), '19,5 tấn + 7 cái')
  assert.equal(totalsNote(t), '1 dòng chưa đủ số lượng hoặc đơn giá; 1 dòng giá theo BDMT, tính khi có kết quả đo')
  assert.deepEqual(lineAmount({ quantity: '3', price: '0.335', tax: '10' }, 2), { net: '1.01', tax: '0.1' })
  assert.equal(draftTotals([{ quantity: '0.1', price: '3', tax: '0' }], 4).net, '0.3')
  assert.equal(lineAmount({ quantity: null, price: '5' }, 0), null)
})

test('tổng tạm tính khớp hóa đơn: làm tròn tiền hàng, tiền chiết khấu rồi mới trừ (1 × 10.005, chiết khấu 10%, VAT 10%)', () => {
  assert.deepEqual(lineAmount({ quantity: '1', price: '10005', discount: '10', tax: '10' }, 0), { net: '9004', tax: '900' })
  const t = draftTotals([{ quantity: '1', price: '10005', discount: '10', tax: '10' }], 0)
  assert.deepEqual([t.net, t.tax, t.total], ['9004', '900', '9904'])
  // Tiền hàng lẻ nửa đồng làm tròn trước: 3 × 0,5 = 1,5 → 2; chiết khấu 50% của 2 là 1.
  assert.deepEqual(lineAmount({ quantity: '3', price: '0.5', discount: '50', tax: '0' }, 0), { net: '1', tax: '0' })
  // Ngoại tệ hai số lẻ: 1 × 100,05 USD, chiết khấu 10% → 10,005 → 10,01; còn 90,04; VAT 10% → 9,004 → 9.
  assert.deepEqual(lineAmount({ quantity: '1', price: '100.05', discount: '10', tax: '10' }, 2), { net: '90.04', tax: '9' })
})

test('tổng tạm tính: thuế suất hoặc chiết khấu gõ sai không bị coi là 0', () => {
  const t = draftTotals([{ quantity: '1', price: '10005', discount: '10', tax: null }, { quantity: '1', price: '100', tax: '10' }], 0)
  assert.deepEqual([t.net, t.tax, t.missing], ['100', '10', 1])
  assert.equal(lineAmount({ quantity: '1', price: '100', discount: null, tax: '10' }, 0), null)
  assert.equal(lineAmount({ quantity: '1', price: '100', discount: '120', tax: '10' }, 0), null, 'chiết khấu quá 100% không tính được')
  assert.deepEqual(lineAmount({ quantity: '1', price: '100' }, 0), { net: '100', tax: '0' }, 'không truyền chiết khấu, thuế là 0')
})

test('ô dán từ Excel chuẩn hóa ký tự ẩn trước khi đọc số và mã', () => {
  const code: PasteColumn = { key: 'item', label: 'Mã', kind: 'code', codes: items }, money: PasteColumn = { key: 'm', label: 'Tiền', kind: 'money' }
  assert.equal(readCell(code, `${NBSP}DAM${NBSP}`).value, 'a')
  assert.equal(readCell(money, `1${NBSP}234${NBSP}567`).value, '1.234.567')
  assert.equal(readCell(money, `${MINUS}5000`).error, 'là số âm')
  assert.equal(readCell({ key: 't', label: 'Ghi chú', kind: 'text' }, `a${NBSP}${MINUS} b`).value, `a ${MINUS} b`)
})

test('dán định mức: hao hụt có thể trống, một nguyên vật liệu chỉ một dòng', () => {
  const columns: PasteColumn[] = [{ key: 'item', label: 'Mã nguyên vật liệu', kind: 'code', codes: items, unique: true }, { key: 'qty', label: 'Số lượng', kind: 'quantity' }, { key: 'scrap', label: 'Hao hụt %', kind: 'rate', optional: true }]
  const { rows } = readPaste('GO01\t1,85\t2,5\n1000\t0,3\t\nGO01\t1\t0', columns)
  assert.deepEqual(rows.map(r => [r.cells.item.value, r.cells.qty.value, r.cells.scrap.value, r.error]), [['c', '1,85', '2,5', false], ['d', '0,3', '', false], ['c', '1', '0', true]])
  assert.equal(rows[2].cells.item.error, 'lặp lại dòng 1')
  assert.equal(readPaste('GO01\t1.500\t', columns).rows[0].cells.qty.error, 'có hai cách hiểu')
})

test('phụ lục thuế: ô tiền nói rõ vì sao từ chối', () => {
  const money = (t: string) => readCitField(['m', 'Số tiền', 'money', true], t)
  assert.deepEqual(money('1.234.567'), { value: '1234567' })
  assert.deepEqual(money('1000,00'), { value: '1000' })
  assert.match(money('1000,5').error!, /đồng nguyên/)
  assert.match(money('-5').error!, /số âm/)
  assert.match(money(`${MINUS}5`).error!, /số âm/)
  assert.match(money('abc').error!, /không phải số hợp lệ/)
  assert.deepEqual(money(''), {})
  assert.deepEqual(readCitField(['m', 'Số tiền', 'money'], ''), { value: '0' })
  assert.match(readCitField(['r', 'Thuế suất', 'rate'], '120').error!, /quá 100/)
  assert.deepEqual(readCitField(['r', 'Thuế suất', 'rate'], '8,5'), { value: '8.5' })
  assert.deepEqual(readCitField(['y', 'Năm', 'year'], '2026'), { value: 2026 })
  assert.match(readCitField(['y', 'Năm', 'year'], '20,5').error!, /số nguyên/)
})

test('mở danh sách khi chưa gõ: mục đang chọn luôn có mặt, kể cả nằm ngoài 50 dòng đầu', () => {
  const many = Array.from({ length: 120 }, (_, n) => ({ id: `t${n}`, code: `${1000 + n}`, name: `Tài khoản ${n}` }))
  // Mục đang giữ không có trong danh sách (đang tải, bị lọc): không sáng dòng nào, Tab không được xóa lựa chọn.
  assert.equal(startRow([{ id: '' }, { id: 't1' }], 'khac'), -1); assert.equal(startRow([{ id: '' }, { id: 't1' }], ''), 0); assert.equal(startRow([{ id: '' }, { id: 't1' }], 't1'), 1)
  const far = openRows(many, '', 't100')
  assert.equal(far.hits[0].id, 't100'); assert.equal(far.hits.length, 51); assert.equal(far.more, 69)
  assert.deepEqual(openRows(many, '', 't3'), searchItems(many, ''))
  assert.deepEqual(openRows(many, '', ''), searchItems(many, ''))
  assert.deepEqual(openRows(many, '1005', 't100').hits.map(i => i.id), ['t5'], 'đang gõ thì chỉ hiện mục khớp')
})
