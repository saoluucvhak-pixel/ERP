import { get } from './api'
import type { LoadedForm } from './FormPrint'
import { loadFormPrint } from './printdata'
import { RECORD_FORMS, type RecordView } from './recordforms'
import { payrollForm, type PayrollPrint } from './voucherform'

/** Đọc lại chứng từ từ máy chủ rồi dựng bản in. Phần chi tiết bảng lương in chung vào mẫu 01-LĐTL của bảng lương đó. */
export async function loadRecord(id: string, sheetId?: string): Promise<LoadedForm> {
  if (sheetId) return loadPayroll(sheetId)
  const r = await get<RecordView>(`/form-records/${id}`), data = await loadFormPrint(r.row.form, r.row.recordDate)
  return { data, form: RECORD_FORMS[r.row.form](r, data) }
}

/** Mẫu 01-LĐTL: số của bảng lương đã nhận, thêm phần chi tiết nếu đã chốt. */
export async function loadPayroll(sheetId: string): Promise<LoadedForm> {
  const [pay, { record }] = await Promise.all([get<PayrollPrint>(`/payroll/sheets/${sheetId}`), get<{ record: RecordView | null }>(`/form-records/by-sheet/${sheetId}`)]), data = await loadFormPrint('01-LĐTL', pay.sheet.postingDate)
  return { data, form: payrollForm(pay, data, record?.row.status === 'Confirmed' ? record : null) }
}
