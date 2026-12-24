// Hóa đơn mua ngoại tệ trong hàng chờ thanh toán, và cảnh báo tên danh mục gần trùng.
import test from 'node:test'
import assert from 'node:assert/strict'
import { call, ctx, goScreen, isoToday, newPartner, open, postVoucher, postedInvoice } from './lib.mjs'

const api = path => call('GET', path, null, ctx.preparerToken, ctx.company)

test('Hóa đơn mua USD: chấp nhận ở hàng chờ, sang màn Ngoại tệ đúng khoản, quay lại thấy chứng từ chờ ghi sổ rồi còn phần thuế', async () => {
  const ncc = await newPartner('Supplier')
  await postedInvoice({ kind: 'Purchase', partnerId: ncc.id, invoiceSeries: 'E2E', invoiceNo: 'USDQ', invoiceDate: isoToday(), postingDate: isoToday(), dueDate: isoToday(), currency: 'USD', exchangeRate: '25000', description: 'Mua USD',
    lines: [{ quantity: '1', unitPrice: '100', accountId: ctx.A('COGS'), vatRate: '10' }] })
  const page = await open('ketoan')
  await goScreen(page, 'procurement', 'Purchase')
  const row = page.locator('.panel', { hasText: 'Hàng chờ thanh toán theo ngày đáo hạn' }).locator('tbody tr', { hasText: ncc.code })
  await row.waitFor()
  assert.match(await row.textContent(), /2\.750\.000.*100 USD \+ thuế 250\.000/)
  await row.getByRole('button', { name: 'Chấp nhận thanh toán' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Chấp nhận' }).click()
  await row.getByRole('button', { name: 'Chi phần thuế' }).waitFor()
  const inbox = page.locator('.panel', { hasText: 'Hộp thư chu trình thanh toán' }).locator('tbody tr', { hasText: 'E2E/USDQ' })
  assert.equal(await inbox.getByRole('button', { name: 'Tạo lệnh' }).count(), 0, 'khoản nguyên tệ không lập lệnh chi VND')
  await row.getByRole('button', { name: 'Chi USD' }).click()

  const panel = page.locator('section.panel', { hasText: 'Thu / chi ngoại tệ theo hóa đơn' })
  await panel.locator('tbody tr input[type=checkbox]:checked').waitFor()
  assert.equal(await panel.getByLabel('Nguyên tệ thanh toán').inputValue(), '100')
  await panel.getByLabel('TK tiền').selectOption(ctx.A('BANKUSD'))
  await panel.locator('label:has-text("Diễn giải") input').fill('Trả USD')
  await panel.getByRole('button', { name: 'Xem trước' }).click()
  const created = page.waitForResponse(r => r.request().method() === 'POST' && r.url().endsWith('/api/fx/payments'))
  await panel.getByRole('button', { name: 'Lập chứng từ nháp' }).click()
  const v = await (await created).json()

  await goScreen(page, 'procurement', 'Purchase')
  await row.getByRole('button', { name: `Mở ${v.number}` }).waitFor()
  assert.match(await row.textContent(), /Chứng từ chi chờ ghi sổ/)
  assert.equal(await row.getByRole('button', { name: /Chi USD|Rút chấp nhận/ }).count(), 0)
  await postVoucher(v.id)
  await goScreen(page, 'home'); await goScreen(page, 'procurement', 'Purchase')
  await row.getByRole('button', { name: 'Chi phần thuế' }).click()
  await page.waitForFunction(() => [...document.querySelectorAll('input')].some(i => i.value === '250.000'))
})

test('Thêm đối tượng gần trùng tên: hỏi lại, Xem lại thì không thêm, Vẫn lưu thì thêm', async () => {
  const chief = await ctx.login('ktt'), n = Date.now().toString(36).slice(-5).toUpperCase()
  const letters = [...n].map(c => 'ABCDEFGHIJKLMNOPQRSTUVWXYZABCDEFGHIJ'[parseInt(c, 36)]).join('')
  await call('POST', '/partners', { code: `ST1${n}`, name: `Công ty TNHH Gỗ ${letters}`, taxCode: null, roles: 'Supplier' }, chief, ctx.company)
  const page = await open('ktt')
  await goScreen(page, 'catalog')
  const form = page.locator('.panel.form-row').first()
  await form.locator('label:has-text("Mã") input').first().fill(`ST2${n}`)
  await form.locator('label:has-text("Tên") input').fill(`CTY GO ${letters.toLowerCase()}`)
  const add = form.getByRole('button', { name: 'Thêm' })
  const has = async code => (await api('/partners')).some(p => p.code === code)
  await add.click()
  const box = page.getByRole('dialog', { name: 'Có thể đã có trong danh mục' })
  await box.locator(`text=ST1${n} – Công ty TNHH Gỗ ${letters} (trùng tên)`).waitFor()
  if (process.env.E2E_SHOT) await page.screenshot({ path: process.env.E2E_SHOT })
  await box.getByRole('button', { name: 'Xem lại' }).click()
  await box.waitFor({ state: 'detached' })
  assert.equal(await has(`ST2${n}`), false)
  assert.equal(await form.locator('label:has-text("Tên") input').inputValue(), `CTY GO ${letters.toLowerCase()}`, 'giữ nguyên chữ đã gõ')
  await add.click()
  await box.getByRole('button', { name: 'Vẫn lưu' }).click()
  await page.locator(`text=Đã thêm ST2${n}.`).waitFor()
  assert.ok(await has(`ST2${n}`))
})

test('Kế hoạch tiền: hóa đơn USD quy đổi theo tỷ giá hiện hành, thử tỷ giá khác rồi trả về tỷ giá trên sổ', async () => {
  const kh = await newPartner('Customer')
  await postedInvoice({ kind: 'Sales', partnerId: kh.id, invoiceSeries: 'E2E', invoiceNo: 'USDPLAN', invoiceDate: isoToday(), postingDate: isoToday(), dueDate: isoToday(), currency: 'USD', exchangeRate: '25000', description: 'Bán USD',
    lines: [{ quantity: '1', unitPrice: '1000', accountId: ctx.A('REV'), vatRate: '0' }] })
  const plan = async rates => (await api(`/cycles/finance/cash-plan?asOf=${isoToday()}&weeks=8${rates}`)).totalInflow
  const [book, tried] = [await plan(''), await plan('&rates=USD:26000')]
  assert.notEqual(book, tried)
  const vn = v => v.replace(/\B(?=(\d{3})+(?!\d))/g, '.')
  const page = await open('ketoan')
  await goScreen(page, 'home')
  const panel = page.locator('.panel', { hasText: 'Kế hoạch tiền theo ngày đáo hạn' })
  const total = panel.locator('tfoot td').nth(1)
  await page.waitForFunction(t => [...document.querySelectorAll('tfoot td')].some(x => x.textContent === t), vn(book))
  await panel.getByLabel('Tỷ giá thử USD').fill('abc')
  assert.equal(await panel.getByRole('button', { name: 'Tính lại' }).isDisabled(), true)
  await panel.getByLabel('Tỷ giá thử USD').fill('26.000')
  await panel.getByLabel('Tỷ giá thử USD').blur()
  await panel.getByRole('alert').getByRole('button').last().click()   // "26.000" có hai cách hiểu: chọn hai mươi sáu nghìn
  assert.equal(await panel.getByLabel('Tỷ giá thử USD').inputValue(), '26.000')
  await panel.getByRole('button', { name: 'Tính lại' }).click()
  await panel.getByText('người xem nhập').waitFor()
  assert.equal(await total.textContent(), vn(tried))
  await panel.getByRole('button', { name: 'Dùng tỷ giá trên sổ' }).click()
  await panel.getByText('người xem nhập').waitFor({ state: 'detached' })
  assert.equal(await total.textContent(), vn(book))
})
