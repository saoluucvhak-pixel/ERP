import assert from 'node:assert/strict'
import { test } from 'node:test'
import { groupMatches, matchTotals } from './bankmatch.ts'

const row = (id: string, group: string | null, s: string, j: string, amount: string, bookAmount: string) => ({ id, matchGroupId: group, statementLineId: s, journalLineId: j, origin: 'Manual', score: 100, transactionDate: '2026-03-06', amount, bankReference: s, voucherNumber: j, bookAmount })

test('các cặp cùng nhóm hiện thành một dòng, không lặp dòng sao kê hay bút toán', () => {
  const [group, single] = groupMatches([row('1', 'g', 's1', 'j1', '-7', '-3'), row('2', 'g', 's1', 'j2', '-7', '-4'), row('3', null, 's2', 'j3', '5', '5')])
  assert.deepEqual([group.statement.length, group.book.map(b => b.amount), group.grouped], [1, ['-3', '-4'], true])
  assert.deepEqual([single.id, single.grouped], ['3', false])
})

test('chỉ ghép được khi đủ hai bên, cùng chiều và bằng tổng', () => {
  assert.equal(matchTotals(['-7'], ['-3', '-4']).ok, true)
  assert.equal(matchTotals(['0.3'], ['0.1', '0.2']).ok, true)
  assert.match(matchTotals(['-7'], []).why, /bút toán/)
  assert.match(matchTotals(['7'], ['10', '-3']).why, /cùng chiều/)
  assert.deepEqual([matchTotals(['7'], ['6']).gap, matchTotals(['7'], ['6']).ok], ['1', false])
})
