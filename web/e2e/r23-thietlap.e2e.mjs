// Rà soát đợt 23 (01/01/2027), nhóm thiết lập: đổi ngày cắt ở bảng đối chiếu số dư ban đầu thì báo kết quả cũ và ẩn nút xuất cho tới khi đối chiếu lại.
import test from 'node:test'
import assert from 'node:assert/strict'
import { goScreen, open } from './lib.mjs'

test('R23 P1 đối chiếu số dư ban đầu: đổi ngày cắt mà chưa bấm Đối chiếu thì không xuất kết quả của ngày cũ', { timeout: 120_000 }, async () => {
  const page = await open('ketoan')
  await goScreen(page, 'opening')
  const panel = page.locator('[data-section=opening-reconcile]')
  await panel.getByRole('button', { name: 'Đối chiếu' }).waitFor()
  await panel.locator('p', { hasText: 'mục khớp' }).first().waitFor()
  await panel.locator('input[type=date]').fill('2031-01-01')
  await panel.locator('[role=status]', { hasText: 'Bấm Đối chiếu để xem ngày mới' }).waitFor()
  assert.equal(await panel.getByRole('button', { name: /Xuất Excel/ }).count(), 0, 'không xuất kết quả của ngày cũ')
})
