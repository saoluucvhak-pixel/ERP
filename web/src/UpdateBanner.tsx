import { reloadToNewBuild, useOldBuild } from './appbuild'

export function UpdateBanner() {
  if (!useOldBuild()) return null
  return (
    <div className="update-banner" role="status">
      <span>Phần mềm vừa được cập nhật. Lưu việc đang làm, rồi tải lại để dùng bản mới.</span>
      <button className="primary" onClick={() => void reloadToNewBuild()}>Tải lại</button>
    </div>
  )
}
