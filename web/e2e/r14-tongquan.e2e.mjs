// Rà soát đợt 14 (01/01/2027), nhóm Tổng quan: phản hồi cũ về muộn, tải lại tuổi nợ, tách lỗi với số 0, đối chiếu cùng phạm vi, giữ ô đang nhập khi tải lại.
import test from 'node:test'
import assert from 'node:assert/strict'
import { call, ctx, goScreen, isoToday, newPartner, open, pastDate, postedInvoice, postedJournal } from './lib.mjs'

const num = t => BigInt((t.trim() || '0').replace(/\./g, '').replace(/^−/, '-'))
const dateBox = page => page.locator('.toolbar label:has-text("Đến ngày") input').first()
const reload = page => page.getByRole('button', { name: 'Tải lại', exact: true }).click()
const chief = () => ctx.login('ktt')
const api = async path => call('GET', path, null, await chief(), ctx.company)

test('R14 P1: bảng cân đối lỗi khi tải lại thì TK quỹ hiện "—" kèm lý do, không thành 0; hết lỗi thì về đúng số', { timeout: 120_000 }, async () => {
  await postedJournal('R14 nộp quỹ', [{ accountId: ctx.A('CASH'), side: 'D', amount: '800000' }, { accountId: ctx.A('RETAINED'), side: 'C', amount: '800000' }])
  const page = await open('ktt')
  await goScreen(page, 'home')
  const cash = page.locator('[data-section=cash]'), cell = cash.locator('tr', { hasText: 'CASH –' }).locator('td.num')
  await page.waitForFunction(() => /\d/.test(document.querySelector('[data-section=cash] tr td.num')?.textContent ?? ''))
  const before = await cell.innerText()
  assert.notEqual(before.trim(), '0')
  await page.route('**/api/reports/trial-balance**', r => r.abort('internetdisconnected'))
  await reload(page)
  await cash.getByText('Không tải được số dư tiền').waitFor()
  assert.equal((await cell.innerText()).trim(), '—', 'mất kết nối không được hiện số dư 0')
  assert.match(await page.locator('[data-section=controls]').innerText(), /Bảng cân đối số phát sinh: Không tải được/)
  await page.unroute('**/api/reports/trial-balance**')
  await reload(page)
  await cash.getByText('Không tải được số dư tiền').waitFor({ state: 'detached' })
  assert.equal(await cell.innerText(), before)
})

test('R14 P1: đổi 01/04 sang 02/04, phản hồi tuổi nợ của 01/04 về sau không thay kết quả 02/04', { timeout: 120_000 }, async () => {
  const [d1, d2] = [pastDate('04-01'), pastDate('04-02')]
  const page = await open('ktt')
  // Đánh dấu ngày vào tên tài khoản để biết phản hồi nào đang hiện; phản hồi của d1 về chậm 1,5 giây.
  await page.route('**/api/reports/aging-all**', async r => {
    const asOf = new URL(r.request().url()).searchParams.get('asOf')
    const res = await r.fetch(); const body = await res.json()
    if (asOf === d1) await new Promise(x => setTimeout(x, 1500))
    await r.fulfill({ response: res, json: body.map(x => ({ ...x, name: `${x.name} @${asOf}` })) })
  })
  await goScreen(page, 'home')
  await dateBox(page).fill(d1)
  await dateBox(page).fill(d2)
  await page.waitForFunction(d => document.querySelector('[data-section=aging]')?.textContent.includes('@' + d), d2)
  await page.waitForTimeout(2000)   // quá thời điểm phản hồi d1 về
  const text = await page.locator('[data-section=aging]').evaluate(e => e.textContent)
  assert.equal(await dateBox(page).inputValue(), d2)
  assert.ok(text.includes('@' + d2) && !text.includes('@' + d1), 'chi tiết tuổi nợ phải là của ngày đang chọn: ' + text.slice(0, 300))
})

