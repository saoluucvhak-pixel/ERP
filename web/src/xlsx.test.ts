import { test } from 'node:test'
import assert from 'node:assert/strict'
import { buildReport, buildXlsx, crc32, sheetNames, zipStore, type ReportInfo } from './xlsx.ts'

const enc = new TextEncoder()
const dec = new TextDecoder()

test('crc32 matches the reference value', () => {
  assert.equal(crc32(enc.encode('123456789')), 0xcbf43926)
})

test('zipStore writes local headers, central directory and end record', () => {
  const zip = zipStore([['a.txt', enc.encode('xin chào')]])
  const view = new DataView(zip.buffer)
  assert.equal(view.getUint32(0, true), 0x04034b50)
  assert.equal(view.getUint32(zip.length - 22, true), 0x06054b50)
  assert.equal(view.getUint16(zip.length - 22 + 10, true), 1)
  assert.ok(dec.decode(zip).includes('xin chào'))
})

test('workbook keeps exact decimal text for numeric cells and escapes text', () => {
  const xlsx = dec.decode(buildXlsx('BCĐPS', [{ header: 'TK' }, { header: 'Số tiền', numeric: true }],
    [['111 <Tiền & mặt>', '12345678901.5678'], ['112', '-7.25'], ['113', null], ['114', 'không phải số']]))
  assert.ok(xlsx.includes('<v>12345678901.5678</v>'))
  assert.ok(xlsx.includes('<v>-7.25</v>'))
  assert.ok(xlsx.includes('111 &lt;Tiền &amp; mặt&gt;'))
  assert.ok(xlsx.includes('không phải số'))       // non-numeric text in a numeric column stays text
  assert.ok(xlsx.includes('name="BCĐPS"'))
})

test('exportText turns ISO dates into dd/MM/yyyy and leaves other text alone', async () => {
  const { exportText } = await import('./cells.ts')
  assert.equal(exportText('2026-10-19'), '19/10/2026')
  assert.equal(exportText('2026-10-19T08:00:00Z'), '2026-10-19T08:00:00Z')
  assert.equal(exportText('HĐ 2026-10-19'), 'HĐ 2026-10-19')
})

test('buildXlsx writes date cells as dd/MM/yyyy', () => {
  const xml = dec.decode(buildXlsx('S', [{ header: 'Ngày' }], [['2026-10-19']]))
  assert.ok(xml.includes('19/10/2026'))
})

/** Mở lại tệp: tên phần → nội dung (tệp ghi không nén nên đọc thẳng). */
function parts(zip: Uint8Array): Map<string, string> {
  const out = new Map<string, string>(), v = new DataView(zip.buffer, zip.byteOffset)
  for (let p = 0; v.getUint32(p, true) === 0x04034b50;) {
    const size = v.getUint32(p + 18, true), n = v.getUint16(p + 26, true), at = p + 30 + n
    out.set(dec.decode(zip.subarray(p + 30, at)), dec.decode(zip.subarray(at, at + size)))
    p = at + size
  }
  return out
}
/** Mã định dạng số của ô chứa giá trị `v` ở trang `sheet`. */
function formatOf(files: Map<string, string>, sheet: string, v: string): string {
  const s = new RegExp(`<c r="[A-Z]+\\d+" s="(\\d+)"><v>${v.replace('.', '\\.')}</v>`).exec(files.get(sheet)!)?.[1]
  assert.ok(s, `không có ô số ${v}`)
  const styles = files.get('xl/styles.xml')!
  const xf = [...styles.slice(styles.indexOf('<cellXfs')).matchAll(/<xf numFmtId="(\d+)"/g)][Number(s)][1]
  return new RegExp(`numFmtId="${xf}" formatCode="([^"]+)"`).exec(styles)?.[1] ?? `#${xf}`
}
const INFO: ReportInfo = { company: 'Công ty Thử', taxCode: '0400000000', title: 'Bảng kê thử', subtitle: 'Từ ngày 01/12/2026 đến ngày 31/12/2026', warnings: ['Chưa đủ số'], at: '24/12/2026 08:00' }
const DATA = 'xl/worksheets/sheet2.xml', SHOWN = 'xl/worksheets/sheet1.xml'

