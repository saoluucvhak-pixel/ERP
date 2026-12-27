import assert from 'node:assert/strict'
import { test } from 'node:test'
import { base64, firewallCommand, portsToOpen, remoteBody, remoteForm, remoteMissing, resolvedText, withMode, needsService, runModeText } from './remote.ts'

const machine = remoteForm({ mode: 'Machine', address: null, port: 443, certificate: 'None', email: null })

test('đổi phạm vi chọn sẵn chứng chỉ và cổng an toàn, giữ địa chỉ đã gõ', () => {
  const net = withMode({ ...machine, address: 'erp.congty.vn' }, 'Internet')
  assert.deepEqual([net.certificate, net.port, net.address], ['LetsEncrypt', '443', 'erp.congty.vn'])
  const lan = withMode(net, 'Lan')
  assert.deepEqual([lan.certificate, lan.port], ['None', '5090'])
  assert.equal(withMode({ ...net, certificate: 'File' }, 'Internet').certificate, 'File')
})

test('thiếu gì thì nói đúng thứ đó; chỉ máy này thì không cần gì', () => {
  assert.equal(remoteMissing(machine), null)
  const net = withMode(machine, 'Internet')
  assert.match(remoteMissing(net)!, /tên miền/)
  assert.match(remoteMissing({ ...net, address: '203.0.113.7' })!, /đồng ý/)
  assert.match(remoteMissing({ ...net, address: 'a.vn', agreeTerms: true, port: '44a' })!, /Cổng/)
  assert.equal(remoteMissing({ ...net, address: 'a.vn', agreeTerms: true }), null)
  assert.deepEqual(remoteBody(machine), { mode: 'Machine' })
  assert.equal(remoteBody({ ...net, email: ' ' }).email, null)
})

test('cổng cần mở: internet thêm cổng 80, mạng nội bộ chỉ một cổng', () => {
  assert.deepEqual(portsToOpen({ mode: 'Internet', port: '443' }, 80), [80, 443])
  assert.deepEqual(portsToOpen({ mode: 'Lan', port: '5090' }, 80), [5090])
  assert.match(firewallCommand([80, 443]), /localport=80,443$/)
  assert.match(resolvedText('a.vn', []), /chưa trỏ/)
  assert.match(resolvedText('a.vn', ['1.2.3.4']), /1\.2\.3\.4/)
})

test('tệp chứng chỉ đổi sang base64 đúng cả khi dài hơn một khối', () => {
  const bytes = Uint8Array.from({ length: 20000 }, (_, i) => i % 256)
  assert.equal(base64(bytes), Buffer.from(bytes).toString('base64'))
})

test('chỉ nhắc chạy như dịch vụ Windows khi mở ra internet mà còn chạy theo phiên người dùng', () => {
  assert.ok(needsService('Internet', 'UserSession'))
  for (const [mode, run] of [['Internet', 'WindowsService'], ['Lan', 'UserSession'], ['Machine', 'UserSession']] as const) assert.ok(!needsService(mode, run))
  assert.notEqual(runModeText('WindowsService'), runModeText('UserSession'))
})
