import { test } from 'node:test'
import assert from 'node:assert/strict'
import { addMoney, ambiguousChoices, AMBIGUOUS_MARK, parseSignedMoney, amountInWords, csvCell, daysBefore, formatMoney, optionalAmount, optionalQuantity, optionalRate, parseMoney, parseRate, parseWholeNumber, today, formatDate, formatDateTime, formatMonth } from './money.ts'

test('formatMoney groups with dots and uses comma decimals, never via Number', () => {
  assert.equal(formatMoney('1234567'), '1.234.567')
  assert.equal(formatMoney('1234567.5000'), '1.234.567,5')
  assert.equal(formatMoney('-1000'), '-1.000')
  assert.equal(formatMoney('99999999999999.9999'), '99.999.999.999.999,9999')
  assert.equal(formatMoney('0'), '0')
})

test('parseMoney accepts Vietnamese and canonical input, rejects garbage', () => {
  assert.equal(parseMoney('1.234.567'), '1234567')
  assert.equal(parseMoney('1.234.567,5'), '1234567.5')
  assert.equal(parseMoney('1234567.5'), '1234567.5')
  assert.equal(parseMoney(' 12 000 '), '12000')
  assert.equal(parseMoney('0012'), '12')
  assert.equal(parseMoney('1,23456'), null)
  assert.equal(parseMoney('-5'), null)
  assert.equal(parseMoney('abc'), null)
  assert.equal(parseMoney(''), null)
})

test('addMoney is exact where floating point is not', () => {
  assert.equal(addMoney(['0.1', '0.2']), '0.3')
  assert.notEqual(0.1 + 0.2, 0.3)
  assert.equal(addMoney(['99999999999999.9999', '0.0001']), '100000000000000')
  assert.equal(addMoney(['1000', '-1000']), '0')
  assert.equal(addMoney(['5', '-7.25']), '-2.25')
})

test('parseRate allows 6 decimals with the same separators as money', () => {
  assert.equal(parseRate('25.300'), '25300')
  assert.equal(parseRate('25300,123456'), '25300.123456')
  assert.equal(parseRate('25.133,333333'), '25133.333333')
  assert.equal(parseRate('1.0850'), '1.0850')
  assert.equal(parseRate('1,1234567'), null)
  assert.equal(parseRate('0'), '0')
  assert.equal(parseRate('-1'), null)
})

test('today is the local calendar date, not the UTC one', () => {
  const d = new Date()
  assert.equal(today(), `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`)
})
test('amountInWords reads Vietnamese money', () => {
  assert.equal(amountInWords('0'), 'Không đồng')
  assert.equal(amountInWords('1250000'), 'Một triệu hai trăm năm mươi nghìn đồng')
  assert.equal(amountInWords('105'), 'Một trăm linh năm đồng')
  assert.equal(amountInWords('21'), 'Hai mươi mốt đồng')
  assert.equal(amountInWords('15'), 'Mười lăm đồng')
  assert.equal(amountInWords('25'), 'Hai mươi lăm đồng')
  assert.equal(amountInWords('11'), 'Mười một đồng')
  assert.equal(amountInWords('1005000'), 'Một triệu không trăm linh năm nghìn đồng')
  assert.equal(amountInWords('1000000000'), 'Một tỷ đồng')
  assert.equal(amountInWords('12345678901'), 'Mười hai tỷ ba trăm bốn mươi lăm triệu sáu trăm bảy mươi tám nghìn chín trăm linh một đồng')
  assert.equal(amountInWords('2000000000000'), 'Hai nghìn tỷ đồng')
  assert.equal(amountInWords('-30'), 'Âm ba mươi đồng')
  assert.equal(amountInWords('12.50', 'đô la Mỹ'), 'Mười hai phẩy năm đô la Mỹ')
})
test('formatDate hiển thị dd/MM/yyyy, giữ nguyên chuỗi không phải ngày', () => {
  assert.equal(formatDate('2026-10-19'), '19/10/2026')
  assert.equal(formatDate(''), '')
  assert.equal(formatDate(null), '')
  assert.equal(formatDate('không có'), 'không có')
})

