// Bảng rộng phải cuộn trong khung của nó: ở mọi màn hình và khổ màn, phần thân trang không bị đẩy ngang (nút, bộ lọc không trôi khỏi tầm nhìn).
import assert from 'node:assert/strict'
import { test } from 'node:test'
import { goScreen, open } from './lib.mjs'

const SCREENS = ['vouchers', 'cash', 'advances', 'cashcount', 'moneyforms', 'equity', 'bank', 'fx', 'loans', 'procurement', 'contracts', 'orders', 'services', 'trade', 'arap', 'einvoice', 'discounts', 'paydiscount',
  'revenue', 'salesapproval', 'salesforms', 'stock', 'stockforms', 'production', 'assets', 'tools', 'prepaid', 'depreciation', 'assetcycle', 'assetforms', 'payroll', 'payrollcalc', 'payrollforms', 'vat', 'tax', 'reports', 'journal', 'mainledger', 'detailforms', 'dataentries', 'dataaccounts', 'datapartners', 'dataaging', 'datastock', 'datainvoices', 'dataassets', 'dataforms', 'ledger', 'tb', 'periods', 'setup', 'accounts', 'items', 'companybanks', 'import', 'catalog', 'groups', 'specialjournals', 'reconciliation', 'analysis', 'opening', 'admin']

const TABBED = new Set(['vat', 'tax', 'setup', 'stock', 'reports'])   // màn có các nút chuyển tab cạnh tiêu đề

/** Phần tử nào làm thân trang rộng hơn khung (bỏ qua phần đã nằm trong vùng cuộn riêng). */
const overflowing = page => page.evaluate(() => {
  const main = document.querySelector('.main') ?? document.documentElement
  const wide = Math.max(main.scrollWidth - main.clientWidth, document.documentElement.scrollWidth - document.documentElement.clientWidth)
  if (wide <= 1) return null
  const right = main.getBoundingClientRect().left + main.clientWidth
  const el = [...main.querySelectorAll('*')].filter(e => {
    if (e.getBoundingClientRect().right <= right + 1) return false
    for (let p = e.parentElement; p && p !== main; p = p.parentElement) if (/auto|scroll|hidden/.test(getComputedStyle(p).overflowX)) return false
    return true
  })[0]
  return `${wide}px ${el ? `${el.tagName}.${el.className} "${(el.textContent ?? '').slice(0, 60)}"` : ''}`
})

for (const width of [360, 760, 1024, 1366])
  test(`Khổ ${width} px: không màn nào bị đẩy ngang`, { timeout: 110000 }, async () => {
    const page = await open('ktt')
    await page.setViewportSize({ width, height: 800 })
    const found = []
    for (const screen of SCREENS) {
      await goScreen(page, screen)
      await page.waitForLoadState('networkidle')
      const tabs = screen === 'setup' ? page.locator('.side-nav button:not(:has(.muted))') : page.locator('main .toolbar:has(> h2)').first().locator('> button')
      const count = TABBED.has(screen) ? await tabs.count() : 0
      for (let i = 0; i < Math.max(1, count); i++) {
        if (count) { await tabs.nth(i).click().catch(() => {}); await page.waitForLoadState('networkidle') }
        const bad = await overflowing(page)
        if (bad) found.push(`${screen}${count ? ` › ${await tabs.nth(i).textContent()}` : ''}: ${bad}`)
      }
    }
    assert.deepEqual(found, [])
    // Tự kiểm tra phép đo: một khối rộng đặt thẳng vào thân trang phải bị phát hiện.
    await page.evaluate(() => { const d = document.createElement('div'); d.style.width = '3000px'; d.textContent = 'x'; document.querySelector('.main').append(d) })
    assert.match(await overflowing(page) ?? '', /px DIV/)
  })
