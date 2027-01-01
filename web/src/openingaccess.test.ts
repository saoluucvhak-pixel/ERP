import assert from 'node:assert/strict'
import test from 'node:test'
import { readFileSync } from 'node:fs'
import { ACTION_NEEDS, IMPORT_NEEDS, missingFor, missingText, roleSetupNote } from './openingaccess.ts'
import { canCreateAt, canSeeScreen } from './screenaccess.ts'

// 11 vai trò mặc định đọc từ SessionContext.cs (như matrix.mjs của bộ thử) và 8 quyền đơn của ERP-23-phan-quyen.csv.
const server = readFileSync(new URL('../../src/Hak.Domain/Security/Security.cs', import.meta.url), 'utf8')
const codes = Object.fromEntries([...server.matchAll(/public const string (\w+) = "([^"]+)"/g)].map(x => [x[1], x[2]]))
const defs = readFileSync(new URL('../../src/Hak.Application/Security/SessionContext.cs', import.meta.url), 'utf8')
const ROLES: Record<string, string[]> = {}
for (const [, k, items] of defs.matchAll(/\["([A-Z_]+)"\] = \("[^"]+", \[([^\]]+)\]\)/g))
  ROLES[k] = [...(items.includes('Viewer') ? ['voucher.view', 'report.view'] : []), ...[...items.matchAll(/Permissions\.(\w+)/g)].map(x => codes[x[1]])]
for (const p of ['voucher.view', 'report.view', 'config.manage', 'catalog.manage', 'voucher.create', 'stock.document', 'asset.manage', 'data.import']) ROLES[p] = [p]
const can = (list: string[]) => (p: string) => list.includes(p)

test('ERP-23: đọc đủ 11 vai trò mặc định của máy chủ', () => assert.equal(Object.keys(ROLES).length, 19))

test('ERP-23: thẻ nhập mở đúng theo quyền dịch vụ; quyền data.import đơn lẻ không đủ; không cấp ghi sổ vì được nhập', () => {
  const tiles = (r: string) => Object.keys(IMPORT_NEEDS).filter(k => missingFor(IMPORT_NEEDS[k], can(ROLES[r])).length === 0)
  assert.deepEqual(tiles('voucher.create'), ['opening'])
  assert.deepEqual(tiles('stock.document'), ['stock'])
  assert.deepEqual(tiles('asset.manage'), ['assets'])
  assert.deepEqual(tiles('data.import'), [])
  assert.deepEqual(tiles('CASHIER'), ['opening'])
  assert.deepEqual(tiles('GL_ACCOUNTANT'), Object.keys(IMPORT_NEEDS))
  assert.equal(missingText(ACTION_NEEDS.approvePost, can(ROLES.GL_ACCOUNTANT)), 'Cần quyền duyệt chứng từ (voucher.approve).')
  assert.equal(missingText(ACTION_NEEDS.approvePost, can(ROLES.CHIEF_ACCOUNTANT)), undefined)
})

test('ERP-23: ai làm được một thẻ nhập thì mở được màn Số dư ban đầu và Tạo nhanh; người chỉ xem thì mở màn nhưng không Tạo nhanh', () => {
  for (const [role, list] of Object.entries(ROLES)) {
    if (role === 'ADMIN' || role === 'catalog.manage') continue   // phương án 1: quản trị đứng riêng không mở màn nghiệp vụ, xem ca dưới
    const any = Object.values(IMPORT_NEEDS).some(n => missingFor(n, can(list)).length === 0)
    assert.equal(canCreateAt('opening', can(list)), any, role)
    if (any) assert.ok(canSeeScreen('opening', can(list), false), role)
  }
  assert.equal(canSeeScreen('opening', can(ROLES.ADMIN), false), false)
  assert.equal(canSeeScreen('opening', can(ROLES['catalog.manage']), false), false)
  assert.equal(canSeeScreen('opening', can(['report.view']), false), true)
  assert.equal(canSeeScreen('opening', can(['data.import']), false), false)
})

test('ERP-23: CASHIER và quyền xem chứng từ đơn không tự gọi đối chiếu; quyền xem báo cáo đơn không tự gọi danh sách thiết lập', () => {
  assert.ok(missingText(ACTION_NEEDS.reconcile, can(ROLES.CASHIER)))
  assert.ok(missingText(ACTION_NEEDS.reconcile, can(ROLES['voucher.view'])))
  assert.ok(missingText(ACTION_NEEDS.checklist, can(ROLES['report.view'])))
  assert.equal(missingText(ACTION_NEEDS.checklist, can(ROLES.CASHIER)), undefined)
})

test('ERP-23: ADMIN đứng riêng được báo cần vai trò phối hợp; kế toán trưởng thiếu config.manage được báo trước khi điền mở năm', () => {
  assert.match(roleSetupNote(new Set(ROLES.ADMIN)) ?? '', /vai trò kế toán/)
  assert.match(roleSetupNote(new Set(ROLES.CHIEF_ACCOUNTANT)) ?? '', /config\.manage/)
  assert.equal(roleSetupNote(new Set([...ROLES.ADMIN, ...ROLES.CHIEF_ACCOUNTANT])), null)
  assert.equal(roleSetupNote(new Set(ROLES.APPROVER)), null)
  assert.ok(missingText(ACTION_NEEDS.openYear, can(ROLES.CHIEF_ACCOUNTANT)))
})
