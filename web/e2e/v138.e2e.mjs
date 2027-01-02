// Đợt 25/12/2026: dán số đếm kiểm kê, nhắc hóa đơn và phiếu kho nghi trùng, chi phí chung dưới công suất, hộp thoại nạp khi bấm.
import test from 'node:test'
import assert from 'node:assert/strict'
import { mkdirSync } from 'node:fs'
import path from 'node:path'
import { call, ctx, goScreen, isoToday, newPartner, open, postedJournal, stockDoc, visible, warehouse, pick } from './lib.mjs'

const shot = async (target, name) => { if (process.env.E2E_OUT) { mkdirSync(process.env.E2E_OUT, { recursive: true }); await target.screenshot({ path: path.join(process.env.E2E_OUT, `${name}.png`) }) } }
const as = (method, url, body, token = ctx.preparerToken) => call(method, url, body, token, ctx.company)
const tag = prefix => `${prefix}${Date.now().toString(36).slice(-6)}`.toUpperCase()
const newItem = async (code, unit = 'cái') => (await as('POST', '/items', { code, name: `Vật tư ${code}`, unit, inventoryAccountCode: 'INV' }, await ctx.login('ktt'))).id

test('Kiểm kê: dán số đếm từ Excel vào đúng dòng, dòng lặp và mã lạ bị báo, hoàn tác được', async () => {
  const wh = await warehouse('K-AVG'), a = tag('KA'), b = tag('KB')
  for (const code of [a, b]) await stockDoc({ type: 'Receipt', warehouseId: wh, lines: [{ itemId: await newItem(code), quantity: '10', amount: '1000000', counterAccountId: ctx.A('RETAINED') }] })
  const page = await open('ketoan')
  await page.click('.quick-add-btn'); await page.click('.quick-add-pop >> text="Kiểm kê"'); await visible(page, 'button.primary:has-text("Kiểm kê")')
  await page.locator('label:has-text("Kho") select').first().selectOption(wh)
  await page.click('button:has-text("Lấy tồn sổ sách")')
  await page.getByLabel(`Thực tế ${a}`).fill('9')
  const paste = async text => { await page.getByRole('button', { name: 'Dán từ Excel' }).click(); await page.getByLabel('Bảng dán từ Excel').fill(text) }
  await paste(`${a}\t12\t200000\n${a}\t7`)
  await visible(page, 'text=lặp lại dòng 1')
  assert.ok(await page.getByRole('button', { name: 'Thêm 2 dòng' }).isDisabled())
  await page.getByLabel('Bảng dán từ Excel').fill(`${a}\t12\t200000\nKHONGCO\t7`)
  await visible(page, 'text=1 dòng có ô sai (dòng 2)')
  await page.getByLabel('Bảng dán từ Excel').fill(`${a}\t12\t200000\n${b}\t7`)
  await page.getByRole('button', { name: 'Thêm 2 dòng' }).click()
  assert.deepEqual([await page.getByLabel(`Thực tế ${a}`).inputValue(), await page.getByLabel(`Thực tế ${b}`).inputValue()], ['12', '7'])
  assert.equal((await page.getByLabel(`Giá trị ${a}`).inputValue()).replace(/\D/g, ''), '200000')
  await shot(page, 'dan-kiem-ke')
  await page.getByRole('button', { name: 'Hoàn tác dán 2 dòng' }).click()
  assert.equal(await page.getByLabel(`Thực tế ${a}`).inputValue(), '9', 'hoàn tác trả lại số gõ tay trước đó')
})