test('formatMonth và formatDateTime', () => {
  assert.equal(formatMonth('2026-10-19'), '10/2026')
  assert.equal(formatMonth('2026-03'), '03/2026')
  assert.match(formatDateTime('2026-10-19T08:05:00'), /^19\/10\/2026 08:05$/)
  assert.equal(formatDateTime('2026-10-19'), '19/10/2026')
})

test('parseMoney/parseRate reject ambiguous or malformed input', () => {
  for (const bad of ['1.2.3,45', '12.34,56', '1,2,3', '1,234.56', '1..2', '1.234.56', '12 34', '.5', '5.', ',5', '1e3', '--1'])
    assert.equal(parseMoney(bad), null, bad)
  assert.equal(parseRate('1.2.3,45'), null)
  assert.equal(parseRate(''), null)
})

test('parseMoney round-trips formatMoney and handles edge values', () => {
  for (const v of ['0', '1', '999', '1000', '1234567.5', '123456789012345678.1234', '0.0001'])
    assert.equal(parseMoney(formatMoney(v)), v, v)
  assert.equal(parseMoney('0'), '0')
  assert.equal(parseMoney('1 234 567,5'), '1234567.5')
  assert.equal(parseMoney('0,5'), '0.5')
})

test('optionalRate: để trống là không có, nhập sai thì báo lỗi chứ không lặng lẽ thành thuế 0', () => {
  assert.equal(optionalRate(''), null)
  assert.equal(optionalRate('   '), null)
  assert.equal(optionalRate('10'), '10')
  assert.equal(optionalRate('8,5'), '8.5')
  assert.throws(() => optionalRate('10%'), /không hợp lệ/)
  assert.throws(() => optionalRate('abc', 'Dung sai'), /Dung sai/)
})

test('optionalAmount: tiền thuế gõ "100.000đ" hay còn hai cách hiểu thì báo lỗi theo dòng, không thành 0', () => {
  assert.equal(optionalAmount(''), null)
  assert.equal(optionalAmount('100.000'), '100000')
  assert.throws(() => optionalAmount('100.000đ', 'Tiền thuế dòng 2'), /Tiền thuế dòng 2 "100\.000đ" không hợp lệ/)
  assert.throws(() => optionalAmount('1.200' + AMBIGUOUS_MARK, 'Tiền thuế dòng 1'), /Tiền thuế dòng 1 "1\.200" có hai cách hiểu/)
})

test('optionalQuantity: ô trống hoặc 0 là bỏ dòng, gõ sai hay chưa chọn cách hiểu thì báo lỗi, không lặng lẽ bỏ dòng', () => {
  for (const blank of ['', '  ', '0', '0,00']) assert.equal(optionalQuantity(blank), null)
  assert.equal(optionalQuantity('12,5'), '12.5')
  assert.equal(optionalQuantity('1.200'), '1200')
  assert.throws(() => optionalQuantity('1.200' + AMBIGUOUS_MARK, 'Số lượng dòng 2'), /Số lượng dòng 2 "1\.200" có hai cách hiểu/)
  for (const bad of ['12,5,0', '1.2.3', 'abc']) assert.throws(() => optionalQuantity(bad, 'Số lượng dòng 3'), /Số lượng dòng 3 .* không hợp lệ/)
})

test('daysBefore: ngày hợp lệ lùi đúng, ô ngày bị xóa thì null (không ném lỗi làm trắng màn hình)', () => {
  assert.equal(daysBefore('2026-10-21', 60), '2026-08-22')
  assert.equal(daysBefore('2026-03-01', 1), '2026-02-28')
  assert.equal(daysBefore('2024-03-01', 1), '2024-02-29')
  assert.equal(daysBefore('', 60), null)
  assert.equal(daysBefore('21/10/2026', 60), null)
})

