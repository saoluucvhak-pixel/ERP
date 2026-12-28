import { test } from 'node:test'
import assert from 'node:assert/strict'
import { deflateRawSync } from 'node:zlib'
import { buildXlsx, crc32 } from './xlsx.ts'
import { excelDate, headerKey, isDateFormat, numberText, parseCsv, readImportDate, readSheetFile, readWorkbook, readXlsx, readZip } from './sheetread.ts'

const enc = new TextEncoder()

/** Zip with DEFLATE entries, as Excel writes them. */
function zipDeflate(entries: [string, string][]): Uint8Array {
  const parts: Uint8Array[] = [], central: Uint8Array[] = []
  let offset = 0
  for (const [name, text] of entries) {
    const data = enc.encode(text), packed = new Uint8Array(deflateRawSync(data)), nameBytes = enc.encode(name)
    const local = new DataView(new ArrayBuffer(30))
    local.setUint32(0, 0x04034b50, true); local.setUint16(8, 8, true); local.setUint32(14, crc32(data), true)
    local.setUint32(18, packed.length, true); local.setUint32(22, data.length, true); local.setUint16(26, nameBytes.length, true)
    parts.push(new Uint8Array(local.buffer), nameBytes, packed)
    const cen = new DataView(new ArrayBuffer(46))
    cen.setUint32(0, 0x02014b50, true); cen.setUint16(10, 8, true); cen.setUint32(16, crc32(data), true)
    cen.setUint32(20, packed.length, true); cen.setUint32(24, data.length, true); cen.setUint16(28, nameBytes.length, true); cen.setUint32(42, offset, true)
    central.push(new Uint8Array(cen.buffer), nameBytes)
    offset += 30 + nameBytes.length + packed.length
  }
  const size = central.reduce((n, p) => n + p.length, 0)
  const end = new DataView(new ArrayBuffer(22))
  end.setUint32(0, 0x06054b50, true); end.setUint16(8, entries.length, true); end.setUint16(10, entries.length, true)
  end.setUint32(12, size, true); end.setUint32(16, offset, true)
  const all = [...parts, ...central, new Uint8Array(end.buffer)]
  const out = new Uint8Array(all.reduce((n, p) => n + p.length, 0))
  let pos = 0
  for (const p of all) { out.set(p, pos); pos += p.length }
  return out
}

test('reads back a workbook written by buildXlsx (inline strings, numbers, gaps)', async () => {
  const bytes = buildXlsx('TK', [{ header: 'Mã' }, { header: 'Tên' }, { header: 'Số tiền', numeric: true }],
    [['111', 'Tiền mặt & quỹ', '1500000.25'], ['', null, '-3']])
  assert.deepEqual(await readXlsx(bytes), [['Mã', 'Tên', 'Số tiền'], ['111', 'Tiền mặt & quỹ', '1500000.25'], ['', '', '-3']])
})

test('reads an Excel-style deflated workbook with shared strings and the first sheet from the relationships', async () => {
  const zip = zipDeflate([
    ['xl/workbook.xml', '<workbook xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="Số dư" sheetId="3" r:id="rId7"/></sheets></workbook>'],
    ['xl/_rels/workbook.xml.rels', '<Relationships><Relationship Id="rId7" Type="ws" Target="worksheets/sheet3.xml"/></Relationships>'],
    ['xl/sharedStrings.xml', '<sst><si><t>Mã TK</t></si><si><r><t>Khách </t></r><r><t xml:space="preserve">A&amp;B</t></r><rPh><t>x</t></rPh></si></sst>'],
    ['xl/worksheets/sheet3.xml', '<worksheet><sheetData><row r="1"><c r="A1" t="s"><v>0</v></c><c r="C1" t="s"><v>1</v></c></row>' +
      '<row r="3"><c r="A3"><v>1234.5599999999999</v></c><c r="B3" t="b"><v>1</v></c><c r="C3" t="str"><v>=x</v></c></row></sheetData></worksheet>'],
  ])
  assert.equal((await readZip(zip)).size, 4)
  assert.deepEqual(await readXlsx(zip), [['Mã TK', '', 'Khách A&B'], [], ['1234.56', '1', '=x']])
})

test('CSV: delimiter detection, quotes, CRLF, BOM', () => {
  assert.deepEqual(parseCsv('﻿Mã;Tên;Nợ\r\n131;"Công ty ""A""; chi nhánh";1.000.000\r\n'), [['Mã', 'Tên', 'Nợ'], ['131', 'Công ty "A"; chi nhánh', '1.000.000']])
  assert.deepEqual(parseCsv('a,b\n"x\ny",2'), [['a', 'b'], ['x\ny', '2']])
})

