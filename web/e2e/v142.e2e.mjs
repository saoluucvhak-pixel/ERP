// Đợt 26/12/2026: ô số lượng tách hàng nghìn khi rời ô, sửa tiếp được mà con trỏ không nhảy, số gửi đi không đổi.
import test from 'node:test'
import assert from 'node:assert/strict'
import { goScreen, open } from './lib.mjs'

test('Lệnh sản xuất: số lượng kế hoạch tách hàng nghìn, sửa tiếp không bị hỏi lại', async () => {
  const page = await open('ketoan')
  await goScreen(page, 'production')
  const tab = page.getByRole('button', { name: 'Lệnh sản xuất', exact: true })
  if (await tab.count()) await tab.first().click()
  const qty = page.getByLabel('Số lượng kế hoạch').first()
  await qty.click(); await page.keyboard.press('Control+a'); await page.keyboard.type('1000000000')
  assert.equal(await qty.inputValue(), '1000000000', 'đang gõ thì giữ nguyên')
  await qty.blur()
  assert.equal(await qty.inputValue(), '1.000.000.000')
  if (process.env.E2E_OUT) await page.screenshot({ path: `${process.env.E2E_OUT}/so-luong.png` })
  // Chèn số 5 ngay sau số 1 đầu tiên: con trỏ phải ở lại chỗ đang sửa.
  await qty.focus(); await page.keyboard.press('Home'); await page.keyboard.press('ArrowRight'); await page.keyboard.type('56')
  assert.equal(await qty.inputValue(), '156000000000')
  await page.keyboard.press('Control+a'); await page.keyboard.type('1500'); await qty.blur()
  assert.equal(await qty.inputValue(), '1.500')
  await qty.focus(); await page.keyboard.press('End'); await page.keyboard.press('Backspace'); await page.keyboard.type('5'); await qty.blur()
  assert.equal(await qty.inputValue(), '1.505')
  assert.equal(await page.locator('.ambiguous').count(), 0, 'số phần mềm tự tách nhóm thì không hỏi lại')
  await page.keyboard.press('Control+a'); await qty.fill('2.500'); await qty.blur()
  await page.locator('.ambiguous').waitFor()   // tự gõ cả cụm "2.500" thì vẫn phải chọn cách hiểu
  await page.locator('.ambiguous button').last().click()
  assert.equal(await qty.inputValue(), '2.500')
})
