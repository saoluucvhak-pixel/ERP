import { useSyncExternalStore } from 'react'
import { get } from './api.ts'

export interface WorkItem { screen: string; count: number; hint: string; kind?: string | null }

/** Số việc đang chờ của công ty đang mở, dùng chung cho thanh bên, hàng tab và màn Quản lý chu trình: mỗi lần tải chỉ gọi máy chủ một lượt. */
let items: Record<string, WorkItem> = {}
let owner = ''
let turn = 0
const listeners = new Set<() => void>()
const set = (next: Record<string, WorkItem>) => { items = next; for (const l of listeners) l() }

/** `key` là phiên và công ty đang mở. Đổi `key` thì xóa số cũ ngay; kết quả của lần tải cũ về muộn thì bỏ. */
export async function loadWorkQueue(key: string): Promise<void> {
  const mine = ++turn
  if (owner !== key) { owner = key; set({}) }
  if (!key) return
  try {
    const list = await get<WorkItem[]>('/cycles/home/work-queue')
    if (mine === turn) set(Object.fromEntries(list.map(x => [x.kind ? `${x.screen}:${x.kind}` : x.screen, x])))
  } catch { if (mine === turn) set({}) }
}

const subscribe = (l: () => void) => { listeners.add(l); return () => { listeners.delete(l) } }
export const currentWork = () => items
export const useWorkQueue = () => useSyncExternalStore(subscribe, currentWork)
