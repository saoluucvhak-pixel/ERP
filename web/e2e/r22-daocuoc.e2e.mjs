// ERP 22 (rà soát 01/01/2027), nhóm 2–3: danh sách chỉ đọc bảng phân bổ cước có vật tư lệnh trả lại sau lần phân bổ mở được từ tab Chi phí mua.
import test from 'node:test'
import assert from 'node:assert/strict'
import { goScreen, open } from './lib.mjs'

test('R22 cước theo vật tư trả lại: danh sách chỉ đọc mở được, máy chủ trả danh sách', { timeout: 90_000 }, async () => {
  const page = await open('ktt')
  await goScreen(page, 'stock', undefined, { stockTab: 'landed' })
  const panel = page.locator('[data-section=returned-freight]')
  await panel.locator('summary').click()
  const loaded = page.waitForResponse(r => /\/api\/landed-costs\/returned-after/.test(r.url()))
  await panel.getByRole('button', { name: 'Kiểm tra' }).click()
  assert.equal((await loaded).status(), 200)
  await panel.locator('[role=status]:has-text("Không có bảng phân bổ nào cần xem"), table[aria-label="Cước theo vật tư trả lại"]').first().waitFor()
  await page.close()
})