test('helpers: header keys, Excel number precision, date serials', () => {
  assert.equal(headerKey('  Mã đối tượng (*) '), 'ma doi tuong')
  assert.equal(headerKey('Số dư Nợ'), 'so du no')
  assert.equal(numberText('1500000'), '1500000')
  assert.equal(numberText('0.30000000000000004'), '0.3')
  assert.equal(numberText('1E-3'), '0.001')
  assert.equal(excelDate('46023'), '2026-01-01')
  assert.equal(excelDate('31/01/2026'), '31/01/2026')
})

// ------------------------------------------------------------------ ERP-10: trang, quan hệ, hệ ngày, công thức, CSV

const R = 'http://schemas.openxmlformats.org/officeDocument/2006/relationships'
const sheetXml = (rows: string) => `<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>${rows}</sheetData></worksheet>`
const two = (a: string, b: string) => sheetXml(`<row r="1"><c r="A1" t="inlineStr"><is><t>Ma</t></is></c><c r="B1" t="inlineStr"><is><t>Gia</t></is></c></row><row r="2"><c r="A2" t="inlineStr"><is><t>${a}</t></is></c><c r="B2"><v>${b}</v></c></row>`)

test('ERP-10: quan hệ đọc theo namespace, không phụ thuộc thứ tự thuộc tính hay tiền tố; trang theo thứ tự workbook', async () => {
  const zip = zipDeflate([
    ['_rels/.rels', `<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Type="${R}/officeDocument" Target="xl/workbook.xml" Id="rId1"/></Relationships>`],
    ['xl/workbook.xml', `<workbook xmlns:rel='${R}'><sheets><sheet rel:id='rId9' name='New' sheetId='2'/><sheet name="Old" rel:id="rId8" sheetId="1"/></sheets></workbook>`],
    ['xl/_rels/workbook.xml.rels', '<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Target="worksheets/sheet1.xml" Type="ws" Id="rId8"/><Relationship Target="/xl/worksheets/sheet2.xml" Id="rId9" Type="ws"/></Relationships>'],
    ['xl/worksheets/sheet1.xml', two('A', '100')], ['xl/worksheets/sheet2.xml', two('A', '200')],
  ])
  const book = await readWorkbook(zip)
  assert.deepEqual(book.sheets.map(s => [s.name, s.hidden, s.size.rows, s.size.cols]), [['New', false, 2, 2], ['Old', false, 2, 2]])
  assert.equal(book.active, 0)
  assert.deepEqual(await readXlsx(zip), [['Ma', 'Gia'], ['A', '200']])
  assert.deepEqual(await readXlsx(zip, undefined, 1), [['Ma', 'Gia'], ['A', '100']])
})

test('ERP-10: không giải được quan hệ thì báo lỗi, không âm thầm lấy sheet1', async () => {
  const zip = zipDeflate([
    ['xl/workbook.xml', '<workbook xmlns:r="sai"><sheets><sheet name="New" sheetId="2" r:id="rId9"/></sheets></workbook>'],
    ['xl/_rels/workbook.xml.rels', '<Relationships><Relationship Id="rId9" Type="ws" Target="worksheets/sheet2.xml"/></Relationships>'],
    ['xl/worksheets/sheet1.xml', two('A', '100')], ['xl/worksheets/sheet2.xml', two('A', '200')],
  ])
  await assert.rejects(readWorkbook(zip), /Không tìm thấy nội dung trang "New"/)
})

test('ERP-10: trang ẩn được đánh dấu; mặc định lấy trang đang mở, không lấy trang ẩn đứng đầu', async () => {
  const zip = zipDeflate([
    ['xl/workbook.xml', `<workbook xmlns:r="${R}"><bookViews><workbookView activeTab="0"/></bookViews><sheets><sheet name="Ẩn" sheetId="1" state="hidden" r:id="rId1"/><sheet name="Bảng giá" sheetId="2" r:id="rId2"/></sheets></workbook>`],
    ['xl/_rels/workbook.xml.rels', '<Relationships><Relationship Id="rId1" Target="worksheets/sheet1.xml"/><Relationship Id="rId2" Target="worksheets/sheet2.xml"/></Relationships>'],
    ['xl/worksheets/sheet1.xml', two('A', '1')], ['xl/worksheets/sheet2.xml', two('A', '2')],
  ])
  const book = await readWorkbook(zip)
  assert.deepEqual([book.active, book.sheets[0].hidden, book.sheets[1].name], [1, true, 'Bảng giá'])
  assert.deepEqual((await readXlsx(zip))[1], ['A', '2'])
})

