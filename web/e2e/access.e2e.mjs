// Hai cách mở ERP trên một cơ sở dữ liệu MỚI (API riêng, SQLite tạm): chọn lần đầu, mở lại, bật / tắt đăng nhập.
import assert from 'node:assert/strict'
import { spawn, spawnSync } from 'node:child_process'
import { createHmac } from 'node:crypto'
import { existsSync, mkdtempSync, rmSync } from 'node:fs'
import { networkInterfaces, tmpdir } from 'node:os'
import path from 'node:path'
import { test } from 'node:test'
import { fileURLToPath } from 'node:url'
import { WEB, browser, opened, visible } from './lib.mjs'

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..')
const port = Number(process.env.E2E_API_PORT ?? '15080') + 1
const base = `http://127.0.0.1:${port}`
const dll = path.join(process.env.E2E_ARTIFACTS_PATH ? path.join(process.env.E2E_ARTIFACTS_PATH, 'bin/Hak.Api', (process.env.E2E_CONFIG ?? 'debug').toLowerCase()) : path.join(root, 'src/Hak.Api/bin', process.env.E2E_CONFIG ?? 'Debug', 'net10.0'), 'Hak.Api.dll')

async function freshApi(t) {
  assert.ok(existsSync(dll), `Chưa build API: ${dll}`)
  const dir = mkdtempSync(path.join(tmpdir(), 'hak-access-'))
  const args = [dll, '--Hak:Environment=Development', '--Hak:LoginRateLimitPerMinute=0', `--Hak:DatabasePath=${path.join(dir, 'hak.db')}`, `--Hak:BackupPath=${path.join(dir, 'b')}`, `--Hak:DirectKeyFile=${path.join(dir, 'direct.key')}`,
    `--Hak:RemoteAccess:Folder=${dir}`, `--Hak:RemoteAccess:HttpPort=${port + 1000}`]
  let api, gone
  const start = () => { api = spawn('dotnet', [...args, '--urls', base], { stdio: 'ignore', cwd: path.dirname(dll) }); gone = new Promise(r => api.on('exit', r)) }
  start()
  t.after(async () => { api.kill(); await gone; rmSync(dir, { recursive: true, force: true }) })
  const ready = async () => { for (let i = 0; i < 200; i++) { try { if ((await fetch(base + '/api/setup/status')).ok) break } catch { /* chưa lên */ } await new Promise(r => setTimeout(r, 200)) } }
  await ready()
  const restart = async () => { await gone; start(); await ready() }   // đợi phần mềm tự tắt rồi mở lại như người dùng bấm biểu tượng
  const ticket = () => {
    const r = spawnSync('dotnet', [...args, '--direct-ticket'], { encoding: 'utf8', cwd: path.dirname(dll) })
    assert.equal(r.status, 0, r.stderr); return r.stdout.trim().split('\n').pop()
  }
  // Mỗi lần mở là một tab mới như khi bấm biểu tượng; gọi API của tab được chuyển sang máy chủ mới này.
  const openTab = async hash => {
    const page = await browser.newPage()
    const log = []; opened.push({ page, log }); page.on('pageerror', e => log.push(e.message))
    await page.route('**/api/**', async route => { try { await route.fulfill({ response: await route.fetch({ url: route.request().url().replace(WEB, base) }) }) } catch { /* tab đã đóng hoặc tải lại giữa chừng */ } })
    await page.goto(WEB + '/' + hash)
    return page
  }
  return { ticket, openTab, restart }
}
const fill = (page, label, value) => page.getByLabel(label, { exact: true }).fill(value)   // nhãn là biểu thức chính quy thì exact không áp dụng

