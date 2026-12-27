import assert from 'node:assert/strict'
import { test } from 'node:test'
import { connectionForm, connectionMissing, emptyPostgres, postgresBody } from './postgres.ts'

test('Thiếu máy chủ, tài khoản hoặc cổng sai thì chưa gửi được', () => {
  const full = { ...emptyPostgres, host: '192.168.1.10', userName: 'hak_app' }
  assert.equal(postgresBody(full)?.port, 5432)
  for (const bad of [{ host: ' ' }, { userName: '' }, { database: '' }, { port: '0' }, { port: '70000' }, { port: '54a' }]) assert.equal(postgresBody({ ...full, ...bad }), null)
})

test('Đổi kết nối: điền sẵn trừ mật khẩu; đổi nơi gửi thì phải gõ lại mật khẩu; chưa đổi gì thì chưa thử được', () => {
  const now = { host: 'MayChu', port: 5432, database: 'hak', userName: 'hak_app', sslMode: 'Require', hasPassword: true }
  const form = connectionForm(now)
  assert.deepEqual([form.host, form.port, form.password, form.sslMode], ['MayChu', '5432', '', 'Require'])
  assert.match(connectionMissing(form, now)!, /mật khẩu mới/)
  assert.equal(connectionMissing({ ...form, password: 'moi' }, now), null)
  assert.equal(connectionMissing({ ...form, database: 'hak_restored_1' }, now), null)   // cùng máy chủ, cùng tài khoản: giữ mật khẩu đang lưu
  for (const patch of [{ host: '10.0.0.9' }, { port: '5433' }, { userName: 'khac' }]) assert.match(connectionMissing({ ...form, ...patch }, now)!, /phải nhập mật khẩu/)
  assert.equal(connectionMissing({ ...form, host: 'maychu', database: 'x' }, now), null)
  assert.equal(connectionMissing({ ...form, host: '10.0.0.9' }, { ...now, hasPassword: false }), null)
  assert.match(connectionMissing({ ...form, port: 'x' }, now)!, /Nhập đủ/)
})
