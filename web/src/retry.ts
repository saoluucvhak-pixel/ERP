import { ApiError } from './api.ts'

/** Lỗi do mạng, máy chủ bận hoặc lỗi máy chủ thì thử lại có thể được; lỗi dữ liệu nhập, quyền (4xx) thì thử lại vẫn vậy. */
export const retriable = (error: unknown) => !(error instanceof ApiError) || error.status === 0 || error.status === 408 || error.status === 429 || error.status >= 500
