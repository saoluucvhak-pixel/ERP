// ERP 22 (rà soát 01/01/2027), nhóm 3: lỗi tải danh mục lô không thành "chưa có vật tư theo dõi lô"; /periods lỗi thì Tổng quan không hiện 0/0 kỳ, không cho mở Đối chiếu dữ liệu;
// danh sách chỉ đọc phiếu đã ghi sổ lệch biên bản kiểm nghiệm mở được. Số liệu là số thử.
import test from 'node:test'
import assert from 'node:assert/strict'
import { goScreen, open } from './lib.mjs'

test('R22 P1 lô: danh mục vật tư lỗi trong khi báo cáo lô có dòng thì báo lỗi, có Tải lại, không hướng dẫn bật cấu hình', { timeout: 90_000 }, async () => {
  const page = await open('ktt')
  await page.route('**/api/items', route => route.fulfill({ status: 500, contentType: 'application/json', body: JSON.stringify({ code: 'TEST', message: 'Lỗi thử' }) }))
  await page.route('**/api/stock/lots?**', route => route.fulfill({ status: 200, contentType: 'application/json',
    body: JSON.stringify([{ lotId: 'l1', warehouseCode: 'K', itemCode: 'A', itemName: 'Vật tư A', unit: 'kg', lotCode: 'LO1', isSerial: false, manufacturedDate: null, expiryDate: null, quantity: '100', value: null, daysToExpiry: null, expired: false, nearExpiry: false }]) }))
  await goScreen(page, 'stock', undefined, { stockTab: 'lots' })
  await page.locator('[role=alert]', { hasText: 'Không tải được danh mục vật tư' }).waitFor()
  await page.locator('td', { hasText: 'LO1' }).first().waitFor()
  assert.equal(await page.getByText('Chưa có vật tư nào theo dõi lô').count(), 0, 'lỗi tải không phải là chưa theo dõi lô')
  await page.unroute('**/api/items')
  await page.locator('[role=alert]').getByRole('button', { name: 'Tải lại' }).click()
  await page.locator('[role=alert]', { hasText: 'Không tải được danh mục vật tư' }).waitFor({ state: 'detached' })
  await page.close()
})

test('R22 P1 Tổng quan: /periods lỗi thì không hiện 0/0 kỳ, nút Đối chiếu dữ liệu tắt; tải lại được thì hiện số kỳ thật', { timeout: 90_000 }, async () => {
  const page = await open('ktt')
  await page.route('**/api/periods', route => route.abort('internetdisconnected'))
  await goScreen(page, 'home')
  const controls = page.locator('[data-section=controls]')
  await controls.locator('[data-kind=periods]', { hasText: 'Không tải được kỳ kế toán' }).waitFor()
  assert.doesNotMatch(await controls.innerText(), /kỳ đang mở \//, 'không hiện số kỳ khi chưa tải được')
  assert.doesNotMatch(await controls.innerText(), /Chưa có kỳ kế toán chứa ngày/, 'lỗi tải không phải là chưa mở kỳ')
  assert.ok(await page.getByRole('button', { name: 'Đối chiếu dữ liệu' }).isDisabled(), 'không mở đối chiếu với kỳ đoán')
  await page.unroute('**/api/periods')
  await controls.getByRole('button', { name: 'Tải lại kỳ' }).click()
  await controls.getByText(/kỳ đang mở \/ \d+ kỳ trong năm tài chính/).waitFor()
  assert.ok(await page.getByRole('button', { name: 'Đối chiếu dữ liệu' }).isEnabled())
  await page.close()
})

test('R22 đối chiếu kiểm nghiệm: danh sách chỉ đọc mở được từ màn Cung ứng', { timeout: 90_000 }, async () => {
  const page = await open('ketoan')
  await goScreen(page, 'procurement')
  const panel = page.locator('[data-section=qc-audit]')
  await panel.locator('summary').click()
  const loaded = page.waitForResponse(r => /\/api\/cycles\/procurement\/qc-audit$/.test(r.url()))
  await panel.getByRole('button', { name: 'Kiểm tra' }).click()
  assert.equal((await loaded).status(), 200)
  await panel.locator('[role=status]:has-text("Không có phiếu nào lệch"), table[aria-label="Phiếu lệch kiểm nghiệm"]').first().waitFor()
  await page.close()
})
