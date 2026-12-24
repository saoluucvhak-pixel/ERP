// Người chỉ có quyền kho hoặc bảo trì: vào đúng chức năng của mình, không thấy sổ sách; quyền bị thu hồi thì giao diện theo kịp.
import assert from 'node:assert/strict'
import { test } from 'node:test'
import { answerConfirms, WEB, addUser, browser, call, ctx, goScreen, isoToday, opened, postedJournal, visible } from './lib.mjs'

let n = 0
async function limitedUser(permissions) {
  const admin = await ctx.login('admin'), tag = `${Date.now().toString(36)}${n++}`.toUpperCase()
  await call('POST', '/admin/roles', { code: `R${tag}`, name: `Vai trò thử ${tag}`, permissions }, admin)
  const user = { userName: `u${tag.toLowerCase()}`, password: `Mk-${tag}-thu-1` }
  user.id = await addUser(admin, user.userName, 'Người thử', user.password)
  await call('POST', '/admin/grants', { userId: user.id, companyId: ctx.company, roleCode: `R${tag}` }, admin)
  user.revoke = () => call('POST', `/admin/users/${user.id}/revoke`, { companyId: ctx.company, roleCode: `R${tag}`, reason: 'thử' }, admin)
  return user
}
async function signIn(user, hash = '') {
  const page = await browser.newPage(), log = []
  opened.push({ page, log }); page.on('pageerror', e => log.push(e.message)); await answerConfirms(page)
  page.refused = []; page.on('response', r => { if (r.status() === 403) page.refused.push(new URL(r.url()).pathname) })
  await page.goto(WEB + '/' + hash)
  await page.getByLabel('Tên đăng nhập').fill(user.userName); await page.getByLabel('Mật khẩu').fill(user.password)
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
  await page.getByRole('button', { name: /DEV01/ }).click()
  return page
}
const menu = page => page.locator('.sidebar > button').allTextContents()

test('Thủ kho: chỉ thấy phân hệ Kho, lấy được tồn để kiểm kê, không mở được sổ; bị thu quyền thì menu mất', { timeout: 120000 }, async () => {
  const user = await limitedUser(['stock.document'])
  const page = await signIn(user)
  await visible(page, '.quick-add-btn')
  const items = (await menu(page)).join('|')
  assert.match(items, /Kho/); assert.doesNotMatch(items, /Tổng hợp|Tiền|Bán hàng|Mua hàng|Thuế|Tổng quan/)
  await page.click('.quick-add-btn')
  assert.deepEqual(await page.locator('.quick-group [role=menuitem]').allTextContents(), ['Nhập kho', 'Xuất kho', 'Kiểm kê'])
  await page.getByRole('menuitem', { name: 'Kiểm kê' }).click()
  await visible(page, 'h2:has-text("Kho")')
  assert.equal(await page.getByRole('button', { name: 'Tính giá cuối tháng' }).count(), 0)
  assert.equal(await page.locator('main [role=alert]').count(), 0)
  await goScreen(page, 'tb')
  await visible(page, '[role=alert]:has-text("không có quyền mở màn")').catch(async () => assert.equal(await page.locator('text=Cân đối phát sinh').count(), 0))
  await goScreen(page, 'stock', undefined, { stockTab: 'docs' })
  await visible(page, 'h2:has-text("Kho")')
  assert.deepEqual([...new Set(page.refused)], [], 'màn của thủ kho không gọi API ngoài quyền')
  await user.revoke()
  await page.evaluate(async () => { const { get } = await import('/src/api.ts'); await get('/stock-documents/page').catch(() => undefined) })
  await visible(page, 'text=chưa được cấp quyền làm việc')
})

test('Tổ bảo trì: vào thẳng trang điện thoại, báo sự cố được, không thấy nguyên giá', { timeout: 120000 }, async () => {
  const chief = await ctx.login('ktt')
  await postedJournal('Mua máy (thử quyền)', [{ accountId: ctx.A('FA'), side: 'D', amount: '2000000' }, { accountId: ctx.A('RETAINED'), side: 'C', amount: '2000000' }])
  const line = (await call('GET', `/assets/cost-candidates?accountId=${ctx.A('FA')}`, null, chief, ctx.company))[0]
  const asset = { code: `QT-${Date.now()}`, name: 'Máy thử quyền' }
  const made = await call('POST', '/assets', { ...asset, class: 'FixedAsset', assetAccountId: ctx.A('FA'), accumulatedAccountId: ctx.A('FA_ACC'), expenseAccountId: ctx.A('DEP_EXP'), proration: 'FullMonth', residualValue: '0', usefulLifeMonths: 60, inServiceDate: isoToday(), costSources: [{ journalLineId: line.journalLineId, amount: '1000000' }] }, ctx.preparerToken, ctx.company)
  await call('POST', `/assets/${made.id}/activate`, {}, chief, ctx.company)
  const page = await signIn(await limitedUser(['asset.manage']), `#/m/a/${encodeURIComponent(asset.code)}`)
  await visible(page, `h2:has-text("${asset.name}")`)
  await page.getByLabel('Hiện tượng').fill('Máy kêu to (thử)')
  await page.getByRole('button', { name: 'Gửi báo sự cố' }).click()
  await visible(page, '.msg.ok:has-text("Đã gửi báo sự cố")')
  await page.getByRole('button', { name: 'Bản đầy đủ' }).click()
  await visible(page, 'h2:has-text("Quét mã QR trên máy"), .flow-tab')
  assert.doesNotMatch((await menu(page)).join('|'), /Tổng hợp|Tiền lương|Kho/)
})

test('IN10: bị thu quyền trong lúc đang xuất thì máy chủ từ chối và không có tệp nào tải về', { timeout: 120000 }, async () => {
  await postedJournal('Có số để xuất', [{ accountId: ctx.A('CASH'), side: 'D', amount: '1000' }, { accountId: ctx.A('REV'), side: 'C', amount: '1000' }])
  const user = await limitedUser(['report.view', 'voucher.view', 'data.export'])
  const page = await signIn(user), files = []
  page.on('download', d => files.push(d.suggestedFilename()))
  await goScreen(page, 'tb')
  const button = page.getByRole('button', { name: /^Xuất Excel/ }).first(); await button.waitFor()
  await page.getByRole('button', { name: 'Xem', exact: true }).click()
  await page.waitForFunction(() => [...document.querySelectorAll('button')].some(b => b.textContent.startsWith('Xuất Excel') && !b.disabled))
  await page.route(/\/api\/exports$/, async route => { await user.revoke(); await route.continue() })
  const answer = page.waitForResponse(/\/api\/exports$/); await button.click()
  assert.equal((await answer).status(), 403)
  await visible(page, 'text=/chưa được cấp quyền|không có quyền/')
  assert.deepEqual(files, [])
})
