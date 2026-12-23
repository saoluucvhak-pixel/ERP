import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { test } from 'node:test'
import { parseOutline } from './narrative.ts'

test('khung thuyết minh: đánh số theo phần, bỏ gợi ý của phần mềm và dòng thường', () => {
  assert.deepEqual(parseOutline('# Tiêu đề\n1. trước phần\n## I. Đặc điểm\n1. Hình thức sở hữu vốn.\n2. Kỳ kế toán. — HAK: lấy từ Thiết lập.\nghi chú\n## IX. Khác\n'),
    [{ section: 'I.1', title: 'Hình thức sở hữu vốn' }, { section: 'I.2', title: 'Kỳ kế toán' }, { section: 'IX', title: 'Khác' }])
})
test('khung thuyết minh: tệp khung kèm theo đọc được và không trùng đề mục', () => {
  const items = parseOutline(readFileSync(new URL('../../legal/TT99-2025/mau-B09-DN-thuyet-minh.md', import.meta.url), 'utf8'))
  assert.ok(items.length > 20, String(items.length))
  assert.equal(new Set(items.map(i => i.section)).size, items.length)
  assert.ok(items.every(i => !/HAK:/.test(i.title)))
})
