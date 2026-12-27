// Đợt 27/12/2026: xem và chuyển nơi lưu dữ liệu ở Quản trị. Có E2E_PG (máy chủ PostgreSQL thử) thì chuyển thật.
import assert from 'node:assert/strict'
import { spawn } from 'node:child_process'
import { mkdtempSync, rmSync } from 'node:fs'
import { tmpdir } from 'node:os'
import path from 'node:path'
import { test } from 'node:test'
import { fileURLToPath } from 'node:url'
import { WEB, browser, creds, opened, visible } from './lib.mjs'

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..')
const base = `http://127.0.0.1:${Number(process.env.E2E_API_PORT ?? '15080') + 1}`
const dll = path.join(process.env.E2E_ARTIFACTS_PATH ? path.join(process.env.E2E_ARTIFACTS_PATH, 'bin/Hak.Api', (process.env.E2E_CONFIG ?? 'debug').toLowerCase()) : path.join(root, 'src/Hak.Api/bin', process.env.E2E_CONFIG ?? 'Debug', 'net10.0'), 'Hak.Api.dll')
const start = async dir => {
  const api = spawn('dotnet', [dll, '--Hak:Environment=Development', '--Hak:LoginRateLimitPerMinute=0', `--Hak:DataRoot=${dir}`, '--urls', base], { stdio: 'ignore', cwd: path.dirname(dll) })
  const gone = new Promise(r => api.on('exit', r))
  for (let i = 0; i < 200; i++) { try { if ((await fetch(base + '/api/setup/status')).ok) break } catch { /* chưa lên */ } await new Promise(r => setTimeout(r, 200)) }
  return { api, gone }
}
const field = (page, label) => page.locator('[data-section=database]').getByLabel(label)

test('Nơi lưu khai bằng cấu hình máy chủ: màn chỉ hiện, không cho đổi', { timeout: 60_000 }, async () => {
  const page = await browser.newPage(); opened.push({ page, log: [] })
  await page.goto(WEB); await page.getByLabel('Tên đăng nhập').fill('admin'); await page.getByLabel('Mật khẩu', { exact: true }).fill(creds.users.admin); await page.keyboard.press('Enter')
  await page.getByRole('button', { name: /Quản trị hệ thống/ }).click()
  await visible(page, '[data-section=database] >> text=khai bằng cấu hình của máy chủ')
  assert.equal(await page.getByRole('button', { name: /Chuyển sang PostgreSQL/ }).count(), 0)
})

