import { readdirSync, readFileSync } from 'node:fs'
import assert from 'node:assert/strict'
import { test } from 'node:test'
import { legalForm, legalHeads, legalRow, noteHeads, noteRef, noteViews, type FiscalYear, plainSource } from './legalform.ts'
import type { Run, RunLine } from './reportrun.ts'

const YEARS: FiscalYear[] = [{ start: '2025-01-01', end: '2025-12-31' }, { start: '2026-01-01', end: '2026-12-31' }]
const run = (code: string, r: Partial<Run> = {}) => ({ code, name: 'Tên khai báo', legalReference: code.includes('DNN') ? 'Phụ lục 2 TT 133/2016/TT-BTC' : 'Phụ lục IV TT 99/2025/TT-BTC', fromDate: '2026-01-01', toDate: '2026-12-31',
  compareFrom: '2025-01-01', compareTo: '2025-12-31', lines: [], columns: null, ...r }) as unknown as Run
const line = (r: Partial<RunLine>) => ({ lineNo: 1, code: '122', name: 'Dự phòng (*)', indent: 0, bold: false, note: null, value: '-1000', compareValue: '20', error: null, ...r }) as unknown as RunLine
const heads = (r: Run) => legalHeads(legalForm(r)!, r, YEARS).map(h => (h.group ? `${h.group}/${h.label}` : h.label))

test('nhãn cột theo mẫu pháp định: B01 cuối năm, đầu năm; B02, B03 năm nay, năm trước', () => {
  assert.deepEqual(heads(run('B01-DN')), ['TÀI SẢN', 'Mã số', 'Thuyết minh', 'Số cuối năm', 'Số đầu năm'])
  assert.deepEqual(heads(run('B01a-DNN')), ['CHỈ TIÊU', 'Mã số', 'Thuyết minh', 'Số cuối năm', 'Số đầu năm'])
  assert.deepEqual(heads(run('B02-DNN')).slice(3), ['Năm nay', 'Năm trước'])
  assert.deepEqual(heads(run('B03-DNKLT-GT')).slice(3), ['Năm nay', 'Năm trước'])
})

test('báo cáo giữa niên độ: số cuối quý, và cột quý, lũy kế gộp hai tầng', () => {
  const q2 = { fromDate: '2026-04-01', toDate: '2026-06-30' }
  assert.deepEqual(heads(run('B01A-DN', q2)).slice(3), ['Số cuối quý', 'Số đầu năm'])
  assert.deepEqual(heads(run('B02A-DN', { ...q2, compareFrom: '2025-04-01', compareTo: '2025-06-30', columns: ['Quý này', 'Lũy kế từ đầu năm'] })).slice(3),
    ['Quý 2/Năm nay', 'Quý 2/Năm trước', 'Lũy kế từ đầu năm đến cuối quý này/Năm nay', 'Lũy kế từ đầu năm đến cuối quý này/Năm trước'])
  assert.deepEqual(heads(run('B03A-DN', { fromDate: '2026-01-01', toDate: '2026-06-30', compareFrom: '2025-01-01', compareTo: '2025-06-30' })).slice(3),
    ['Lũy kế từ đầu năm đến cuối quý này/Năm nay', 'Lũy kế từ đầu năm đến cuối quý này/Năm trước'])
})

test('kỳ không khớp niên độ thì ghi ngày thật, không ghi nhãn sai', () => {
  assert.deepEqual(heads(run('B01-DN', { toDate: '2026-05-10', compareTo: '2025-06-30' })).slice(3), ['Số tại 10/05/2026', 'Số tại 30/06/2025'])
  assert.deepEqual(heads(run('B02-DN', { toDate: '2026-05-10', compareFrom: '2024-01-01', compareTo: '2024-05-10' })).slice(3), ['01/01/2026 – 10/05/2026', '01/01/2024 – 10/05/2024'])
})

test('không chạy kỳ so sánh thì cột của mẫu vẫn còn và để trống', () => {
  const r = run('B02-DN', { compareFrom: null, compareTo: null })
  assert.equal(heads(r).length, 5); assert.deepEqual(legalRow(legalForm(r)!, r, line({ code: '01', name: 'Doanh thu', value: '5' })).slice(3), ['5', ''])
})

test('cột Thuyết minh chỉ nhận số tham chiếu, lời giải thích cách lấy số không in ra', () => {
  assert.equal(noteRef('V.12'), 'V.12'); assert.equal(noteRef('VI.3a'), 'VI.3a'); assert.equal(noteRef('Dư Nợ 121'), ''); assert.equal(noteRef('B.1.4.a'), ''); assert.equal(noteRef(null), '')
})