const dated = (date1904: boolean, style: number) => zipDeflate([
  ['xl/workbook.xml', `<workbook xmlns:r="${R}">${date1904 ? '<workbookPr date1904="1"/>' : ''}<sheets><sheet name="S" sheetId="1" r:id="rId1"/></sheets></workbook>`],
  ['xl/_rels/workbook.xml.rels', `<Relationships><Relationship Id="rId1" Target="worksheets/sheet1.xml"/><Relationship Id="rId2" Type="${R}/styles" Target="styles.xml"/></Relationships>`],
  ['xl/styles.xml', '<styleSheet><numFmts count="1"><numFmt numFmtId="164" formatCode="dd/mm/yyyy"/></numFmts><cellXfs count="3"><xf numFmtId="0"/><xf numFmtId="14"/><xf numFmtId="164"/></cellXfs></styleSheet>'],
  ['xl/worksheets/sheet1.xml', sheetXml(`<row r="1"><c r="A1" s="${style}"><v>${date1904 ? 44634 : 46096}</v></c><c r="B1" t="inlineStr"><is><t>15/03/2026</t></is></c></row>`)],
])

test('ERP-10: ô ngày theo hệ 1900 và 1904 đều ra 15/03/2026; chữ ngày giữ nguyên; ô số không định dạng ngày vẫn là số', async () => {
  assert.deepEqual(await readXlsx(dated(true, 1)), [['2026-03-15', '15/03/2026']])
  assert.deepEqual(await readXlsx(dated(false, 2)), [['2026-03-15', '15/03/2026']])
  assert.deepEqual(await readXlsx(dated(true, 0)), [['44634', '15/03/2026']])
  assert.equal((await readWorkbook(dated(true, 0))).date1904, true)
  assert.equal(excelDate('44634', true), '2026-03-15')
  assert.equal(excelDate('44634'), '2022-03-14')
  assert.deepEqual([isDateFormat('dd/mm/yyyy h:mm'), isDateFormat('mmm-yy'), isDateFormat('h:mm:ss'), isDateFormat('[h]:mm'), isDateFormat('#,##0.00')], [true, true, false, false, false])
})

test('ERP-10: công thức chưa có kết quả là lỗi, không phải ô trống hay số 0', async () => {
  const zip = zipDeflate([
    ['xl/workbook.xml', `<workbook xmlns:r="${R}"><sheets><sheet name="S" sheetId="1" r:id="rId1"/></sheets></workbook>`],
    ['xl/_rels/workbook.xml.rels', '<Relationships><Relationship Id="rId1" Target="worksheets/sheet1.xml"/></Relationships>'],
    ['xl/worksheets/sheet1.xml', sheetXml('<row r="2"><c r="C2"><v>100</v></c><c r="D2"><f>B2*C2</f></c><c r="E2"><f>1+1</f><v>2</v></c></row>')],
  ])
  const s = (await readWorkbook(zip)).sheets[0]
  assert.deepEqual(s.problems.map(p => p.ref), ['D2'])
  assert.deepEqual(s.rows[1], ['', '', '100', '', '2'])
  await assert.rejects(readSheetFile(new File([zip as Uint8Array<ArrayBuffer>], 'a.xlsx')), /D2/)
})

test('ERP-10: CSV sai cấu trúc báo lỗi kèm dòng; dấu nháy thoát và dấu phân cách trong chuỗi đọc đúng', () => {
  assert.throws(() => parseCsv('Ma;So tien;Ghi chu\nA;100;"dang do\nB;200;X'), /Dòng 2 .*dấu nháy mở chưa được đóng/)
  assert.throws(() => parseCsv('Ma,Ghi chu\nA,"x"y'), /Dòng 2 .*sau dấu nháy đóng/)
  assert.deepEqual(parseCsv('Ma,Ghi chu,Tien\nA,"nói ""chào"", rồi đi",100\nB,"có, dấu phẩy",200'), [['Ma', 'Ghi chu', 'Tien'], ['A', 'nói "chào", rồi đi', '100'], ['B', 'có, dấu phẩy', '200']])
  assert.deepEqual(parseCsv('a,""\n1,2'), [['a', ''], ['1', '2']])
})

test('ERP-10: ngày nhập từ tệp chỉ nhận ngày có thật; số chỉ là ngày khi đến từ ô số của .xlsx', () => {
  assert.deepEqual(readImportDate('15/03/2026'), { value: '2026-03-15' })
  assert.deepEqual(readImportDate('2026-3-5'), { value: '2026-03-05' })
  assert.match((readImportDate('31/02/2026') as { error: string }).error, /không phải ngày có thật/)
  assert.match((readImportDate('46096') as { error: string }).error, /là số/)
  assert.deepEqual(readImportDate('46096', { serial: true }), { value: '2026-03-15' })
  assert.deepEqual(readImportDate('44634', { serial: true, date1904: true }), { value: '2026-03-15' })
})
