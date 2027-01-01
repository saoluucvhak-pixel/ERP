// Phần dùng chung của các test giao diện: đăng nhập, gọi API chuẩn bị dữ liệu, mở trang, giữ ảnh / log khi test đỏ.
import { after, afterEach, before } from 'node:test'
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { chromium } from 'playwright'

export const API = process.env.E2E_API
export const WEB = process.env.E2E_WEB
export const creds = JSON.parse(readFileSync(new URL('../.dev-credentials.json', import.meta.url), 'utf8'))

export const call = async (method, path, body, token, company) => {
  const res = await fetch(API + path, { method, headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: `Bearer ${token}` } : {}), ...(company ? { 'X-Company-Id': company } : {}) }, body: body ? JSON.stringify(body) : undefined })
  const text = await res.text()
  if (!res.ok) throw new Error(`${method} ${path} → ${res.status} ${text.slice(0, 300)}`)
  return text ? JSON.parse(text) : null
}

/** Người dùng mới như thật: quản trị giao mật khẩu tạm, người dùng đổi sang `password` ở lần đăng nhập đầu. */
export async function addUser(admin, userName, fullName, password) {
  const temporary = `Tam-${password}`
  const { id } = await call('POST', '/admin/users', { userName, fullName, password: temporary }, admin)
  await call('POST', '/me/password', { currentPassword: temporary, newPassword: password }, (await call('POST', '/auth/login', { userName, password: temporary })).token)
  return id
}

export let browser, ctx
// Không ngủ cố định: mỗi bước chờ ĐÚNG phần tử / trạng thái mà bước sau cần (Playwright tự đợi tới hạn 30 giây rồi báo lỗi cụ thể).
export const visible = (page, selector, opts) => page.locator(selector, opts).first().waitFor({ state: 'visible' })
before(async () => {
  // E2E_BROWSER_CHANNEL (ví dụ 'chrome', 'msedge') hoặc E2E_BROWSER_PATH để dùng trình duyệt có sẵn (Windows không cài Chromium của Playwright).
  browser = await chromium.launch({ channel: process.env.E2E_BROWSER_CHANNEL || undefined, executablePath: process.env.E2E_BROWSER_PATH || undefined })
  const login = async user => (await call('POST', '/auth/login', { userName: user, password: creds.users[user] })).token
  const preparerToken = await login('ketoan')
  const company = (await call('GET', '/me/companies', null, preparerToken))[0].id
  const accs = await call('GET', '/accounts', null, preparerToken, company)
  const partners = await call('GET', '/partners', null, preparerToken, company)
  const items = await call('GET', '/items', null, preparerToken, company)
  ctx = { login, preparerToken, company, A: code => accs.find(a => a.code === code).id, P: code => partners.find(p => p.code === code).id, item: code => items.find(i => i.code === code).id }
})
after(async () => { await browser?.close() })

// Test đỏ thì giữ ảnh chụp + log console của mọi trang đang mở (e2e/artifacts, đã .gitignore) để chẩn đoán, không che lỗi.
export const opened = []
afterEach(async t => {
  const pages = opened.splice(0)
  if (t.passed !== false) { await Promise.all(pages.map(p => p.page.close().catch(() => {}))); return }
  const dir = new URL('./artifacts/', import.meta.url)
  mkdirSync(dir, { recursive: true })
  const stem = t.name.replace(/[^\p{L}\p{N}]+/gu, '-').slice(0, 60)
  for (const [i, p] of pages.entries()) {
    await p.page.screenshot({ path: fileURLToPath(new URL(`${stem}-${i}.png`, dir)), fullPage: true }).catch(() => {})
    writeFileSync(new URL(`${stem}-${i}.log`, dir), p.log.join('\n'))
  }
})