test('Phiếu kho và hóa đơn giống chứng từ đã có: hỏi lại, bấm Xem lại thì không lưu, bấm Vẫn lưu thì lưu được', async () => {
  const wh = await warehouse('K-AVG'), code = tag('KT'), itemId = await newItem(code), ncc = await newPartner('Supplier')
  await stockDoc({ type: 'Receipt', warehouseId: wh, partnerId: ncc.id, lines: [{ itemId, quantity: '10', amount: '1000000', counterAccountId: ctx.A('GRNI') }] }, false)
  const count = async () => (await as('GET', '/stock-documents/page?status=Draft&take=500')).items.filter(d => d.lines.some(l => l.itemId === itemId)).length
  const page = await open('ketoan')
  await page.click('.quick-add-btn'); await page.click('.quick-add-pop >> text="Nhập kho"'); await visible(page, 'button:has-text("Lưu nháp")')
  const form = page.locator('div.panel', { has: page.getByRole('button', { name: 'Lưu nháp' }) }).first()
  await form.locator('label:has-text("Kho") select').first().selectOption(wh)
  await pick(form.locator('label:has-text("Đối tượng")').first(), ncc.id)
  await form.locator('label:has-text("Diễn giải") input').first().fill('E2E nghi trùng')
  await page.getByRole('button', { name: 'Dán từ Excel' }).click()
  await page.getByLabel('Bảng dán từ Excel').fill(`${code}\t10\t1000000\tGRNI`)
  await page.getByRole('button', { name: 'Thêm 1 dòng' }).click()
  const save = form.getByRole('button', { name: 'Lưu nháp' })
  await save.click(); await visible(page, '.modal:has-text("Có thể đã nhập chứng từ này")')
  await shot(page, 'phieu-kho-nghi-trung')
  await page.getByRole('button', { name: 'Xem lại' }).click()
  assert.equal(await count(), 1)
  await save.click(); await page.getByRole('button', { name: 'Vẫn lưu' }).click()
  await visible(page, 'text=Đã lập')
  assert.equal(await count(), 2)

  // Hóa đơn: máy chủ so theo đối tượng, tổng thanh toán và ngày; đối tượng khác thì không nhắc.
  const kh = await newPartner('Customer'), other = await newPartner('Customer')
  const body = (partnerId, invoiceNo) => ({ kind: 'Sales', partnerId, invoiceSeries: 'E2E', invoiceNo, invoiceDate: isoToday(), postingDate: isoToday(), dueDate: null, currency: null, exchangeRate: null, description: 'Bán', lines: [{ quantity: '1', unitPrice: '5000000', accountId: ctx.A('SALESREV'), vatRate: null }] })
  const first = await as('POST', '/invoices', body(kh.id, tag('N')))
  assert.deepEqual((await as('POST', '/invoices/suspects', body(kh.id, tag('M')))).map(h => h.id), [first.id])
  assert.equal((await as('POST', '/invoices/suspects', body(other.id, tag('M')))).length, 0)
  await goScreen(page, 'trade', 'Sales')
  await page.locator('tr', { hasText: first.number }).getByRole('button', { name: 'Nhân bản' }).click()
  await page.waitForFunction(id => [...document.querySelectorAll('[role=combobox][aria-label="Đối tượng"]')].some(x => x.dataset.value === id), kh.id)     // bản nhân bản đã điền xong
  await page.locator('label:has-text("Số HĐ") input').first().fill(tag('S'))
  const invoices = async () => (await as('GET', '/invoices?kind=Sales')).filter(i => i.partnerId === kh.id).length
  await page.getByRole('button', { name: 'Lưu hóa đơn nháp' }).click()
  await visible(page, '.modal:has-text("Có thể đã nhập chứng từ này")')
  await page.getByRole('button', { name: 'Xem lại' }).click()
  assert.equal(await invoices(), 1)
  await page.getByRole('button', { name: 'Lưu hóa đơn nháp' }).click(); await page.getByRole('button', { name: 'Vẫn lưu' }).click()
  await page.locator('text=(Nháp): tiền hàng').first().waitFor()
  assert.equal(await invoices(), 2)
})