test('Mở trực tiếp: chọn lần đầu, mở lại không hỏi, không có vé thì không vào, bật rồi tắt đăng nhập', { timeout: 240000 }, async t => {
  const { ticket, openTab } = await freshApi(t)
  // Không có vé (gõ địa chỉ): thấy hai lựa chọn, không cái nào được chọn sẵn, chọn mở trực tiếp thì được hướng dẫn mở bằng biểu tượng.
  let page = await openTab('')
  await visible(page, '[role=radiogroup]')
  assert.equal(await page.locator('[role=radio][aria-checked=true]').count(), 0)
  await page.getByRole('radio', { name: /Mở trực tiếp/ }).click()
  await visible(page, '[role=alert]:has-text("mở lại ERP bằng biểu tượng")')
  await page.close()

  page = await openTab('#direct=' + ticket())
  await page.getByRole('radio', { name: /Mở trực tiếp/ }).click()
  assert.ok(!page.url().includes('direct='), 'vé phải biến mất khỏi thanh địa chỉ')
  await fill(page, 'Tên của bạn (ghi vào nhật ký)', 'Chủ thử nghiệm')
  await page.getByRole('button', { name: 'Bắt đầu dùng' }).click()
  await visible(page, 'button:has-text("Quản trị hệ thống")')
  await page.close()

  const used = ticket()
  page = await openTab('#direct=' + used)
  await visible(page, 'button:has-text("Quản trị hệ thống")')
  await page.close()
  page = await openTab('#direct=' + used)   // vé đã dùng
  await visible(page, 'text=đúng tài khoản Windows')
  await page.close()
  page = await openTab('')
  await visible(page, 'text=đúng tài khoản Windows')
  assert.equal(await page.getByRole('radio').count(), 0, 'không hỏi lại cách mở')
  await page.close()

  page = await openTab('#direct=' + ticket())
  await page.getByRole('button', { name: /Quản trị hệ thống/ }).click()
  await page.getByRole('button', { name: 'Bật đăng nhập' }).click()
  const dialog = page.getByRole('dialog')
  await dialog.getByLabel('Tên đăng nhập', { exact: true }).fill('chu')
  await dialog.getByLabel('Mật khẩu mới', { exact: true }).fill('MatKhau#2026')
  await dialog.getByLabel('Nhập lại mật khẩu', { exact: true }).fill('MatKhau#2026')
  await dialog.getByRole('button', { name: 'Bật đăng nhập' }).click()
  // Đúng nút của màn đăng nhập: has-text không phân biệt hoa thường nên khớp luôn "Bật đăng nhập", tab bị đóng khi yêu cầu chưa tới máy chủ.
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).waitFor()
  await page.close()

  page = await openTab('#direct=' + ticket())   // đã bật đăng nhập: vé không còn tác dụng
  await fill(page, 'Tên đăng nhập', 'chu'); await fill(page, 'Mật khẩu', 'MatKhau#2026')
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
  await page.getByRole('button', { name: /Quản trị hệ thống/ }).click()
  const off = async password => {
    await page.getByRole('button', { name: 'Tắt đăng nhập' }).click()
    await page.getByRole('dialog').getByLabel('Tên đăng nhập quản trị').fill('chu')
    await page.getByRole('dialog').getByLabel('Mật khẩu', { exact: true }).fill(password)
    await page.getByRole('dialog').getByRole('button', { name: 'Tắt đăng nhập' }).click()
  }
  await off('sai-mat-khau'); await visible(page, '[role=alert]:has-text("giữ nguyên")')
  await off('MatKhau#2026'); await visible(page, 'text=đúng tài khoản Windows')
  await page.close()
  page = await openTab('#direct=' + ticket())
  await visible(page, 'button:has-text("Quản trị hệ thống")')
})