/**
 * Trả lời các hộp hỏi "có / không" của ứng dụng (rời màn, bỏ nội dung, đổi nguồn…) thay người dùng, như page.on('dialog') với hộp của trình duyệt.
 * Mặc định đồng ý. Gọi lại để đổi cách trả lời; asked() trả các câu đã hỏi kể từ lần gọi đó. `null` = để yên cho test tự bấm.
 */
export async function answerConfirms(page, ok = true) {
  const install = answer => {
    window.__confirms = { answer, asked: [] }
    if (window.__confirmWatch) return
    const known = /^(Rời màn hình|Bỏ nội dung đang nhập|Mở lại màn hình này|Đổi tài khoản ngân hàng|Đổi nguồn của dòng|Đổi đối tượng|Sinh lại lịch trả nợ|Rời hồ sơ|Xóa nhóm|Tất toán khế ước)/
    const seen = new WeakSet()
    window.__confirmWatch = new MutationObserver(() => {
      const box = [...document.querySelectorAll('.modal')].at(-1)
      if (!box || seen.has(box) || window.__confirms.answer === null || !known.test(box.getAttribute('aria-label') ?? '')) return
      seen.add(box); window.__confirms.asked.push(box.innerText)
      const buttons = box.querySelectorAll('footer button'); buttons[window.__confirms.answer ? buttons.length - 1 : 0].click()
    })
    window.__confirmWatch.observe(document, { childList: true, subtree: true })
  }
  await page.addInitScript(install, ok); await page.evaluate(install, ok)
  return { asked: () => page.evaluate(() => window.__confirms.asked) }
}
export async function open(user) {
  const page = await browser.newPage()
  const log = []
  page.on('console', m => log.push(`[${m.type()}] ${m.text()}`))
  page.on('pageerror', e => log.push(`[pageerror] ${e.message}`))
  opened.push({ page, log })
  await answerConfirms(page)
  await page.goto(WEB + '/')
  await page.fill('input[type=text], input:not([type])', user)
  await page.fill('input[type=password]', creds.users[user])
  await page.click('button:has-text("Đăng nhập")')
  await page.locator('button:has-text("DEV01"), .quick-add-btn').first().waitFor()
  const company = page.locator('button', { hasText: 'DEV01' })
  if (await company.count()) await company.first().click()
  await page.waitForSelector('.quick-add-btn')
  return page
}
export const selected = page => page.locator('select').evaluateAll(els => els.map(e => e.selectedOptions[0]?.textContent ?? ''))


