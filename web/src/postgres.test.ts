import assert from 'node:assert/strict'
import { test } from 'node:test'
import { emptyPostgres, postgresBody } from './postgres.ts'

test('Thiếu máy chủ, tài khoản hoặc cổng sai thì chưa gửi được', () => {
  const full = { ...emptyPostgres, host: '192.168.1.10', userName: 'hak_app' }
  assert.equal(postgresBody(full)?.port, 5432)
  for (const bad of [{ host: ' ' }, { userName: '' }, { database: '' }, { port: '0' }, { port: '70000' }, { port: '54a' }]) assert.equal(postgresBody({ ...full, ...bad }), null)
})