test('IN05: tỷ giá sáu số lẻ hiện đủ, số tròn không thừa dấu phẩy, số 0 và số âm là ô số, ô trống để trống', () => {
  const f = parts(buildReport('Tỷ giá', [{ header: 'Mã' }, { header: 'Tỷ giá', numeric: true }],
    [['a', '1.234567'], ['b', '25123.456789'], ['c', '1000.0000'], ['d', '0'], ['e', '-7.50'], ['f', null]], INFO))
  assert.equal(formatOf(f, DATA, '1.234567'), '#,##0.000000')
  assert.equal(formatOf(f, DATA, '25123.456789'), '#,##0.000000')
  assert.equal(formatOf(f, DATA, '1000'), '#,##0')
  assert.equal(formatOf(f, DATA, '0'), '#,##0')
  assert.equal(formatOf(f, DATA, '-7.5'), '#,##0.0')
  assert.ok(!/r="B7"/.test(f.get(DATA)!))
})

test('IN05: MST đầu 0, số tài khoản dài, công thức gõ vào diễn giải đều là chữ', () => {
  const f = parts(buildReport('Đối tượng', [{ header: 'MST' }, { header: 'Số TK' }, { header: 'Ghi chú' }], [['0100109106', '00123456789012345678', '=HYPERLINK("x")']], INFO))
  for (const v of ['0100109106', '00123456789012345678', '=HYPERLINK(&quot;x&quot;)']) assert.match(f.get(DATA)!, new RegExp(`t="inlineStr"><is><t xml:space="preserve">${v.replace(/[()?]/g, '\\$&')}</t>`))
  assert.ok(![...f.values()].some(x => x.includes('<f>')))
})

test('IN05: số quá 15 chữ số có nghĩa ghi nguyên văn dạng chữ và có dòng giải thích', () => {
  const f = parts(buildReport('Số lớn', [{ header: 'Tiền', numeric: true }], [['12345678901234.5678'], ['100000000000000000000'], ['123456789012345']], INFO))
  assert.match(f.get(DATA)!, /<t xml:space="preserve">12345678901234\.5678<\/t>/)
  assert.match(f.get(DATA)!, /<v>100000000000000000000<\/v>/)     // một chữ số có nghĩa: Excel giữ đúng
  assert.match(f.get(DATA)!, /<v>123456789012345<\/v>/)
  assert.match(f.get(SHOWN)!, /1 ô có hơn 15 chữ số/)
})

test('ngày là ô ngày thật, không lệch ngày', () => {
  const f = parts(buildReport('Ngày', [{ header: 'Ngày' }, { header: 'Mã' }], [['2026-10-19', 'x'], ['01/03/2026', 'y'], ['31/02/2026', 'z']], INFO))
  assert.equal(formatOf(f, DATA, '46314'), 'dd/mm/yyyy')
  assert.equal(formatOf(f, DATA, '46082'), 'dd/mm/yyyy')
  assert.match(f.get(DATA)!, /31\/02\/2026/)     // không phải ngày: giữ chữ
})

test('trang trình bày có đơn vị, tên, kỳ, cảnh báo, số dòng, dòng cộng, chỗ ký; trang dữ liệu chỉ có một hàng tiêu đề và các dòng', () => {
  const f = parts(buildReport('Bảng kê', [{ header: 'Mã' }, { header: 'Tiền', numeric: true }], [['a', '1'], ['b', '2']], { ...INFO, totals: [['Cộng', '3']], signers: ['Người lập', 'Kế toán trưởng'] }))
  const shown = f.get(SHOWN)!, data = f.get(DATA)!
  for (const t of ['Công ty Thử', '0400000000', 'Bảng kê thử', 'Từ ngày 01/12/2026', 'Chưa đủ số', 'Số dòng: 2', 'Cộng', 'Kế toán trưởng']) assert.ok(shown.includes(t), t)
  assert.ok(!data.includes('Cộng') && !data.includes('Công ty Thử'))
  assert.equal([...data.matchAll(/<row /g)].length, 3)
  assert.ok(!data.includes('mergeCell'))
  assert.match(data, /<autoFilter ref="A1:B3"\/>/)
  assert.match(shown, /<pageSetup paperSize="9" orientation="portrait"/)
  assert.match(f.get('xl/workbook.xml')!, /_xlnm\.Print_Titles/)
  assert.match(f.get('xl/workbook.xml')!, /_xlnm\.Print_Area/)
  assert.ok(!f.get('xl/workbook.xml')!.includes('state="hidden"'))
})

