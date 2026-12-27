import { useState } from 'react'
import { navStore } from './nav'
import type { NavIntent, OpenType, SourceRef, SourceType } from './navIntents'

/** Chứng từ mà danh sách việc cần làm yêu cầu mở thẳng ở màn này (đọc lúc dựng; App xóa ý định khi rời màn đích). */
export function useOpenTarget(type: OpenType): string | undefined {
  const [id] = useState(() => (navStore.intent?.open?.type === type ? navStore.intent.open.id : undefined))
  return id
}
/** Nguồn mà màn trước yêu cầu lập chứng từ mới từ đó (đọc lúc dựng). */
export function useSourceRef<T extends SourceType>(type: T): Extract<SourceRef, { type: T }> | undefined {
  const [ref] = useState(() => (navStore.intent?.from?.type === type ? navStore.intent.from as Extract<SourceRef, { type: T }> : undefined))
  return ref
}
/** Bộ lọc danh sách do màn trước chỉ định. */
export function useListIntent(): NavIntent['list'] {
  const [list] = useState(() => navStore.intent?.list)
  return list
}
/** Tab do màn trước hoặc ô tìm kiếm chỉ định; tên lạ thì mở tab mặc định. Đọc lúc dựng màn. */
export const intentTab = <T extends string>(tabs: readonly T[], otherwise: T): T => tabs.find(t => t === navStore.intent?.tab) ?? otherwise
/** Màn trước yêu cầu mở sẵn biểu mẫu lập mới. Đọc lúc dựng màn. */
export const wantsNew = () => navStore.intent?.create === true
/** Thuộc tính cho dòng bảng của chứng từ được chỉ định: tô nổi và cuộn vào giữa màn hình. */
export const focusRowProps = (id: string, target?: string) => id === target
  ? { className: 'focus-row', ref: (el: HTMLTableRowElement | null) => { el?.scrollIntoView?.({ block: 'center' }) } }
  : {}
