import { test } from 'node:test'
import assert from 'node:assert/strict'
import { ageHours, ageText, issueLabel, originLabel, restoreChoice, rowState, type BackupRow } from './backupstatus.ts'

const row = (over: Partial<BackupRow>): BackupRow => ({ fileName: 'a.hakbk', size: 1, createdAt: '2027-01-01T00:00:00Z', note: '', backupId: null, origin: null, attachmentStatus: null, issueCount: 0,
  lastVerify: null, lastCopyUtc: null, lastDrillUtc: null, pinned: false, ...over })
const verify = (databaseValid: boolean, recoveryReady: boolean, issueCount = 0) => ({ atUtc: '2027-01-01T00:00:00Z', fileSize: 1, fileSha256: 'x', source: 'user', databaseValid, attachmentStatus: recoveryReady ? 'Complete' : 'Incomplete', recoveryReady, issueCount })

test('nguồn của bản do hệ thống ghi, không theo ghi chú', () => {
  assert.equal(originLabel('manual'), 'Làm tay')
  assert.equal(originLabel('scheduled'), 'Theo lịch')
  assert.equal(originLabel(null), 'Không rõ (bản cũ)')
})

test('tình trạng theo lần kiểm tra đầy đủ, không coi phần đầu tệp là đã kiểm', () => {
  assert.equal(rowState(row({})).tone, 'muted')
  assert.match(rowState(row({ attachmentStatus: 'Incomplete' })).text, /thiếu tệp/)
  assert.deepEqual(rowState(row({ lastVerify: verify(true, true) })), { text: 'Đạt đủ', tone: 'ok' })
  assert.deepEqual(rowState(row({ lastVerify: verify(true, false, 3) })), { text: 'CSDL đạt, hồ sơ chưa đủ (3)', tone: 'warn' })
  assert.equal(rowState(row({ lastVerify: verify(false, false) })).tone, 'error')
})

test('chỉ phục hồi như bản đủ khi sẵn sàng; CSDL đạt thì chỉ cứu riêng; CSDL hỏng thì không', () => {
  assert.equal(restoreChoice({ databaseValid: true, recoveryReady: true }), 'restore')
  assert.equal(restoreChoice({ databaseValid: true, recoveryReady: false }), 'rescue')
  assert.equal(restoreChoice({ databaseValid: false, recoveryReady: false }), 'none')
})

test('tuổi bản và tên loại nguyên nhân', () => {
  const now = new Date('2027-01-03T12:00:00Z')
  assert.equal(ageHours('2027-01-03T02:30:00Z', now), 9)
  assert.equal(ageText('2027-01-03T02:30:00Z', now), '9 giờ trước')
  assert.equal(ageText('2026-12-30T12:00:00Z', now), '4 ngày trước')
  assert.equal(ageText(null, now), 'chưa có')
  assert.equal(issueLabel('Mismatch'), 'Tệp khác sổ')
  assert.equal(issueLabel('Lạ'), 'Lạ')
})