test('Một người đăng nhập toàn quyền: xác nhận khi tạo công ty, mở lại phải đăng nhập', { timeout: 240000 }, async t => {
  const { openTab } = await freshApi(t)
  let page = await openTab('')
  await page.getByRole('radio', { name: /Sử dụng tài khoản/ }).click()
  await page.getByLabel(/Tôi dùng một mình/).check()
  await fill(page, 'Họ tên', 'Chủ thử nghiệm'); await fill(page, 'Tên đăng nhập', 'chu'); await fill(page, 'Mật khẩu', 'MatKhau#2026'); await fill(page, 'Nhập lại mật khẩu', 'MatKhau#2026')
  await page.getByRole('button', { name: 'Tạo quản trị viên và đăng nhập' }).click()
  await page.getByRole('button', { name: /Quản trị hệ thống/ }).click()
  // Khai báo chế độ thử (chưa xác minh) rồi tạo công ty kèm xác nhận nhận đủ quyền.
  await page.evaluate(async () => {
    const { post } = await import('/src/api.ts')
    await post('/admin/regime-versions', { regimeCode: 'THU', regimeName: 'Chế độ thử', versionCode: '1', effectiveFrom: '2026-01-01', effectiveTo: null, sources: [{ ruleGroup: 'thử', documentNo: 'thử', issuedDate: null, article: null, url: null }] })
  })
  await page.reload()
  await page.getByRole('button', { name: /Quản trị hệ thống/ }).click()
  const form = page.locator('section', { has: page.getByRole('heading', { name: 'Công ty', exact: true }) })
  await form.getByLabel('Mã', { exact: true }).fill('THU1'); await form.getByLabel('Tên công ty').fill('Công ty thử')
  await form.getByLabel('Chế độ kế toán').selectOption({ index: 1 })
  await form.getByLabel(/Cấp cho tôi đủ quyền/).check()
  await form.getByLabel(/tự duyệt/).check()
  await form.getByRole('button', { name: 'Tạo công ty' }).click()
  await visible(page, 'text=Đã tạo công ty THU1 và cấp đủ quyền')
  await page.getByRole('button', { name: /Quyền thực tế/ }).click()
  await visible(page, 'table[aria-label="Quyền thực tế tại THU1"] td:has-text("Mở lại kỳ đã khóa")')
  await page.getByRole('button', { name: /Chọn công ty/ }).click()
  await page.getByRole('button', { name: /THU1/ }).click()
  await visible(page, '.quick-add-btn')
  await page.close()
  page = await openTab('')
  await visible(page, 'text=Đăng nhập. Dữ liệu')
})