/** Mở màn hình bằng đúng cơ chế điều hướng của ứng dụng (navStore.go), không phụ thuộc nhãn tab. */
export const goScreen = (page, screen, kind, intent) => page.evaluate(async a => { const { navStore } = await import('/src/nav.ts'); await navStore.go(a.screen, a.kind, a.intent) }, { screen, kind, intent })
/** Bấm một màn trên hàng tab như người dùng: tab trực tiếp, hoặc mục trong nút nhóm (Nghiệp vụ khác…) khi màn được gom. */
export async function openTab(page, name) {
  const label = new RegExp(`^\\s*${name.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}\\s*\\d*\\s*$`)   // tab đang có việc chờ kèm số đếm sau tên
  const direct = page.locator('.module-tabs > [role=tab]:not([aria-haspopup])').filter({ hasText: label }), item = page.locator('.tab-menu [role=menuitem]').filter({ hasText: label })
  await direct.or(item).first().waitFor({ state: 'attached' })
  if (await direct.count()) { await direct.click(); return }
  const id = await item.locator('xpath=ancestor-or-self::*[@popover]').getAttribute('id')
  await page.locator(`.module-tabs [popovertarget="${id}"]`).click(); await item.click()
}
// Ngày của test theo giờ Việt Nam như máy chủ (BusinessClock), không theo múi giờ của máy chạy test (CI chạy giờ UTC).
// Test không ghi cứng năm: ngày nào phải nằm trong năm tài chính của dữ liệu thử (năm trước và năm nay, scripts/dev-seed.mjs) thì tính từ các hàm dưới đây.
const VN_DAY = new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Ho_Chi_Minh', year: 'numeric', month: '2-digit', day: '2-digit' })
/** Hôm nay theo giờ Việt Nam, dạng yyyy-mm-dd. */
export const isoToday = () => VN_DAY.format(new Date())
/** Năm hiện tại theo giờ Việt Nam (số). */
export const thisYear = () => Number(isoToday().slice(0, 4))
/** Cộng (trừ) số ngày vào ngày yyyy-mm-dd. */
export const addDays = (iso, n) => { const d = new Date(`${iso}T00:00:00Z`); d.setUTCDate(d.getUTCDate() + n); return d.toISOString().slice(0, 10) }
/** Ngày cách hôm nay `n` ngày về trước. */
export const daysAgo = n => addDays(isoToday(), -n)
/** Ngày đầu tháng của một ngày (mặc định hôm nay). */
export const monthStart = (iso = isoToday()) => `${iso.slice(0, 8)}01`
/** Ngày `mm-dd` của một năm (mặc định năm nay), ví dụ yearDay('01-15'). */
export const yearDay = (mmdd, year = thisYear()) => `${year}-${mmdd}`
/** yyyy-mm-dd → dd/mm/yyyy như giao diện hiện. */
export const vnDate = iso => iso.split('-').reverse().join('/')
/** Gửi duyệt → duyệt → ghi sổ một chứng từ đã lập, đúng phiên bản dòng ở từng bước. */
export async function postVoucher(id) {
  const chief = await ctx.login('ktt')
  let v = await call('GET', `/vouchers/${id}`, null, ctx.preparerToken, ctx.company)
  for (const [step, token] of [['submit', ctx.preparerToken], ['approve', chief], ['post', chief]]) v = await call('POST', `/vouchers/${id}/${step}?rowVersion=${v.rowVersion}`, {}, token, ctx.company)
  return v
}
export async function postedJournal(description, lines, date = isoToday()) {
  const v = await call('POST', '/vouchers', { voucherType: 'GJ', voucherDate: date, postingDate: date, description, lines }, ctx.preparerToken, ctx.company)
  await postVoucher(v.id); return v
}
export async function postedInvoice(body) {
  const inv = await call('POST', '/invoices', body, ctx.preparerToken, ctx.company)
  await call('POST', `/invoices/${inv.id}/post?rowVersion=${inv.rowVersion}`, {}, await ctx.login('ktt'), ctx.company)
  return call('GET', `/invoices/${inv.id}`, null, ctx.preparerToken, ctx.company)
}
/** Dữ liệu riêng cho một luồng test: đối tượng mới để không lẫn với khoản của test khác. */
let serial = 0
export async function newPartner(roles, extra = {}) {
  const code = `E${roles[0]}${Date.now().toString(36).slice(-5)}${serial++}`.toUpperCase()
  const p = await call('POST', '/partners', { code, name: `Đối tượng thử ${code}`, taxCode: null, roles, ...extra }, await ctx.login('ktt'), ctx.company)
  return { id: p.id, code }
}
export const warehouse = async code => (await call('GET', '/warehouses', null, ctx.preparerToken, ctx.company)).find(w => w.code === code).id
/** Lập phiếu kho và (mặc định) ghi sổ bằng người khác. */
export async function stockDoc(body, post = true) {
  const d = await call('POST', '/stock-documents', { documentDate: isoToday(), postingDate: isoToday(), description: 'Phiếu thử', ...body }, ctx.preparerToken, ctx.company)
  if (post) await call('POST', `/stock-documents/${d.id}/post?rowVersion=${d.rowVersion}`, {}, await ctx.login('ktt'), ctx.company)
  return d
}
/** Tồn kho đầu để có hàng xuất. */
export const stockIn = async (itemId, quantity, amount) => stockDoc({ type: 'Receipt', warehouseId: await warehouse('K-AVG'), lines: [{ itemId, quantity, amount, counterAccountId: ctx.A('RETAINED') }] })
export async function confirmedOrder(body) {
  const o = await call('POST', '/orders', { orderDate: isoToday(), description: 'Đơn thử', ...body }, ctx.preparerToken, ctx.company)
  await call('POST', `/orders/${o.id}/confirm?rowVersion=1`, {}, await ctx.login('ktt'), ctx.company)
  return o
}
export const labelled = (page, text) => page.locator(`label:has-text("${text}")`).first()
export const enabledOption = (page, select, text) => page.waitForFunction(([s, t]) => [...document.querySelectorAll(s)].some(x => [...x.options].some(o => o.textContent.includes(t))), [select, text])
/** Ô chọn vật tư (ItemSelect): gõ để tìm rồi bấm dòng có chữ đó. `text` rỗng: bấm dòng trống để bỏ chọn. */
export async function chooseItem(page, box, text) {
  await box.click()
  if (!text) { await page.locator('.item-list [data-value=""]').click(); return }
  await box.fill(text)
  await page.locator('.item-list [role=option]', { hasText: text }).first().click()
}
/**
 * Ô chọn tài khoản, đối tượng (AccountSelect, PartnerSelect): gõ mã như người dùng rồi bấm đúng dòng mang khóa đó.
 * `box` là ô hoặc nhãn bọc ô. `code` chỉ cần khi mục thuộc công ty khác DEV01.
 */
