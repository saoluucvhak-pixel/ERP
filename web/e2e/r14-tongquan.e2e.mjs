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

test('R14 P1: bấm Tải lại cùng ngày thì tải lại tuổi nợ; chi tiết trên màn khớp tuổi nợ máy chủ, phần tăng khớp sổ cái cùng ngày', { timeout: 120_000 }, async () => {
  const today = isoToday()
  const agingTotal = acc => { const rows = acc.report.rows; return [...rows.map(r => r.noDueDate), ...rows.map(r => r.notDue), ...rows.map(r => r.dueToday), ...rows.flatMap(r => r.buckets)].reduce((s, v) => s + BigInt(v.split('.')[0]), 0n) }
  const arAging = async () => agingTotal((await api(`/reports/aging-all?asOf=${today}`)).find(a => a.code === 'AR'))
  const arLedger = async () => { const l = (await api(`/reports/trial-balance?from=${today.slice(0, 4)}-01-01&to=${today}&rollup=false`)).rows.find(r => r.accountCode === 'AR'); return l ? BigInt(l.closingDebit.split('.')[0]) - BigInt(l.closingCredit.split('.')[0]) : 0n }
  const page = await open('ktt')
  let asked = 0
  page.on('request', r => { if (new URL(r.url()).pathname.endsWith('/reports/aging-all')) asked++ })
  await goScreen(page, 'home')
  await dateBox(page).fill(today)
  const details = page.locator('[data-section=aging]')
  await details.waitFor()
  await page.waitForFunction(() => !document.body.innerText.includes('Đang tải lại'))
  const block = code => details.locator('div', { has: page.locator('.muted', { hasText: `${code} – ` }) }).last()
  const shownOf = async code => (await block(code).locator('tbody td.num').allTextContents()).reduce((s, v) => s + num(v), 0n)
  const shownNet = async code => (await block(code).locator('tr[data-kind=net] td.num').count()) ? num(await block(code).locator('tr[data-kind=net] td.num').textContent()) : shownOf(code)
  const [agingBefore, ledgerBefore] = [await arAging(), await arLedger()]
  assert.equal(await shownOf('AR'), agingBefore)
  const first = asked
  // Máy khác (hoặc tab khác) ghi thêm một hóa đơn bán quá hạn 1.234.000 và một khoản trả trước người bán chưa đối trừ.
  const ncc = await newPartner('Supplier')
  await postedJournal('R14 trả trước người bán', [{ accountId: ctx.A('AP'), side: 'D', amount: '1000000', partnerId: ncc.id }, { accountId: ctx.A('BANK'), side: 'C', amount: '1000000' }])
  const kh = await newPartner('Customer')
  await postedInvoice({ kind: 'Sales', partnerId: kh.id, invoiceSeries: 'E2E', invoiceNo: `R14${kh.code}`, invoiceDate: pastDate('01-05'), postingDate: pastDate('01-05'), dueDate: pastDate('01-10'), description: 'R14 tuổi nợ',
    lines: [{ quantity: '1', unitPrice: '1234000', accountId: ctx.A('SALESREV'), vatRate: '0' }] })
  await reload(page)
  await page.waitForFunction(() => !document.body.innerText.includes('Đang tải lại'))
  assert.ok(asked > first, 'Tải lại cùng ngày phải gọi lại tuổi nợ')
  // Cùng công ty, ngày, tài khoản: phần tăng của tuổi nợ, của chi tiết trên màn và của sổ cái đều đúng bằng hóa đơn mới.
  assert.equal(await arAging() - agingBefore, 1234000n)
  assert.equal(await arLedger() - ledgerBefore, 1234000n)
  assert.equal(await shownOf('AR') - agingBefore, 1234000n, 'chi tiết trên màn đã cập nhật sau Tải lại')
  // Mọi tài khoản: các nhóm hạn nợ trên màn = tổng nhóm của máy chủ; dòng "Sau đối trừ" (trừ trả trước chưa đối trừ) = số dư sổ cái cùng ngày.
  const ledger = (await api(`/reports/trial-balance?from=${today.slice(0, 4)}-01-01&to=${today}&rollup=false`)).rows
  const all = await api(`/reports/aging-all?asOf=${today}`)
  assert.ok(all.find(a => a.code === 'AP').report.rows.some(r => r.unappliedCredits !== '0'), 'có khoản trả trước chưa đối trừ để thử')
  assert.equal(await block('AP').locator('tr[data-kind=credits]').count(), 1, 'màn tách dòng trả trước chưa đối trừ')
  for (const acc of all) {
    assert.equal(await shownOf(acc.code), agingTotal(acc), `${acc.code}: tổng các nhóm trên màn bằng máy chủ`)
    const net = acc.report.rows.reduce((s, r) => s + BigInt(r.net.split('.')[0]), 0n)
    assert.equal(await shownNet(acc.code), net, `${acc.code}: sau đối trừ trên màn bằng máy chủ`)
    const l = ledger.find(r => r.accountCode === acc.code), balance = l ? BigInt(l.closingDebit.split('.')[0]) - BigInt(l.closingCredit.split('.')[0]) : 0n
    assert.equal(net, acc.nature === 'Receivable' ? balance : -balance, `${acc.code}: sau đối trừ khớp số dư sổ cái cùng ngày`)
  }
  assert.match(await details.evaluate(e => e.textContent), new RegExp(`đến ngày ${today.split('-').reverse().join('/')}`))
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