test('Quản trị tự chọn PostgreSQL: phải thử kết nối trước; chuyển xong mở lại là dữ liệu mới', { timeout: 240_000 }, async t => {
  const dir = mkdtempSync(path.join(tmpdir(), 'hak-csdl-'))
  let run = await start(dir)
  t.after(async () => { run.api.kill(); await run.gone; rmSync(dir, { recursive: true, force: true }) })
  await fetch(base + '/api/setup/bootstrap', { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ userName: 'chu', fullName: 'Chủ', password: 'MatKhau#2026' }) })
  const tab = async () => {
    const page = await browser.newPage(); const log = []; opened.push({ page, log }); page.on('pageerror', e => log.push(e.message))
    await page.route('**/api/**', async route => { try { await route.fulfill({ response: await route.fetch({ url: route.request().url().replace(WEB, base), timeout: 0 }) }) } catch { /* tab đã đóng */ } })
    await page.goto(WEB); return page
  }
  const enter = async () => {
    const page = await tab()
    await page.getByLabel('Tên đăng nhập').fill('chu'); await page.getByLabel('Mật khẩu', { exact: true }).fill('MatKhau#2026'); await page.keyboard.press('Enter')
    await page.getByRole('button', { name: /Quản trị hệ thống/ }).click()
    await visible(page, '[data-section=database] >> text=Đang dùng:')
    return page
  }
  let page = await enter()
  const move = page.getByRole('button', { name: 'Chuyển sang PostgreSQL' })
  assert.ok(await move.isDisabled())
  await field(page, 'Máy chủ PostgreSQL').fill('127.0.0.1'); await field(page, 'Cổng').fill('1'); await field(page, 'Tài khoản PostgreSQL').fill('thu')
  await page.getByRole('button', { name: 'Thử kết nối' }).click()
  await visible(page, '[data-section=database] >> text=Không kết nối được PostgreSQL ở 127.0.0.1:1'); assert.ok(await move.isDisabled())
  if (process.env.E2E_OUT) await page.locator('[data-section=database]').screenshot({ path: `${process.env.E2E_OUT}/csdl.png` })
  if (!process.env.E2E_PG) return

  const [host, port, user, password] = process.env.E2E_PG.split('|'), database = `hak_test_e2e_${Date.now()}`
  await field(page, 'Máy chủ PostgreSQL').fill(host); await field(page, 'Cổng').fill(port); await field(page, 'Cơ sở dữ liệu').fill(database)
  await field(page, 'Tài khoản PostgreSQL').fill(user); await field(page, 'Mật khẩu PostgreSQL').fill(password)
  await page.getByRole('button', { name: 'Thử kết nối' }).click(); await visible(page, 'text=phần mềm sẽ tự tạo')
  await move.click(); await page.getByRole('dialog').getByRole('button', { name: 'Chuyển dữ liệu', exact: true }).click()
  await visible(page, 'text=mở lại bằng biểu tượng')
  if (process.env.E2E_OUT) await page.locator('[data-section=database]').screenshot({ path: `${process.env.E2E_OUT}/csdl-xong.png` })
  await run.gone; await page.close()   // phần mềm tự tắt
  run = await start(dir)
  page = await enter(); await visible(page, `[data-section=database] >> text=${database}`)
  assert.equal(await page.getByRole('button', { name: 'Chuyển về SQLite trên máy này' }).count(), 1)
  if (process.env.E2E_OUT) await page.locator('[data-section=database]').screenshot({ path: `${process.env.E2E_OUT}/csdl-pg.png` })

  // Đổi thông tin kết nối: sai mật khẩu thì không lưu; đúng thì lưu, tự tắt, mở lại vẫn là dữ liệu đó.
  await page.getByRole('button', { name: 'Đổi mật khẩu, thông tin kết nối' }).click()
  const connection = page.locator('[data-section=database-connection]'), save = connection.getByRole('button', { name: 'Lưu kết nối' }), tryIt = connection.getByRole('button', { name: 'Thử kết nối' })
  assert.equal(await connection.getByLabel('Cơ sở dữ liệu').inputValue(), database); assert.equal(await connection.getByLabel('Mật khẩu PostgreSQL').inputValue(), '')
  assert.ok(await tryIt.isDisabled() && await save.isDisabled())
  await connection.getByLabel('Mật khẩu PostgreSQL').fill('sai-mat-khau'); await tryIt.click()
  await visible(page, '[data-section=database-connection] >> text=sai tài khoản hoặc mật khẩu'); assert.ok(await save.isDisabled())
  await connection.getByLabel('Mật khẩu PostgreSQL').fill(password); await connection.getByLabel('Máy chủ PostgreSQL').fill(host === 'localhost' ? '127.0.0.1' : 'localhost'); await tryIt.click()
  await visible(page, 'text=đúng dữ liệu đang dùng')
  if (process.env.E2E_OUT) await page.locator('[data-section=database]').screenshot({ path: `${process.env.E2E_OUT}/doi-ket-noi.png` })
  await save.click(); await page.getByRole('dialog').getByRole('button', { name: 'Lưu và khởi động lại' }).click()
  await visible(page, '[data-section=database] >> text=Đã lưu kết nối tới'); await run.gone; await page.close()
  run = await start(dir)
  page = await enter(); await visible(page, `[data-section=database] >> text=${database}`)
  await page.close(); run.api.kill(); await run.gone

  // Máy thứ hai vừa cài: nối vào cùng dữ liệu bằng khóa của máy một, mở lại thì đăng nhập được ngay.
  const other = mkdtempSync(path.join(tmpdir(), 'hak-csdl2-')); t.after(() => rmSync(other, { recursive: true, force: true }))
  run = await start(other)
  page = await tab()
  await page.getByRole('radio', { name: /Nối tới dữ liệu chung/ }).click()
  for (const [label, value] of [['Máy chủ PostgreSQL', host], ['Cổng', port], ['Cơ sở dữ liệu', database], ['Tài khoản PostgreSQL', user], ['Mật khẩu PostgreSQL', password]]) await page.getByLabel(label).fill(value)
  await page.getByLabel('Tệp khóa secret.key').setInputFiles(path.join(dir, 'Development', 'secret.key'))
  if (process.env.E2E_OUT) await page.screenshot({ path: `${process.env.E2E_OUT}/noi.png`, fullPage: true })
  await page.getByRole('button', { name: 'Nối tới dữ liệu chung', exact: true }).last().click()
  await visible(page, 'text=Đã nối tới'); await run.gone; await page.close()
  run = await start(other)
  page = await enter(); await visible(page, `[data-section=database] >> text=${database}`)
})
