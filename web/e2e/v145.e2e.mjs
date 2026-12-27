// Danh mục và Thiết lập & Quản trị là hai phân hệ riêng trên thanh bên.
import assert from 'node:assert/strict'
import { mkdirSync } from 'node:fs'
import path from 'node:path'
import { test } from 'node:test'
import { goScreen, open } from './lib.mjs'

const shot = async (page, name) => { if (process.env.E2E_OUT) { mkdirSync(process.env.E2E_OUT, { recursive: true }); await page.screenshot({ path: path.join(process.env.E2E_OUT, `${name}.png`), fullPage: true }) } }

test('Thanh bên có Danh mục và Thiết lập & Quản trị riêng; từng danh mục là một tab; Thiết lập không còn danh mục', { timeout: 120_000 }, async () => {
  const page = await open('ktt')
  const side = name => page.locator('.sidebar').getByRole('button', { name: new RegExp(`${name}$`) })
  const tabs = () => page.locator('.module-tabs [role=tab]').allTextContents()
  await side('Danh mục').click()
  assert.deepEqual(await tabs(), ['Quy trình', 'Hệ thống tài khoản', 'Danh mục đối tượng', 'Kho, vật tư', 'Tài khoản ngân hàng', 'Bộ phận', 'Nhóm danh mục', 'Nhập từ Excel/CSV'])
  await shot(page, 'phan-he-danh-muc')
  for (const [tab, title] of [['Hệ thống tài khoản', 'Hệ thống tài khoản'], ['Kho, vật tư', 'Kho, vật tư'], ['Tài khoản ngân hàng', 'Tài khoản ngân hàng của công ty'], ['Nhập từ Excel/CSV', 'Nhập từ Excel/CSV']]) {
    await page.getByRole('tab', { name: tab }).click()
    await page.getByRole('heading', { name: title, exact: true, level: 2 }).waitFor()
  }
  await page.getByRole('tab', { name: 'Hệ thống tài khoản' }).click(); await page.locator('tbody tr').first().waitFor()
  await shot(page, 'danh-muc-tai-khoan')
  await side('Thiết lập & Quản trị').click()
  assert.deepEqual(await tabs(), ['Quy trình', 'Thiết lập', 'Số dư ban đầu', 'Quản trị'])
  await page.getByRole('tab', { name: 'Thiết lập' }).click()
  await page.locator('tr[data-step=stock]').waitFor()
  assert.deepEqual(await page.locator('.side-nav h3').allTextContents(), ['Khởi tạo & Chuyển tiếp', 'Hạch toán & Thuế', 'Kho, Chứng từ & In'])
  assert.deepEqual((await page.locator('.side-nav button').allTextContents()).map(x => x.replace(' ↗', '')), ['Thiết lập ban đầu', 'Năm tài chính', 'Số dư ban đầu', 'Nhập Excel/CSV', 'Chế độ kế toán', 'Hệ thống tài khoản', 'Vai trò tài khoản', 'Hạch toán tự động & Kết chuyển', 'Kỳ kê khai GTGT',
    'Kho & Vật tư', 'Tài khoản ngân hàng', 'Bộ mã chứng từ', 'Quy trình duyệt', 'Mẫu in'])
  await shot(page, 'phan-he-he-thong')
  // Việc thuộc danh mục mở thẳng sang phân hệ Danh mục.
  await page.locator('tr[data-step=stock]').getByRole('button').click()
  await page.getByRole('heading', { name: 'Kho, vật tư', exact: true, level: 2 }).waitFor()
  assert.match(await page.locator('.sidebar button.active').textContent(), /Danh mục$/)
  // Nút "Mở chỗ khai" ở câu báo lỗi vẫn gửi tên tab cũ: phải tới đúng màn danh mục.
  await page.locator('.sidebar').getByRole('button', { name: /Tổng quan$/ }).click()
  await goScreen(page, 'setup', undefined, { setupTab: 'stock' })
  await page.getByRole('heading', { name: 'Kho, vật tư', exact: true, level: 2 }).waitFor()
  await goScreen(page, 'setup', undefined, { setupTab: 'roles' })
  await page.locator('.side-nav button[aria-current=page]', { hasText: 'Vai trò tài khoản' }).waitFor()
})