test('số âm ghi trong ngoặc đơn, phần ký theo từng thông tư', () => {
  const r = run('B01-DN'); assert.deepEqual(legalRow(legalForm(r)!, r, line({})).slice(3), ['(1.000)', '20'])
  assert.deepEqual([legalForm(r)!.signers[0], legalForm(r)!.dated], ['Người lập', 'Phê duyệt'])
  const s = legalForm(run('B02-DNN'))!; assert.deepEqual([s.signers[0], s.dated], ['Người lập biểu', 'Lập'])
  assert.match(s.law, /133\/2016\/TT-BTC/)
})

test('F01-DNN: số hiệu đứng trước tên, không có cột Thuyết minh, ba cặp Nợ Có', () => {
  const cols = ['Số dư đầu kỳ Nợ', 'Số dư đầu kỳ Có', 'Phát sinh Nợ', 'Phát sinh Có', 'Số dư cuối kỳ Nợ', 'Số dư cuối kỳ Có'], r = run('F01-DNN', { compareFrom: null, compareTo: null, columns: cols })
  assert.deepEqual(heads(r), ['Số hiệu tài khoản', 'Tên tài khoản', 'Số dư đầu kỳ/Nợ', 'Số dư đầu kỳ/Có', 'Số phát sinh trong kỳ/Nợ', 'Số phát sinh trong kỳ/Có', 'Số dư cuối kỳ/Nợ', 'Số dư cuối kỳ/Có'])
  assert.deepEqual(legalRow(legalForm(r)!, r, line({ code: '111', name: 'Tiền mặt', values: ['1', '', '2', '3', '0', ''] })).slice(0, 3), ['111', 'Tiền mặt', '1'])
})

test('mẫu tự khai không viện dẫn thông tư thì không mang hình thức mẫu pháp định', () => {
  assert.equal(legalForm(run('B01-DN', { legalReference: null })), null); assert.equal(legalForm(run('QT-01')), null)
})

test('bảng thuyết minh B09 một cột số ghi năm nay, năm trước; bảng có cột riêng giữ nguyên nhãn', () => {
  assert.deepEqual(noteHeads(run('B09-DN-VII'), YEARS), ['Năm nay', 'Năm trước'])
  assert.deepEqual(noteHeads(run('B09-DN-VII', { compareFrom: null, compareTo: null }), YEARS), ['Năm nay'])
  assert.deepEqual(noteHeads(run('B09-DNN-V', { columns: ['Cuối năm', 'Đầu năm'], compareFrom: null, compareTo: null }), YEARS), ['Cuối năm', 'Đầu năm'])
})

test('bảng thuyết minh có cột riêng không kèm cột kỳ so sánh; biến động vốn tách năm trước và năm nay thành hai bảng', () => {
  const l = line({ values: ['1'], compareValues: ['2'] })
  const assets = noteViews(run('B09-DN-V9', { name: 'TSCĐ hữu hình', columns: ['Nhà cửa'], lines: [l] }))
  assert.deepEqual(assets.map(v => [v.caption, v.run.compareFrom, v.run.lines[0].values]), [[null, null, ['1']]])
  const equity = noteViews(run('B09-DN-V27', { name: 'Biến động vốn chủ sở hữu', columns: ['Vốn góp'], lines: [l] }))
  assert.deepEqual(equity.map(v => [v.caption, v.run.fromDate, v.run.lines[0].values]), [['Năm trước', '2025-01-01', ['2']], ['Năm nay', '2026-01-01', ['1']]])
  assert.equal(noteViews(run('B09-DN-VII'))[0].run.compareFrom, '2025-01-01')
})

test('căn cứ và lời giải thích của mọi mẫu đi kèm hiện ra không còn chữ Công báo', () => {
  assert.equal(plainSource('Mẫu số B 09 - DN, Phụ lục IV TT 99/2025/TT-BTC (Công báo 1577+1578); hướng dẫn lập: Phần E (Công báo 1581+1582); mục V.11'), 'Mẫu số B 09 - DN, Phụ lục IV TT 99/2025/TT-BTC; hướng dẫn lập: Phần E; mục V.11')
  assert.equal(plainSource('Phụ lục IV, Công báo 1579+1580, mục 3'), 'Phụ lục IV, mục 3')
  assert.equal(plainSource('Công báo số 1575+1576'), ''); assert.equal(plainSource(null), '')
  let seen = 0
  for (const dir of ['TT99-2025', 'TT133-2016']) { const root = new URL(`../../legal/${dir}/`, import.meta.url)
    for (const f of readdirSync(root).filter(x => /^mau-.*json$/.test(x))) { const d = JSON.parse(readFileSync(new URL(f, root), 'utf8')) as { legalReference: string; lines: { note: string | null }[] }
      for (const s of [d.legalReference, ...d.lines.map(l => l.note)]) { if (/công báo/i.test(s ?? '')) seen++; assert.doesNotMatch(plainSource(s), /công báo|\(\s*\)|\s[;,.]|;\s*;/i, `${f}: ${s}`) } } }
  assert.ok(seen > 30)
})