test('bảng rộng in ngang, rất rộng thì nhiều trang ngang có lặp cột khóa', () => {
  const cols = (n: number) => Array.from({ length: n }, (_, i) => ({ header: `C${i}`, width: 18 }))
  const xml = (n: number) => parts(buildReport('Rộng', cols(n), [cols(n).map(() => 'x')], INFO))
  assert.match(xml(7).get(SHOWN)!, /orientation="landscape"/)
  const wide = xml(18)
  assert.ok(Number(/fitToWidth="(\d+)"/.exec(wide.get(SHOWN)!)![1]) > 1)
  assert.match(wide.get('xl/workbook.xml')!, /Print_Titles"[^>]*>'Rộng'!\$A:\$A,'Rộng'!\$\d+:\$\d+</)
})

test('quá giới hạn một trang tính thì tách có thứ tự và liệt kê phạm vi', () => {
  const f = parts(buildReport('Nhiều', [{ header: 'Mã' }], ['a', 'b', 'c', 'd', 'e'].map(x => [x]), INFO, 3))
  const names = [...f.get('xl/workbook.xml')!.matchAll(/<sheet name="([^"]+)"/g)].map(m => m[1])
  assert.deepEqual(names, ['Nhiều', 'Dữ liệu', 'Dữ liệu (2)', 'Dữ liệu (3)'])
  assert.ok(f.get(SHOWN)!.includes('Dữ liệu (2): dòng 3 đến 4'))
  assert.ok(f.get('xl/worksheets/sheet4.xml')!.includes('>e<'))
})

test('tên trang tính không trùng sau khi cắt 31 ký tự và bỏ ký tự cấm', () => {
  const long = 'Báo cáo tiêu thụ theo mặt hàng và khách'
  const names = sheetNames([long, long + ' 2', 'a/b', 'A?B', ''])
  assert.equal(new Set(names.map(n => n.toLowerCase())).size, 5)
  assert.ok(names.every(n => n.length <= 31 && n && !/[\\/?*[\]:]/.test(n)))
})

test('Bảng phụ nằm ở trang riêng, đủ dòng, được nêu ở trang trình bày', () => {
  const f = parts(buildReport('Tỷ giá', [{ header: 'Mã' }], [['A']], { ...INFO, sections: [{ name: 'Làm tròn', columns: [{ header: 'CT' }, { header: 'Lệch', numeric: true }], rows: [['PT1', '0.35'], ['PT2', '-0.5']] }] }))
  assert.match(f.get('xl/workbook.xml')!, /name="Tỷ giá".*name="Dữ liệu".*name="Làm tròn"/)
  assert.match(f.get('xl/worksheets/sheet3.xml')!, /PT1.*<v>0\.35<\/v>.*PT2.*<v>-0\.5<\/v>/); assert.match(f.get('xl/worksheets/sheet1.xml')!, /Làm tròn \(2 dòng\)/)
})

test('sổ theo mẫu: ký hiệu mẫu, tiêu đề hai tầng gộp ô, hàng ký hiệu cột, người ký theo mẫu', () => {
  const columns = [{ header: 'Diễn giải', letter: 'D' }, { header: 'Phát sinh Nợ', group: 'Số phát sinh', label: 'Nợ', numeric: true, letter: '1' }, { header: 'Phát sinh Có', group: 'Số phát sinh', label: 'Có', numeric: true, letter: '2' }]
  const files = parts(buildReport('Sổ', columns, [['Thu', '5', null]], { company: 'Công ty A', title: 'Sổ', form: ['Mẫu số S38-DN'], totals: [['Cộng', 'x', '7']], signers: ['Người ghi sổ', 'Kế toán trưởng', 'Người đại diện theo pháp luật'] }))
  const shown = files.get('xl/worksheets/sheet1.xml')!, head = Number(/<t xml:space="preserve">Diễn giải/.exec(shown) && /r="A(\d+)"[^>]*t="inlineStr"><is><t xml:space="preserve">Diễn giải/.exec(shown)![1])
  assert.match(shown, /Mẫu số S38-DN/)
  assert.ok(shown.includes(`<mergeCell ref="A${head}:A${head + 1}"/>`) && shown.includes(`<mergeCell ref="B${head}:C${head}"/>`))
  assert.match(shown, new RegExp(`ySplit="${head + 2}"`))
  assert.ok(files.get('xl/workbook.xml')!.includes(`$${head}:$${head + 2}`))
  assert.ok(shown.indexOf('</sheetData><mergeCells') > 0 && shown.indexOf('<mergeCells') < shown.indexOf('<pageMargins'))
  assert.match(files.get('xl/worksheets/sheet2.xml')!, /Phát sinh Nợ/)
})

test('tiêu đề ba tầng gộp đúng ô; dòng chữ cuối mẫu nằm trước chỗ ký', () => {
  const columns = [{ header: 'STT' }, { header: 'Số chứng từ', group: ['Tăng', 'Chứng từ'], label: 'Số' }, { header: 'Ngày chứng từ', group: ['Tăng', 'Chứng từ'], label: 'Ngày' }, { header: 'Tên', group: 'Tăng', label: 'Tên' }]
  const shown = parts(buildReport('Sổ', columns, [['1', 'A', null, 'Máy']], { company: 'Công ty A', title: 'Sổ', after: ['Lý do giảm: Thanh lý'], signers: ['Người ghi sổ', 'Kế toán trưởng'] })).get('xl/worksheets/sheet1.xml')!
  const head = Number(/r="A(\d+)"[^>]*><is><t xml:space="preserve">STT/.exec(shown)![1])
  for (const m of [`A${head}:A${head + 2}`, `B${head}:D${head}`, `B${head + 1}:C${head + 1}`, `D${head + 1}:D${head + 2}`]) assert.ok(shown.includes(`<mergeCell ref="${m}"/>`), m)
  assert.ok(shown.indexOf('Lý do giảm') > shown.indexOf('Máy') && shown.indexOf('Lý do giảm') < shown.indexOf('Người ghi sổ'))
})

test('ERP31: giữ mã, dữ liệu phân tích không cộng cha, tổng phụ và chân trang hợp lệ', () => {
  const row = ['2026-03-01', '100']
  const cols = [{ header: 'Mã' }, { header: 'Tiền', numeric: true }]
  const f = parts(buildReport('S', cols, [['Cha', '100'], row], { ...INFO, title: 'A'.repeat(118) + '& B',
    dataRows: [row], sections: [{ name: 'Ngoại tệ', columns: cols, rows: [row], totals: [['Cộng', '100']] }] }))
  assert.match(f.get(SHOWN)!, /&amp;&amp;/)
  assert.match(f.get(SHOWN)!, /Ngoại tệ — Cộng · Tiền 100/)
  assert.match(f.get(SHOWN)!, /Cha/)
  assert.doesNotMatch(f.get(DATA)!, /Cha/)
  for (const key of [DATA, SHOWN, 'xl/worksheets/sheet3.xml']) assert.match(f.get(key)!, /2026-03-01/)
})

test('ERP32: báo đúng một dòng ngoại lệ dù bảng chính trống', () => {
  const columns = [{ header: 'Mã' }]
  const f = parts(buildReport('FX', columns, [], { ...INFO, sections: [{ name: 'Cần xem lại', columns, rows: [['PB1']] }] }))
  assert.match(f.get(SHOWN)!, /Số dòng: 1 \(0 chính, 1 phụ\)/)
  assert.match(f.get('xl/worksheets/sheet3.xml')!, /PB1/)
})
