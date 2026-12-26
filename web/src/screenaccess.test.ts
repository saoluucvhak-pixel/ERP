import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import test from 'node:test'
import { canCreateAt, canOpenScreen, canSeeScreen, hasNoWork } from './screenaccess.ts'
import { getPermissionState, hasPermission, setPermissions } from './perms.ts'

const having = (...p: string[]) => (x: string) => p.includes(x)

test('thủ kho và tổ bảo trì chỉ mở được màn của mình', () => {
  const kho = having('stock.document'), tri = having('asset.manage')
  assert.ok(canOpenScreen('stock', kho) && canCreateAt('stock', kho))
  assert.ok(canOpenScreen('assetcycle', tri))
  for (const s of ['assets', 'tools', 'prepaid', 'depreciation']) assert.ok(!canOpenScreen(s, tri), s)
  for (const s of ['vouchers', 'tb', 'payroll', 'reports', 'arap', 'orders', 'home', 'catalog']) assert.ok(!canOpenScreen(s, kho) && !canOpenScreen(s, tri), s)
})
test('chỉ có vai trò quản trị thì chưa có việc để làm; người xem không lập được chứng từ', () => {
  assert.ok(hasNoWork(['stock', 'vouchers', 'admin'], having('config.manage', 'audit.view')))
  assert.ok(canOpenScreen('cash', having('voucher.view')) && !canCreateAt('cash', having('voucher.view')))
})
test('mọi mã quyền trong bảng đều có thật trong danh mục quyền của máy chủ', () => {
  const server = readFileSync(new URL('../../src/Hak.Domain/Security/Security.cs', import.meta.url), 'utf8')
  const used = [...readFileSync(new URL('./screenaccess.ts', import.meta.url), 'utf8').matchAll(/'([a-z]+\.[a-z_]+)'/g)].map(m => m[1])
  assert.ok(used.length > 10)
  for (const p of used) assert.ok(server.includes(`"${p}"`), p)
})
test('chưa tải được quyền thì chưa cho thao tác; tải xong mới theo danh sách', () => {
  setPermissions('loading'); assert.equal(hasPermission('data.export'), false); assert.equal(getPermissionState(), 'loading')
  setPermissions('error'); assert.equal(hasPermission('data.export'), false)
  setPermissions(['data.export']); assert.ok(hasPermission('data.export')); assert.equal(hasPermission('voucher.post'), false)
  setPermissions([]); assert.equal(getPermissionState(), 'ready')
})
test('Quản trị chỉ hiện với quản trị hệ thống hoặc người xem nhật ký kiểm toán', () => {
  assert.ok(!canSeeScreen('admin', having('voucher.view'), false))
  assert.ok(canSeeScreen('admin', having(), true) && canSeeScreen('admin', having('audit.view'), false))
  assert.ok(!canSeeScreen('tb', having(), true), 'quản trị hệ thống không vì thế mà xem được sổ')
})
