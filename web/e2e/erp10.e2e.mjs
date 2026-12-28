// ERP-10 đợt A: nhập tệp thật trên màn Nhập dữ liệu: chọn trang, hệ ngày 1904, CSV sai cấu trúc, đổi trang thì phải kiểm tra lại.
import test from 'node:test'
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { goScreen, open, visible } from './lib.mjs'

const label = (page, text) => page.locator(`label:has-text("${text}")`).first()
const fixture = name => ({ name, mimeType: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet', buffer: readFileSync(new URL(`./fixtures/${name}`, import.meta.url)) })

test('ERP-10: tệp hệ ngày 1904 có trang ẩn đứng đầu: mở đúng trang đang hiện, ngày 15/03/2026, đổi trang thì bỏ kết quả kiểm tra', async () => {
  const page = await open('ktt')
  await goScreen(page, 'import')
  await label(page, 'Loại dữ liệu').locator('select').selectOption('vouchers')
  await page.locator('input[type=file]').setInputFiles(fixture('erp10-chung-tu-1904.xlsx'))
  const sheet = page.getByRole('combobox', { name: 'Trang tính' })
  await sheet.waitFor()
  assert.deepEqual(await sheet.locator('option').allInnerTexts(), ['1. Cũ (đang ẩn) · 3 dòng × 7 cột', '2. Mới · 3 dòng × 7 cột · trang đang mở khi lưu'])
  await visible(page, 'h3:has-text("trang “Mới”: 2 dòng dữ liệu")')
  await visible(page, 'text=Tệp dùng hệ ngày 1904')
  assert.ok((await page.locator('table.grid tbody tr').first().innerText()).includes('15/03/2026'))
  await page.getByRole('button', { name: 'Kiểm tra', exact: true }).click()
  const commit = page.getByRole('button', { name: 'Tạo chứng từ (Nháp)' })
  await page.waitForFunction(() => [...document.querySelectorAll('button')].some(b => b.textContent.includes('Tạo chứng từ (Nháp)') && !b.disabled))
  await sheet.selectOption({ index: 0 })
  await visible(page, 'h3:has-text("trang “Cũ”: 2 dòng dữ liệu")')
  assert.ok(await commit.isDisabled(), 'đổi trang sau khi kiểm tra thì phải kiểm tra lại')
})

test('ERP-10: CSV thiếu dấu nháy đóng báo lỗi kèm dòng, không nuốt dòng sau vào ghi chú', async () => {
  const page = await open('ktt')
  await goScreen(page, 'import')
  await label(page, 'Loại dữ liệu').locator('select').selectOption('opening')
  await page.locator('input[type=file]').setInputFiles({ name: 'sai.csv', mimeType: 'text/csv', buffer: Buffer.from('Mã TK;Dư Nợ;Diễn giải\nCASH;100;"đang dở\nRETAINED;;100\n', 'utf8') })
  await visible(page, 'text=Dòng 2 của tệp: dấu nháy mở chưa được đóng')
  assert.equal(await page.locator('h3:has-text("dòng dữ liệu")').count(), 0)
})