/** Mã 6 số như ứng dụng trên điện thoại tính (RFC 6238). */
function totp(secret, ahead = 0) {
  const bits = [...secret].map(c => 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'.indexOf(c).toString(2).padStart(5, '0')).join('')
  const key = Buffer.from(bits.match(/.{8}/g).map(b => parseInt(b, 2)))
  const counter = Buffer.alloc(8); counter.writeBigUInt64BE(BigInt(Math.floor(Date.now() / 30000) + ahead))
  const mac = createHmac('sha1', key).update(counter).digest(), at = mac[19] & 15
  return String((mac.readUInt32BE(at) & 0x7fffffff) % 1000000).padStart(6, '0')
}

test('Mã xác thực lần hai: bật, đăng nhập bằng mã, bắt buộc cho người khác, quản trị gỡ mã', { timeout: 240000 }, async t => {
  const { openTab } = await freshApi(t)
  const PW = 'Mat-khau-quan-tri-1', KT = 'Mat-khau-ke-toan-1'
  const say = (path, body, token) => fetch(base + '/api' + path, { method: 'POST', headers: { 'content-type': 'application/json', ...(token && { authorization: `Bearer ${token}` }) }, body: JSON.stringify(body) })
  await say('/setup/bootstrap', { userName: 'admin', fullName: 'Quản trị', password: PW })
  const signIn = async (page, user, password) => { await fill(page, 'Tên đăng nhập', user); await fill(page, 'Mật khẩu', password); await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click() }
  const enrol = async (page, password) => {
    await fill(page, 'Nhập lại mật khẩu của bạn', password)
    await page.getByRole('button', { name: 'Tiếp tục', exact: true }).click()
    await visible(page, '.totp-qr svg')
    const secret = await page.locator('code[data-secret]').getAttribute('data-secret')
    await fill(page, 'Mã 6 số đang hiện', '000000')
    await page.getByRole('button', { name: 'Bật mã xác thực', exact: true }).click()
    await visible(page, '.msg.error:has-text("Mã chưa đúng")')
    await fill(page, 'Mã 6 số đang hiện', totp(secret))
    await page.getByRole('button', { name: 'Bật mã xác thực', exact: true }).click()
    const recovery = (await page.getByLabel('Mã dự phòng', { exact: true }).innerText()).trim().split('\n')
    assert.equal(recovery.length, 10)
    assert.ok(await page.getByRole('button', { name: 'Xong', exact: true }).isDisabled(), 'phải cất mã dự phòng trước')
    await page.getByLabel('Tôi đã cất các mã dự phòng').check()
    await page.getByRole('button', { name: 'Xong', exact: true }).click()
    return { secret, recovery }
  }

  let page = await openTab('')
  await signIn(page, 'admin', PW)
  await page.getByRole('button', { name: 'Quản trị hệ thống' }).click()
  assert.ok(await page.getByLabel('Bắt buộc với mọi người dùng').isDisabled(), 'chưa bật cho mình thì chưa bắt buộc được')
  await page.locator('[data-section=totp]').getByRole('button', { name: 'Bật mã xác thực', exact: true }).click()
  const mine = await enrol(page, PW)
  await page.getByLabel('Bắt buộc với mọi người dùng').click()
  await visible(page, '.msg.ok:has-text("phải bật mã")')
  await page.close()

  // Đăng nhập lại: hỏi mã, mã sai thì ở lại, mã dự phòng vào được.
  page = await openTab('')
  await signIn(page, 'admin', PW)
  await fill(page, /^Mã xác thực 6 số/, '000000')
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
  await visible(page, '.msg.error:has-text("Mã xác thực không đúng")')
  await fill(page, /^Mã xác thực 6 số/, mine.recovery[0])
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
  await page.getByRole('button', { name: 'Quản trị hệ thống' }).click()
  await visible(page, 'text=Còn 9 mã dự phòng')

  // Người mới: đổi mật khẩu tạm, rồi phải bật mã mới vào được.
  const users = page.locator('[data-section=users]')
  await users.getByLabel('Tên đăng nhập').fill('kt'); await users.getByLabel('Họ tên').fill('Kế toán'); await users.getByLabel('Mật khẩu ban đầu').fill('Mat-khau-tam-123')
  await users.getByRole('button', { name: 'Tạo', exact: true }).click()
  await visible(page, '.msg.ok:has-text("Đã tạo người dùng kt")')
  const clerk = await openTab('')
  await signIn(clerk, 'kt', 'Mat-khau-tam-123')
  await fill(clerk, 'Mật khẩu quản trị đã giao', 'Mat-khau-tam-123'); await fill(clerk, 'Mật khẩu mới', KT); await fill(clerk, 'Nhập lại mật khẩu mới', KT)
  await clerk.getByRole('button', { name: 'Đổi mật khẩu và vào ERP' }).click()
  await visible(clerk, 'h2:has-text("Bật mã xác thực lần hai")')
  await enrol(clerk, KT)
  await visible(clerk, 'button:has-text("Đăng xuất")')
  await clerk.getByRole('button', { name: 'Mã xác thực của tôi' }).click()   // người dùng thường tự xem, không cần vào Quản trị
  await visible(clerk, '.modal >> text=đã bật'); await visible(clerk, '.modal >> text=Còn 10 mã dự phòng')
  assert.equal(await clerk.getByLabel('Bắt buộc với mọi người dùng').count(), 0)
  await clerk.close()

  // Mất điện thoại: quản trị gỡ mã, người dùng vào bằng mật khẩu rồi phải bật lại.
  await page.reload()
  await page.getByRole('button', { name: 'Quản trị hệ thống' }).click()
  await page.getByRole('button', { name: 'Đặt lại mã xác thực' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Gỡ mã' }).click()
  await visible(page, '.msg.ok:has-text("Đã gỡ mã xác thực")')
  assert.equal((await say('/auth/login', { userName: 'kt', password: KT })).status, 200)
})

test('Truy cập từ xa: chưa đủ điều kiện thì không mở ra internet; mở cho mạng nội bộ rồi máy khác vào được', { timeout: 240000 }, async t => {
  const { openTab, restart } = await freshApi(t)
  const PW = 'Mat-khau-quan-tri-1', lan = port + 1001
  await fetch(base + '/api/setup/bootstrap', { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ userName: 'admin', fullName: 'Quản trị', password: PW }) })
  const enter = async () => {
    const page = await openTab('')
    await fill(page, 'Tên đăng nhập', 'admin'); await fill(page, 'Mật khẩu', PW)
    await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
    await page.getByRole('button', { name: 'Quản trị hệ thống' }).click()
    return { page, box: page.locator('[data-section=remote]') }
  }
  let { page, box } = await enter()
  await visible(page, '[data-section=remote] p:has-text("Chỉ máy này")')
  await visible(page, '[data-section=remote] p:has-text("Theo phiên người dùng")')
  assert.equal(await box.getByRole('note').count(), 0, 'chưa mở ra internet thì không nhắc')
  await box.getByRole('button', { name: 'Thay đổi' }).click()
  await box.getByRole('radio', { name: /^Internet/ }).click()
  await visible(page, '[data-section=remote] [role=note]:has-text("dịch vụ Windows")')
  await visible(page, '[data-section=remote] li[data-ok=false]:has-text("mã xác thực")')
  assert.ok(await box.getByRole('button', { name: 'Lưu', exact: true }).isDisabled())
  await box.getByLabel('Tên miền hoặc IP tĩnh').fill('khong-co.example.invalid'); await box.getByLabel('Cổng').fill(String(lan))
  await box.getByRole('button', { name: 'Kiểm tra' }).click()
  await visible(page, '[data-section=remote] .msg:has-text("chưa trỏ về đâu")')
  await box.getByRole('checkbox').check()
  if (process.env.E2E_OUT) { await box.locator('summary').click(); await box.screenshot({ path: path.join(process.env.E2E_OUT, 'truy-cap-tu-xa.png') }) }
  await box.getByRole('button', { name: 'Lưu', exact: true }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Lưu và tắt phần mềm' }).click()
  await visible(page, '[data-section=remote] .msg.error:has-text("Chưa bắt buộc mã xác thực")')

  await box.getByRole('radio', { name: /^Mạng nội bộ/ }).click()
  await box.getByLabel('Cổng').fill(String(lan))
  await box.getByRole('button', { name: 'Lưu', exact: true }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Lưu và tắt phần mềm' }).click()
  await visible(page, '[data-section=remote] .msg.ok:has-text("mở lại bằng biểu tượng")')
  await page.close()
  await restart()
  const ip = Object.values(networkInterfaces()).flat().find(a => a.family === 'IPv4' && !a.internal)?.address
  if (ip) assert.equal((await fetch(`http://${ip}:${lan}/api/setup/status`)).status, 200)
  ;({ page, box } = await enter())
  await visible(page, '[data-section=remote] p:has-text("Mạng nội bộ")')
  assert.equal(await box.locator('.msg.error').count(), 0)
})

test('Đang chạy như dịch vụ Windows: màn nói rõ, không nhắc cài, lưu xong báo tự khởi động lại', { timeout: 120000 }, async t => {
  const { openTab } = await freshApi(t)
  const PW = 'Mat-khau-quan-tri-1'
  await fetch(base + '/api/setup/bootstrap', { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ userName: 'admin', fullName: 'Quản trị', password: PW }) })
  const page = await openTab('')
  // Máy thử không phải Windows: chỉ đổi phần trả lời cho biết cách chạy; dịch vụ thật kiểm ở workflow installer-test.
  const now = { mode: 'Internet', address: '203.0.113.9', port: 443, certificate: 'LetsEncrypt', email: null }
  const info = { settings: now, url: 'https://203.0.113.9', listening: true, problem: null, httpPort: 80, windows: true, runMode: 'WindowsService', machine: 'MAYCHU', addresses: ['192.168.1.5'],
    certificate: { names: ['203.0.113.9'], issuer: 'Thử', until: '2027-02-01', problem: null }, certificateError: null, requesting: false, checks: [] }
  await page.route('**/api/admin/remote-access', r => r.fulfill({ json: r.request().method() === 'POST' ? { url: null, restarts: true } : info }))
  await fill(page, 'Tên đăng nhập', 'admin'); await fill(page, 'Mật khẩu', PW)
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
  await page.getByRole('button', { name: 'Quản trị hệ thống' }).click()
  const box = page.locator('[data-section=remote]')
  await visible(page, '[data-section=remote] p:has-text("Dịch vụ Windows, tự chạy khi bật máy")')
  assert.equal(await box.getByRole('note').count(), 0)
  await box.getByRole('button', { name: 'Thay đổi' }).click()
  await box.getByRole('radio', { name: /^Chỉ máy này/ }).click()
  await box.getByRole('button', { name: 'Lưu', exact: true }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Lưu và khởi động lại' }).click()
  await visible(page, '[data-section=remote] .msg.ok:has-text("đang tự khởi động lại")')
  assert.equal(await box.getByRole('button', { name: 'Tải lại trang' }).count(), 1)
})
