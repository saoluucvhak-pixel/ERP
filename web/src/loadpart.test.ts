import assert from 'node:assert/strict'
import { readFileSync, readdirSync } from 'node:fs'
import { test } from 'node:test'
import { loadPart } from './loadpart.ts'

test('tải được thì trả đúng phần đã tải, tải hỏng thì báo cách xử lý', async () => {
  assert.equal(await loadPart(Promise.resolve(7)), 7)
  await assert.rejects(loadPart(Promise.reject(new TypeError('Failed to fetch dynamically imported module'))), /lưu việc đang làm rồi tải lại trang/)
})

test('trình ghi Excel và các hộp thoại ít dùng không nằm trong gói tải lần đầu', () => {
  const dir = new URL('./', import.meta.url)
  for (const f of readdirSync(dir).filter(f => /\.tsx?$/.test(f) && !f.endsWith('.test.ts')))
    for (const part of ['xlsx', 'Appearance', 'PrintPrefs', 'Home'])
      assert.doesNotMatch(readFileSync(new URL(f, dir), 'utf8'), new RegExp(`^import (?!type )[^\\n]*'\\./${part}'`, 'm'), `${f} nạp thẳng ${part}`)
})
