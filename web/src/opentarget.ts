import { useState } from 'react'
import { navStore } from './common'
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
/** Thuộc tính cho dòng bảng của chứng từ được chỉ định: tô nổi và cuộn vào giữa màn hình. */
export const focusRowProps = (id: string, target?: string) => id === target
  ? { className: 'focus-row', ref: (el: HTMLTableRowElement | null) => { el?.scrollIntoView?.({ block: 'center' }) } }
  : {}