test('R14 P1: bấm Tải lại cùng ngày thì tải lại tuổi nợ; chi tiết khớp tuổi nợ và sổ cái cùng ngày, cùng tài khoản', { timeout: 120_000 }, async () => {
  const page = await open('ktt')
  let asked = 0
  page.on('request', r => { if (new URL(r.url()).pathname.endsWith('/reports/aging-all')) asked++ })
  await goScreen(page, 'home')
  await dateBox(page).fill(isoToday())
  await page.locator('[data-section=aging]').waitFor()
  const first = asked
  // Máy khác (hoặc tab khác) ghi thêm một hóa đơn bán quá hạn.
  const kh = await newPartner('Customer')
  await postedInvoice({ kind: 'Sales', partnerId: kh.id, invoiceSeries: 'E2E', invoiceNo: `R14${kh.code}`, invoiceDate: pastDate('01-05'), postingDate: pastDate('01-05'), dueDate: pastDate('01-10'), description: 'R14 tuổi nợ',
    lines: [{ quantity: '1', unitPrice: '1234000', accountId: ctx.A('SALESREV'), vatRate: '0' }] })
  await reload(page)
  await page.waitForFunction(() => !document.body.innerText.includes('Đang tải lại'))
  assert.ok(asked > first, 'Tải lại cùng ngày phải gọi lại tuổi nợ')
  // Cùng công ty, ngày, tài khoản: tổng các nhóm trên màn = tổng tuổi nợ máy chủ = số dư sổ cái của tài khoản đó.
  const all = await api(`/reports/aging-all?asOf=${isoToday()}`)
  const tb = await api(`/reports/trial-balance?from=${isoToday().slice(0, 4)}-01-01&to=${isoToday()}&rollup=false`)
  const details = page.locator('[data-section=aging]')
  await details.locator('summary').click()
  for (const acc of all) {
    const rows = acc.report.rows
    const server = [...rows.map(r => r.noDueDate), ...rows.map(r => r.notDue), ...rows.map(r => r.dueToday), ...rows.flatMap(r => r.buckets)].reduce((s, v) => s + BigInt(v.split('.')[0]), 0n)
    const block = details.locator('div', { has: page.locator('.muted', { hasText: `${acc.code} – ` }) }).last()
    const shown = (await block.locator('td.num').allInnerTexts()).reduce((s, v) => s + num(v), 0n)
    assert.equal(shown, server, `${acc.code}: tổng trên màn bằng tổng tuổi nợ của máy chủ`)
    const line = tb.rows.find(r => r.accountCode === acc.code)
    if (line) {
      const balance = BigInt(line.closingDebit.split('.')[0]) - BigInt(line.closingCredit.split('.')[0])
      assert.equal(server, acc.nature === 'Receivable' ? balance : -balance, `${acc.code}: tuổi nợ bằng số dư sổ cái cùng ngày`)
    }
  }
  assert.match(await details.innerText(), new RegExp(`đến ngày ${isoToday().split('-').reverse().join('/')}`))
})

test('R14: tải lại không xóa tỷ giá thử đang gõ; số đang hiện vẫn theo tỷ giá đã áp dụng', { timeout: 120_000 }, async () => {
  const kh = await newPartner('Customer')
  await postedInvoice({ kind: 'Sales', partnerId: kh.id, invoiceSeries: 'E2E', invoiceNo: `R14U${kh.code}`, invoiceDate: isoToday(), postingDate: isoToday(), dueDate: isoToday(), currency: 'USD', exchangeRate: '25000', description: 'R14 USD',
    lines: [{ quantity: '1', unitPrice: '100', accountId: ctx.A('REV'), vatRate: '0' }] })
  const page = await open('ktt')
  await goScreen(page, 'home')
  await dateBox(page).fill(isoToday())
  const panel = page.locator('[data-section=cash-plan]')
  const box = panel.getByLabel('Tỷ giá thử USD')
  await box.fill('26500')
  await panel.getByText('chưa áp dụng').waitFor()
  await reload(page)
  await page.waitForFunction(() => !document.body.innerText.includes('Đang tải lại'))
  assert.equal(await box.inputValue(), '26.500', 'tải lại không xóa ô người dùng đang nhập')
  await panel.getByText('chưa áp dụng').waitFor()
  await panel.getByRole('button', { name: 'Tính lại' }).click()
  await panel.getByText('chưa áp dụng').waitFor({ state: 'detached' })
  assert.match(await panel.innerText(), /tỷ giá thử đã áp dụng/)
})