const comboOf = box => box.locator('[role=combobox]').or(box.and(box.page().locator('[role=combobox]'))).first()
export async function pick(box, id, code) {
  const input = comboOf(box)
  code ??= (await Promise.all(['/accounts', '/partners'].map(p => call('GET', p, null, ctx.preparerToken, ctx.company)))).flat().find(x => x.id === id).code
  await input.click(); await input.fill(code)
  await box.page().locator(`.item-list [data-value="${id}"]`).click()
}
/** Khóa của mục đang chọn trong ô chọn có tìm. */
export const picked = box => comboOf(box).getAttribute('data-value')
export const optionValue = async (locator, text) => locator.locator('option', { hasText: text }).first().getAttribute('value')

// Bản in và tệp thật: PDF dựng bằng chính Chromium từ trang in của ứng dụng; đặt E2E_OUT=<thư mục> để giữ tệp lại xem.
const OUT = process.env.E2E_OUT
/** Thay window.print: giữ lại trang in và CSS thay vì mở hộp thoại. */
export const capture = page => page.evaluate(() => { window.sheet = null; window.print = () => { window.sheet = { css: [...document.querySelectorAll('style')].map(s => s.textContent).join('\n'), html: document.querySelector('.print-sheet').outerHTML, text: document.querySelector('.print-sheet').innerText } } })
/** PDF thật của trang vừa in: chữ, số trang và khổ từng trang (pt). */
export async function printed(page, name) {
  const sheet = await (await page.waitForFunction(() => window.sheet)).jsonValue()
  await page.evaluate(() => { window.sheet = null })
  const paper = await browser.newPage()
  await paper.setContent(`<html><head><style>${sheet.css}</style></head><body class="print-sheet-mode">${sheet.html}</body></html>`)
  const pdf = await paper.pdf({ preferCSSPageSize: true, printBackground: true })
  await paper.close()
  if (OUT) { mkdirSync(OUT, { recursive: true }); writeFileSync(`${OUT}/${name}.pdf`, pdf) }
  const raw = pdf.toString('latin1'), sizes = [...raw.matchAll(/\/MediaBox\s*\[\s*0\s+0\s+([\d.]+)\s+([\d.]+)/g)].map(m => [Math.round(m[1]), Math.round(m[2])])
  return { ...sheet, sizes, pages: sizes.length }
}
export async function saveDownload(page, button, name) {
  const wait = page.waitForEvent('download'); await button.click(); const file = await wait
  if (OUT) await file.saveAs(`${OUT}/${name}.xlsx`)
  return file
}