test('csvCell: vô hiệu hóa ô bắt đầu bằng ký tự công thức và thoát dấu ngoặc kép', () => {
  assert.equal(csvCell('Nguyễn Văn A'), '"Nguyễn Văn A"')
  assert.equal(csvCell('=HYPERLINK("http://x","a")'), '"\'=HYPERLINK(""http://x"",""a"")"')
  assert.equal(csvCell('+1'), '"\'+1"')
  assert.equal(csvCell('-2'), '"\'-2"')
  assert.equal(csvCell('@SUM(A1)'), '"\'@SUM(A1)"')
  assert.equal(csvCell('a=b'), '"a=b"')
  assert.equal(csvCell('Chuyển "gấp"'), '"Chuyển ""gấp"""')
})

test('parseWholeNumber chỉ nhận số nguyên thuần chữ số (không đọc "30abc" thành 30)', () => {
  assert.equal(parseWholeNumber('30'), 30)
  assert.equal(parseWholeNumber(' 0 '), 0)
  for (const bad of ['30abc', '1e3', '-5', '3.5', '3,5', '', ' ', '1234567890']) assert.equal(parseWholeNumber(bad), null, bad)
})

test('số điều chỉnh nhận một dấu âm, ô thường thì không', () => {
  assert.equal(parseSignedMoney('-1.234,56'), '-1234.56')
  assert.equal(parseSignedMoney('−5'), '-5')
  assert.equal(parseSignedMoney('12 000'), '12000')
  assert.equal(parseSignedMoney('-0'), '0')
  assert.equal(parseSignedMoney('-0,000'), '0.000')
  for (const bad of ['--5', '- ', '-', '', '1e3', '-1.23.456', '5-', '-1,23456']) assert.equal(parseSignedMoney(bad), null, bad)
  assert.equal(parseMoney('-5'), null)
  assert.equal(parseMoney('1e3'), null)
  assert.equal(parseMoney('0,125'), '0.125')
  assert.equal(parseMoney('0.500'), '0.500', 'không ai viết 0 nghìn 500')
})

test('"1.500" gõ tay ở ô ba chữ số lẻ có hai cách hiểu và chặn lưu cho tới khi chọn', () => {
  const c = ambiguousChoices('1.500')!
  assert.deepEqual(c.map(x => x.value), ['1.5', '1500'])
  assert.deepEqual(c.map(x => x.label), ['1,5 (một phẩy năm)', '1 500 (một nghìn năm trăm)'])
  assert.deepEqual(ambiguousChoices('12.345')!.map(x => x.value), ['12.345', '12345'])
  for (const clear of ['1500', '1,5', '1.5', '1.500,5', '1.234.567', '0.500', '1 500', '1.5000']) assert.equal(ambiguousChoices(clear), null, clear)
  assert.equal(parseMoney('1.500' + AMBIGUOUS_MARK), null)
  assert.equal(parseRate('25.300' + AMBIGUOUS_MARK), null)
  assert.equal(parseMoney(formatMoney('1.5')), '1.5'); assert.equal(parseMoney(formatMoney('1500')), '1500')
})

test('ô tăng / giảm: "-2.250" cũng có hai cách hiểu, không lặng lẽ thành -2250', () => {
  const c = ambiguousChoices('-2.250')!
  assert.deepEqual(c.map(x => x.value), ['-2.25', '-2250'])
  assert.match(c[0].label, /^-2,25 \(âm hai phẩy/); assert.match(c[1].label, /^-2 250 \(âm hai nghìn/)
  assert.equal(parseSignedMoney(formatMoney(c[0].value)), '-2.25'); assert.equal(parseSignedMoney(formatMoney(c[1].value)), '-2250')
  assert.equal(ambiguousChoices('−1.500')![0].value, '-1.5')
  assert.equal(parseSignedMoney('-2.250' + AMBIGUOUS_MARK), null)
  for (const clear of ['-1500', '-1,5', '-0.500', '-1.234.567']) assert.equal(ambiguousChoices(clear), null, clear)
})

test('thuế suất, dung sai chưa chọn cách hiểu thì báo rõ, không lộ dấu nội bộ', () => {
  assert.throws(() => optionalRate('8.125' + AMBIGUOUS_MARK), /"8\.125" có hai cách hiểu/)
})
