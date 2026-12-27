/** Sau khi lưu thiết lập cần khởi động lại: chạy như dịch vụ thì Windows tự mở lại, chạy theo người dùng thì phải bấm biểu tượng. */
export function Restarting({ restarts, then = 'để làm tiếp' }: { restarts: boolean; then?: string }) {
  return restarts
    ? <><strong>Dịch vụ Windows đang tự khởi động lại, đợi khoảng nửa phút</strong> rồi <button type="button" onClick={() => window.location.reload()}>Tải lại trang</button> {then}.</>
    : <strong>Phần mềm đang tắt: mở lại bằng biểu tượng {then}.</strong>
}