test('Giá thành dưới công suất: xem trước hiện phần tách, ghi sổ đưa đúng phần đó vào giá vốn', async () => {
  const chief = await ctx.login('ktt'), wip = tag('WIP'), code = tag('TP'), object = tag('DT')
  const account = await as('POST', '/accounts', { code: wip, name: 'Dở dang (thử)', parentCode: null, isPostable: true, requiresPartner: false, balanceDisplay: 'Net', openItemNature: 'None', cashKind: 'None' }, chief)
  const itemId = await newItem(code, 'MT')
  await as('POST', '/production/cost-objects', { code: object, name: 'Đối tượng thử', itemId, wipAccountId: account.id, plannedUnitCost: '100000' }, chief)
  await postedJournal('Chi phí chung (thử)', [{ accountId: account.id, side: 'D', amount: '2000000' }, { accountId: ctx.A('RETAINED'), side: 'C', amount: '2000000' }])
  await stockDoc({ type: 'Receipt', warehouseId: await warehouse('K-AVG'), lines: [{ itemId, quantity: '10', amount: '1000000', counterAccountId: account.id }] })
  const page = await open('ktt')
  await goScreen(page, 'production')
  await page.getByRole('button', { name: 'Giá thành cuối kỳ' }).click()
  const panel = page.locator('section.panel', { has: page.locator('h3', { hasText: 'Tính giá thành cuối kỳ' }) })
  const objects = panel.locator('label:has-text("Đối tượng") select')
  await objects.selectOption(await objects.locator('option', { hasText: object }).getAttribute('value'))
  const month = isoToday().slice(0, 7).split('-').reverse().join('/')
  const periods = panel.locator('label:has-text("Kỳ") select').first()
  await periods.selectOption(await periods.locator('option', { hasText: month }).getAttribute('value'))
  const preview = panel.getByRole('button', { name: 'Xem trước' }), post = panel.getByRole('button', { name: 'Tính giá thành', exact: true })
  // A → B → A trong khi API còn đang chạy. Không được công nhận bản cũ dù khóa lại trùng.
  let resume
  const wait = new Promise(resolve => { resume = resolve })
  const pending = page.waitForRequest('**/production/cost-runs/preview')
  await page.route('**/production/cost-runs/preview', async route => {
    await wait
    await route.continue()
  }, { times: 1 })
  const capacity = panel.locator('label:has-text("Công suất thực tế") input')
  await preview.click()
  await pending
  await capacity.fill('80')
  await capacity.fill('100')
  resume()
  await page.waitForFunction(() => [...document.querySelectorAll('button')].some(b => b.textContent === 'Xem trước' && !b.disabled && b.closest('section')?.textContent.includes('Tính giá thành cuối kỳ')))
  assert.ok(await post.isDisabled())
  assert.equal(await panel.getByRole('button', { name: 'Xuất Excel' }).count(), 0)
  await preview.click(); await panel.locator('text=Tổng giá thành thực tế').waitFor()
  assert.equal(await panel.locator('text=không phân bổ (công suất').count(), 0, 'mặc định 100% thì không tách')
  await panel.locator('label:has-text("Công suất thực tế") input').fill('80')
  assert.ok(await post.isDisabled(), 'đổi công suất thì phải xem trước lại')
  await panel.locator('label:has-text("Chi phí chung cố định trong kỳ") input').fill('1.000.000')
  await preview.click()
  assert.match(await panel.locator('tr', { hasText: 'không phân bổ (công suất 80%' }).first().textContent(), /200\.000/)
  assert.match(await panel.locator('tr', { hasText: 'Tổng giá thành thực tế' }).textContent(), /1\.800\.000/)
  assert.match(await panel.locator('tr', { hasText: 'Số dư sau khi tách' }).textContent(), /800\.000/)
  await shot(panel, 'duoi-cong-suat')
  await post.click(); await visible(page, 'text=Đã tính giá thành và ghi sổ')
  assert.match(await page.locator('section.panel', { hasText: 'Các lần tính giá thành' }).locator('tr', { hasText: object }).textContent(), /200\.000 \(80%\)/)
})

test('Hộp thoại giao diện và phần xuất Excel chỉ tải khi bấm', async () => {
  const page = await open('ketoan'), loaded = []
  page.on('request', r => loaded.push(new URL(r.url()).pathname))
  await page.getByRole('button', { name: /[Gg]iao diện/ }).first().click()
  await visible(page, '.modal')
  assert.ok(loaded.some(p => p.includes('Appearance')), 'tải hộp giao diện lúc bấm')
  assert.ok(!loaded.some(p => /xlsx/.test(p)))
})
