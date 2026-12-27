import test from 'node:test'
import assert from 'node:assert/strict'
import { isOldBuild } from './appbuild.ts'

test('trang là bản cũ khi máy chủ đổi bản giữa chừng hoặc phục vụ tệp giao diện khác tệp đang chạy', () => {
  assert.equal(isOldBuild('aa.index-1.js', 'aa.index-1.js', 'index-1.js'), false)
  assert.equal(isOldBuild('bb.index-1.js', 'aa.index-1.js', 'index-1.js'), true, 'máy chủ vừa được nâng cấp')
  assert.equal(isOldBuild('bb.index-2.js', 'bb.index-2.js', 'index-1.js'), true, 'mở ra đã là giao diện cũ lấy từ bộ nhớ đệm')
  assert.equal(isOldBuild('bb.', 'bb.', 'index-1.js'), false, 'máy chủ không phục vụ giao diện thì không so được')
  assert.equal(isOldBuild('bb.index-2.js', 'bb.index-2.js', ''), false, 'chạy bằng vite dev')
})
