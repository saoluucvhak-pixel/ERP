// Hai cách mở ERP trên một cơ sở dữ liệu MỚI (API riêng, SQLite tạm): chọn lần đầu, mở lại, bật / tắt đăng nhập.
import assert from 'node:assert/strict'
import { spawn, spawnSync } from 'node:child_process'
import { existsSync, mkdtempSync, rmSync } from 'node:fs'
import { tmpdir } from 'node:os'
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
  const args = [dll, '--Hak:Environment=Development', '--Hak:LoginRateLimitPerMinute=0', `--Hak:DatabasePath=${path.join(dir, 'hak.db')}`, `--Hak:BackupPath=${path.join(dir, 'b')}`, `--Hak:DirectKeyFile=${path.join(dir, 'direct.key')}`]
  const api = spawn('dotnet', [...args, '--urls', base], { stdio: 'ignore', cwd: path.dirname(dll) })
  const gone = new Promise(r => api.on('exit', r))
  t.after(async () => { api.kill(); await gone; rmSync(dir, { recursive: true, force: true }) })
  for (let i = 0; i < 200; i++) { try { if ((await fetch(base + '/api/setup/status')).ok) break } catch { /* chưa lên */ } await new Promise(r => setTimeout(r, 200)) }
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
  return { ticket, openTab }
}
const fill = (page, label, value) => page.getByLabel(label, { exact: true }).fill(value)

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
