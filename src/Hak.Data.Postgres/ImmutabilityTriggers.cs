namespace Hak.Data.Postgres;

/// <summary>
/// PostgreSQL equivalent of the SQLite immutability triggers (docs/02 ADR-07): the database itself refuses to change
/// the ledger and other evidence even when someone bypasses the application. Same error text: LEDGER_IMMUTABLE.
/// </summary>
internal static class ImmutabilityTriggers
{
    private static readonly string[] AppendOnly =
    [
        "journal_entries", "journal_lines", "audit_logs", "voucher_history", "bank_statements", "stock_movements",
        "e_invoice_records", "e_invoice_rate_lines", "e_invoice_import_batches", "e_invoice_status_changes", "stock_value_adjustments",
    ];

    private static readonly string[] NoDelete =
    [
        "vouchers", "settlement_allocations", "bank_statement_lines", "reconciliation_matches", "stock_valuations", "costing_runs", "stock_measurements",
    ];

    public const string Up = """
        CREATE OR REPLACE FUNCTION hak_ledger_immutable() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN RAISE EXCEPTION 'LEDGER_IMMUTABLE'; END $$;

        -- Posted vouchers: only Posted -> Reversed (row_version bump) is allowed; content is frozen.
        CREATE OR REPLACE FUNCTION hak_vouchers_posted_frozen() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          IF OLD.status IN (4, 5) AND NOT (
               OLD.status = 4 AND NEW.status IN (4, 5)
               AND NEW.company_id IS NOT DISTINCT FROM OLD.company_id AND NEW.number IS NOT DISTINCT FROM OLD.number
               AND NEW.voucher_type IS NOT DISTINCT FROM OLD.voucher_type AND NEW.posting_date IS NOT DISTINCT FROM OLD.posting_date
               AND NEW.voucher_date IS NOT DISTINCT FROM OLD.voucher_date AND NEW.description IS NOT DISTINCT FROM OLD.description
               AND NEW.currency_code IS NOT DISTINCT FROM OLD.currency_code AND NEW.fiscal_year_id IS NOT DISTINCT FROM OLD.fiscal_year_id
               AND NEW.posted_by IS NOT DISTINCT FROM OLD.posted_by AND NEW.posted_at IS NOT DISTINCT FROM OLD.posted_at
               AND NEW.business_event IS NOT DISTINCT FROM OLD.business_event AND NEW.posting_rule_id IS NOT DISTINCT FROM OLD.posting_rule_id
               AND NEW.posting_rule_version IS NOT DISTINCT FROM OLD.posting_rule_version AND NEW.main_account_id IS NOT DISTINCT FROM OLD.main_account_id
               AND NEW.partner_id IS NOT DISTINCT FROM OLD.partner_id) THEN
            RAISE EXCEPTION 'LEDGER_IMMUTABLE';
          END IF;
          RETURN NEW;
        END $$;
        CREATE TRIGGER trg_vouchers_posted_frozen BEFORE UPDATE ON vouchers FOR EACH ROW EXECUTE FUNCTION hak_vouchers_posted_frozen();

        -- Voucher lines may change only while their voucher is Draft (status 1).
        CREATE OR REPLACE FUNCTION hak_voucher_lines_draft_only() RETURNS trigger LANGUAGE plpgsql AS $$
        DECLARE v_status integer;
        BEGIN
          SELECT status INTO v_status FROM vouchers WHERE id = CASE WHEN TG_OP = 'DELETE' THEN OLD.voucher_id ELSE NEW.voucher_id END;
          IF v_status IS DISTINCT FROM 1 THEN RAISE EXCEPTION 'LEDGER_IMMUTABLE'; END IF;
          IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
          RETURN NEW;
        END $$;
        CREATE TRIGGER trg_voucher_lines_draft_only BEFORE INSERT OR UPDATE OR DELETE ON voucher_lines FOR EACH ROW EXECUTE FUNCTION hak_voucher_lines_draft_only();

        CREATE OR REPLACE FUNCTION hak_settlement_void_once() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          IF OLD.voided_at IS NOT NULL OR NEW.voided_at IS NULL
             OR NEW.amount IS DISTINCT FROM OLD.amount OR NEW.debit_line_id IS DISTINCT FROM OLD.debit_line_id
             OR NEW.credit_line_id IS DISTINCT FROM OLD.credit_line_id OR NEW.allocation_date IS DISTINCT FROM OLD.allocation_date
             OR NEW.account_id IS DISTINCT FROM OLD.account_id OR NEW.partner_id IS DISTINCT FROM OLD.partner_id
             OR NEW.company_id IS DISTINCT FROM OLD.company_id THEN
            RAISE EXCEPTION 'LEDGER_IMMUTABLE';
          END IF;
          RETURN NEW;
        END $$;
        CREATE TRIGGER trg_settlement_allocations_void_once BEFORE UPDATE ON settlement_allocations FOR EACH ROW EXECUTE FUNCTION hak_settlement_void_once();

        CREATE OR REPLACE FUNCTION hak_statement_lines_frozen() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          IF NEW.amount IS DISTINCT FROM OLD.amount OR NEW.transaction_date IS DISTINCT FROM OLD.transaction_date
             OR NEW.bank_reference IS DISTINCT FROM OLD.bank_reference OR NEW.description IS DISTINCT FROM OLD.description
             OR NEW.bank_account_id IS DISTINCT FROM OLD.bank_account_id OR NEW.statement_id IS DISTINCT FROM OLD.statement_id
             OR NEW.company_id IS DISTINCT FROM OLD.company_id THEN
            RAISE EXCEPTION 'LEDGER_IMMUTABLE';
          END IF;
          RETURN NEW;
        END $$;
        CREATE TRIGGER trg_bank_statement_lines_frozen BEFORE UPDATE ON bank_statement_lines FOR EACH ROW EXECUTE FUNCTION hak_statement_lines_frozen();

        CREATE OR REPLACE FUNCTION hak_match_void_once() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          IF OLD.voided_at IS NOT NULL OR NEW.voided_at IS NULL
             OR NEW.statement_line_id IS DISTINCT FROM OLD.statement_line_id OR NEW.journal_line_id IS DISTINCT FROM OLD.journal_line_id THEN
            RAISE EXCEPTION 'LEDGER_IMMUTABLE';
          END IF;
          RETURN NEW;
        END $$;
        CREATE TRIGGER trg_reconciliation_matches_void_once BEFORE UPDATE ON reconciliation_matches FOR EACH ROW EXECUTE FUNCTION hak_match_void_once();

        CREATE OR REPLACE FUNCTION hak_valuation_void_once() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          IF OLD.voided_at IS NOT NULL OR NEW.voided_at IS NULL OR NEW.value IS DISTINCT FROM OLD.value
             OR NEW.movement_id IS DISTINCT FROM OLD.movement_id OR NEW.costing_run_id IS DISTINCT FROM OLD.costing_run_id THEN
            RAISE EXCEPTION 'LEDGER_IMMUTABLE';
          END IF;
          RETURN NEW;
        END $$;
        CREATE TRIGGER trg_stock_valuations_void_once BEFORE UPDATE ON stock_valuations FOR EACH ROW EXECUTE FUNCTION hak_valuation_void_once();

        CREATE OR REPLACE FUNCTION hak_measurement_supersede_once() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          IF OLD.superseded_at IS NOT NULL OR NEW.superseded_at IS NULL
             OR NEW.measured_mt IS DISTINCT FROM OLD.measured_mt OR NEW.dryness_percent IS DISTINCT FROM OLD.dryness_percent OR NEW.bdmt IS DISTINCT FROM OLD.bdmt
             OR NEW.evidence_no IS DISTINCT FROM OLD.evidence_no OR NEW.document_id IS DISTINCT FROM OLD.document_id OR NEW.line_no IS DISTINCT FROM OLD.line_no THEN
            RAISE EXCEPTION 'LEDGER_IMMUTABLE';
          END IF;
          RETURN NEW;
        END $$;
        CREATE TRIGGER trg_stock_measurements_supersede_once BEFORE UPDATE ON stock_measurements FOR EACH ROW EXECUTE FUNCTION hak_measurement_supersede_once();
        """;

    public static IEnumerable<string> Statements()
    {
        yield return Up;
        foreach (var t in AppendOnly)
            yield return $"CREATE TRIGGER trg_{t}_append_only BEFORE UPDATE OR DELETE ON {t} FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();";
        foreach (var t in NoDelete)
            yield return $"CREATE TRIGGER trg_{t}_no_delete BEFORE DELETE ON {t} FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();";
    }

    /// <summary>Phase 4 (fixed assets / tools). Kept separate so the initial migration never refers to tables created later.</summary>
    public static IEnumerable<string> AssetStatements()
    {
        yield return """
            CREATE OR REPLACE FUNCTION hak_long_term_assets_frozen() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
              IF OLD.status <> 1 AND (NEW.company_id IS DISTINCT FROM OLD.company_id OR NEW.code IS DISTINCT FROM OLD.code
                   OR NEW.class IS DISTINCT FROM OLD.class OR NEW.asset_account_id IS DISTINCT FROM OLD.asset_account_id
                   OR NEW.accumulated_account_id IS DISTINCT FROM OLD.accumulated_account_id OR NEW.expense_account_id IS DISTINCT FROM OLD.expense_account_id
                   OR NEW.method IS DISTINCT FROM OLD.method OR NEW.proration IS DISTINCT FROM OLD.proration
                   OR NEW.original_cost IS DISTINCT FROM OLD.original_cost OR NEW.residual_value IS DISTINCT FROM OLD.residual_value
                   OR NEW.useful_life_months IS DISTINCT FROM OLD.useful_life_months OR NEW.in_service_date IS DISTINCT FROM OLD.in_service_date
                   OR NEW.opening_accumulated IS DISTINCT FROM OLD.opening_accumulated OR NEW.remaining_life_months IS DISTINCT FROM OLD.remaining_life_months
                   OR NEW.schedule_start_date IS DISTINCT FROM OLD.schedule_start_date) THEN
                RAISE EXCEPTION 'LEDGER_IMMUTABLE';
              END IF;
              RETURN NEW;
            END $$;
            CREATE TRIGGER trg_long_term_assets_frozen BEFORE UPDATE ON long_term_assets FOR EACH ROW EXECUTE FUNCTION hak_long_term_assets_frozen();

            CREATE OR REPLACE FUNCTION hak_depreciation_entries_void_once() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
              IF OLD.voided_at IS NOT NULL OR NEW.voided_at IS NULL OR NEW.amount IS DISTINCT FROM OLD.amount OR NEW.asset_id IS DISTINCT FROM OLD.asset_id
                 OR NEW.run_id IS DISTINCT FROM OLD.run_id OR NEW.is_disposal IS DISTINCT FROM OLD.is_disposal OR NEW.period_end IS DISTINCT FROM OLD.period_end THEN
                RAISE EXCEPTION 'LEDGER_IMMUTABLE';
              END IF;
              RETURN NEW;
            END $$;
            CREATE TRIGGER trg_depreciation_entries_void_once BEFORE UPDATE ON depreciation_entries FOR EACH ROW EXECUTE FUNCTION hak_depreciation_entries_void_once();

            CREATE TRIGGER trg_asset_cost_sources_append_only BEFORE UPDATE OR DELETE ON asset_cost_sources FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();
            """;
        foreach (var t in AssetNoDelete)
            yield return $"CREATE TRIGGER trg_{t}_no_delete BEFORE DELETE ON {t} FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();";
    }

    private static readonly string[] AssetNoDelete = ["long_term_assets", "depreciation_runs", "depreciation_entries"];

    private const string AssetFrozenColumns = """
        NEW.company_id IS DISTINCT FROM OLD.company_id OR NEW.code IS DISTINCT FROM OLD.code
               OR NEW.class IS DISTINCT FROM OLD.class OR NEW.asset_account_id IS DISTINCT FROM OLD.asset_account_id
               OR NEW.accumulated_account_id IS DISTINCT FROM OLD.accumulated_account_id OR NEW.expense_account_id IS DISTINCT FROM OLD.expense_account_id
               OR NEW.method IS DISTINCT FROM OLD.method OR NEW.proration IS DISTINCT FROM OLD.proration
               OR NEW.original_cost IS DISTINCT FROM OLD.original_cost OR NEW.residual_value IS DISTINCT FROM OLD.residual_value
               OR NEW.useful_life_months IS DISTINCT FROM OLD.useful_life_months OR NEW.in_service_date IS DISTINCT FROM OLD.in_service_date
               OR NEW.opening_accumulated IS DISTINCT FROM OLD.opening_accumulated OR NEW.remaining_life_months IS DISTINCT FROM OLD.remaining_life_months
               OR NEW.schedule_start_date IS DISTINCT FROM OLD.schedule_start_date
        """;

    private const string EntryFrozenColumns = """
        OLD.voided_at IS NOT NULL OR NEW.voided_at IS NULL OR NEW.amount IS DISTINCT FROM OLD.amount OR NEW.asset_id IS DISTINCT FROM OLD.asset_id
             OR NEW.run_id IS DISTINCT FROM OLD.run_id OR NEW.is_disposal IS DISTINCT FROM OLD.is_disposal OR NEW.period_end IS DISTINCT FROM OLD.period_end
        """;

    private static string AssetFrozenFunction(string extra) => $"""
        CREATE OR REPLACE FUNCTION hak_long_term_assets_frozen() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          IF OLD.status <> 1 AND ({AssetFrozenColumns}{extra}) THEN
            RAISE EXCEPTION 'LEDGER_IMMUTABLE';
          END IF;
          RETURN NEW;
        END $$;
        """;

    private static string EntryVoidOnceFunction(string extra) => $"""
        CREATE OR REPLACE FUNCTION hak_depreciation_entries_void_once() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          IF {EntryFrozenColumns}{extra} THEN
            RAISE EXCEPTION 'LEDGER_IMMUTABLE';
          END IF;
          RETURN NEW;
        END $$;
        """;

    /// <summary>
    /// Phase 15 (DB-08): thẻ tài sản đã ghi tăng khóa thêm các cột khấu hao thêm sau (declining_factor, schedule_end_date, total_units,
    /// unit_name; allocation_frequency vẫn đổi được), số khấu hao khóa thêm company_id / period_start / created_at — khớp interceptor và SQLite.
    /// Chỉ thay thân hàm; trigger giữ nguyên tên. Tách riêng vì Phase4Assets chạy trước khi các cột này tồn tại.
    /// </summary>
    public static IEnumerable<string> ParityStatements()
    {
        yield return AssetFrozenFunction("""

                   OR NEW.declining_factor IS DISTINCT FROM OLD.declining_factor OR NEW.schedule_end_date IS DISTINCT FROM OLD.schedule_end_date
                   OR NEW.total_units IS DISTINCT FROM OLD.total_units OR NEW.unit_name IS DISTINCT FROM OLD.unit_name
            """);
        yield return EntryVoidOnceFunction("""

                 OR NEW.company_id IS DISTINCT FROM OLD.company_id OR NEW.period_start IS DISTINCT FROM OLD.period_start OR NEW.created_at IS DISTINCT FROM OLD.created_at
            """);
    }

    public static IEnumerable<string> ParityDownStatements()
    {
        yield return AssetFrozenFunction("");
        yield return EntryVoidOnceFunction("");
    }

    public static IEnumerable<string> AssetDownStatements()
    {
        foreach (var t in AssetNoDelete) yield return $"DROP TRIGGER IF EXISTS trg_{t}_no_delete ON {t};";
        yield return "DROP TRIGGER IF EXISTS trg_long_term_assets_frozen ON long_term_assets;";
        yield return "DROP TRIGGER IF EXISTS trg_depreciation_entries_void_once ON depreciation_entries;";
        yield return "DROP TRIGGER IF EXISTS trg_asset_cost_sources_append_only ON asset_cost_sources;";
        yield return "DROP FUNCTION IF EXISTS hak_long_term_assets_frozen();";
        yield return "DROP FUNCTION IF EXISTS hak_depreciation_entries_void_once();";
    }

    /// <summary>Phase 4 (loans). Separate for the same reason as <see cref="AssetStatements"/>.</summary>
    public static IEnumerable<string> LoanStatements()
    {
        yield return """
            CREATE OR REPLACE FUNCTION hak_loan_contracts_frozen() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
              IF OLD.status <> 1 AND (NEW.company_id IS DISTINCT FROM OLD.company_id OR NEW.code IS DISTINCT FROM OLD.code
                   OR NEW.lender_id IS DISTINCT FROM OLD.lender_id OR NEW.principal_account_id IS DISTINCT FROM OLD.principal_account_id
                   OR NEW.interest_expense_account_id IS DISTINCT FROM OLD.interest_expense_account_id
                   OR NEW.accrued_interest_account_id IS DISTINCT FROM OLD.accrued_interest_account_id OR NEW.currency IS DISTINCT FROM OLD.currency
                   OR NEW.contract_amount IS DISTINCT FROM OLD.contract_amount OR NEW.start_date IS DISTINCT FROM OLD.start_date
                   OR NEW.maturity_date IS DISTINCT FROM OLD.maturity_date OR NEW.interest_from IS DISTINCT FROM OLD.interest_from
                   OR NEW.day_count IS DISTINCT FROM OLD.day_count OR NEW.description IS DISTINCT FROM OLD.description) THEN
                RAISE EXCEPTION 'LEDGER_IMMUTABLE';
              END IF;
              RETURN NEW;
            END $$;
            CREATE TRIGGER trg_loan_contracts_frozen BEFORE UPDATE ON loan_contracts FOR EACH ROW EXECUTE FUNCTION hak_loan_contracts_frozen();

            CREATE OR REPLACE FUNCTION hak_loan_interest_entries_void_once() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
              IF OLD.voided_at IS NOT NULL OR NEW.voided_at IS NULL OR NEW.amount IS DISTINCT FROM OLD.amount
                 OR NEW.foreign_amount IS DISTINCT FROM OLD.foreign_amount OR NEW.loan_id IS DISTINCT FROM OLD.loan_id
                 OR NEW.run_id IS DISTINCT FROM OLD.run_id OR NEW.period_end IS DISTINCT FROM OLD.period_end THEN
                RAISE EXCEPTION 'LEDGER_IMMUTABLE';
              END IF;
              RETURN NEW;
            END $$;
            CREATE TRIGGER trg_loan_interest_entries_void_once BEFORE UPDATE ON loan_interest_entries FOR EACH ROW EXECUTE FUNCTION hak_loan_interest_entries_void_once();

            CREATE TRIGGER trg_loan_rates_append_only BEFORE UPDATE OR DELETE ON loan_rates FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();
            CREATE TRIGGER trg_loan_links_append_only BEFORE UPDATE OR DELETE ON loan_links FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();
            """;
        foreach (var t in LoanNoDelete)
            yield return $"CREATE TRIGGER trg_{t}_no_delete BEFORE DELETE ON {t} FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();";
    }

    private static readonly string[] LoanNoDelete = ["loan_contracts", "loan_interest_runs", "loan_interest_entries"];

    public static IEnumerable<string> LoanDownStatements()
    {
        foreach (var t in LoanNoDelete) yield return $"DROP TRIGGER IF EXISTS trg_{t}_no_delete ON {t};";
        yield return "DROP TRIGGER IF EXISTS trg_loan_contracts_frozen ON loan_contracts;";
        yield return "DROP TRIGGER IF EXISTS trg_loan_interest_entries_void_once ON loan_interest_entries;";
        yield return "DROP TRIGGER IF EXISTS trg_loan_rates_append_only ON loan_rates;";
        yield return "DROP TRIGGER IF EXISTS trg_loan_links_append_only ON loan_links;";
        yield return "DROP FUNCTION IF EXISTS hak_loan_contracts_frozen();";
        yield return "DROP FUNCTION IF EXISTS hak_loan_interest_entries_void_once();";
    }

    /// <summary>
    /// Phase 6 (report engine): snapshots are append-only; a Verified template (status 2) and its lines/checks are frozen —
    /// the only change allowed on the definition row is none (new versions are new rows).
    /// </summary>
    public static IEnumerable<string> ReportStatements()
    {
        yield return """
            CREATE OR REPLACE FUNCTION hak_report_definition_frozen() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
              IF OLD.status = 2 THEN RAISE EXCEPTION 'LEDGER_IMMUTABLE'; END IF;
              IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
              RETURN NEW;
            END $$;
            CREATE TRIGGER trg_report_definitions_frozen BEFORE UPDATE OR DELETE ON report_definitions FOR EACH ROW EXECUTE FUNCTION hak_report_definition_frozen();

            CREATE OR REPLACE FUNCTION hak_report_parts_frozen() RETURNS trigger LANGUAGE plpgsql AS $$
            DECLARE v_status integer;
            BEGIN
              SELECT status INTO v_status FROM report_definitions WHERE id = CASE WHEN TG_OP = 'DELETE' THEN OLD.definition_id ELSE NEW.definition_id END;
              IF v_status = 2 THEN RAISE EXCEPTION 'LEDGER_IMMUTABLE'; END IF;
              IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
              RETURN NEW;
            END $$;
            CREATE TRIGGER trg_report_lines_frozen BEFORE INSERT OR UPDATE OR DELETE ON report_lines FOR EACH ROW EXECUTE FUNCTION hak_report_parts_frozen();
            CREATE TRIGGER trg_report_checks_frozen BEFORE INSERT OR UPDATE OR DELETE ON report_checks FOR EACH ROW EXECUTE FUNCTION hak_report_parts_frozen();
            CREATE TRIGGER trg_report_snapshots_append_only BEFORE UPDATE OR DELETE ON report_snapshots FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();
            """;
    }

    public static IEnumerable<string> ReportDownStatements()
    {
        yield return "DROP TRIGGER IF EXISTS trg_report_definitions_frozen ON report_definitions;";
        yield return "DROP TRIGGER IF EXISTS trg_report_lines_frozen ON report_lines;";
        yield return "DROP TRIGGER IF EXISTS trg_report_checks_frozen ON report_checks;";
        yield return "DROP TRIGGER IF EXISTS trg_report_snapshots_append_only ON report_snapshots;";
        yield return "DROP FUNCTION IF EXISTS hak_report_definition_frozen();";
        yield return "DROP FUNCTION IF EXISTS hak_report_parts_frozen();";
    }

    /// <summary>
    /// Phase 20 (hóa đơn điện tử): thông điệp chỉ-thêm; hàng đợi và hóa đơn không xóa; hóa đơn đã phát hành (trạng thái khác Đang chờ=1 / Bị từ chối=3) giữ nguyên số, ký hiệu,
    /// ngày ký, mã cơ quan thuế, XML, băm, hóa đơn ERP và ngày — chỉ trạng thái (→ Thay thế / Hủy) và ghi chú lỗi đổi được.
    /// </summary>
    public static IEnumerable<string> EInvoiceStatements()
    {
        yield return """
            CREATE TRIGGER trg_einvoice_messages_append_only BEFORE UPDATE OR DELETE ON e_invoice_messages FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();
            CREATE TRIGGER trg_einvoice_outbox_no_delete BEFORE DELETE ON e_invoice_outbox FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();
            CREATE TRIGGER trg_einvoice_documents_no_delete BEFORE DELETE ON e_invoice_documents FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();

            CREATE OR REPLACE FUNCTION hak_einvoice_issued_frozen() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
              IF OLD.status NOT IN (1, 3) AND (
                   OLD.series IS DISTINCT FROM NEW.series OR OLD.number IS DISTINCT FROM NEW.number OR OLD.signed_at IS DISTINCT FROM NEW.signed_at
                   OR OLD.tax_authority_code IS DISTINCT FROM NEW.tax_authority_code OR OLD.xml_content IS DISTINCT FROM NEW.xml_content
                   OR OLD.xml_sha256 IS DISTINCT FROM NEW.xml_sha256 OR OLD.invoice_id IS DISTINCT FROM NEW.invoice_id OR OLD.issue_date IS DISTINCT FROM NEW.issue_date) THEN
                RAISE EXCEPTION 'LEDGER_IMMUTABLE';
              END IF;
              RETURN NEW;
            END $$;
            CREATE TRIGGER trg_einvoice_documents_issued_frozen BEFORE UPDATE ON e_invoice_documents FOR EACH ROW EXECUTE FUNCTION hak_einvoice_issued_frozen();
            """;
    }

    private static readonly string[] EvidenceAppendOnly = ["discount_accruals", "e_invoice_error_notice_lines", "e_invoice_risk_notice_lines"];
    private static readonly string[] EvidenceNoDelete = ["e_invoice_error_notices", "e_invoice_risk_notices"];

    /// <summary>Bằng chứng trích trước chiết khấu và thông báo hóa đơn điện tử; khóa mở lại trạng thái và khóa chống trùng của hóa đơn điện tử.</summary>
    public static IEnumerable<string> EvidenceStatements()
    {
        foreach (var t in EvidenceAppendOnly)
            yield return $"CREATE TRIGGER trg_{t}_append_only BEFORE UPDATE OR DELETE ON {t} FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();";
        foreach (var t in EvidenceNoDelete)
            yield return $"CREATE TRIGGER trg_{t}_no_delete BEFORE DELETE ON {t} FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();";
        yield return """
            CREATE OR REPLACE FUNCTION hak_einvoice_no_reopen() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
              IF OLD.status NOT IN (1, 3) AND NEW.status IN (1, 3) THEN RAISE EXCEPTION 'LEDGER_IMMUTABLE'; END IF;
              RETURN NEW;
            END $$;
            CREATE TRIGGER trg_einvoice_documents_no_reopen BEFORE UPDATE ON e_invoice_documents FOR EACH ROW EXECUTE FUNCTION hak_einvoice_no_reopen();

            CREATE OR REPLACE FUNCTION hak_einvoice_outbox_key_frozen() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
              IF OLD.idempotency_key IS DISTINCT FROM NEW.idempotency_key OR OLD.document_id IS DISTINCT FROM NEW.document_id OR OLD.company_id IS DISTINCT FROM NEW.company_id THEN
                RAISE EXCEPTION 'LEDGER_IMMUTABLE';
              END IF;
              RETURN NEW;
            END $$;
            CREATE TRIGGER trg_einvoice_outbox_key_frozen BEFORE UPDATE ON e_invoice_outbox FOR EACH ROW EXECUTE FUNCTION hak_einvoice_outbox_key_frozen();
            """;
    }

    public static IEnumerable<string> EvidenceDownStatements()
    {
        foreach (var t in EvidenceAppendOnly) yield return $"DROP TRIGGER IF EXISTS trg_{t}_append_only ON {t};";
        foreach (var t in EvidenceNoDelete) yield return $"DROP TRIGGER IF EXISTS trg_{t}_no_delete ON {t};";
        yield return "DROP TRIGGER IF EXISTS trg_einvoice_documents_no_reopen ON e_invoice_documents;";
        yield return "DROP TRIGGER IF EXISTS trg_einvoice_outbox_key_frozen ON e_invoice_outbox;";
        yield return "DROP FUNCTION IF EXISTS hak_einvoice_no_reopen();";
        yield return "DROP FUNCTION IF EXISTS hak_einvoice_outbox_key_frozen();";
    }

    private static readonly string[] TaxAppendOnly = ["tax_dossier_events", "tax_form_verifications", "tax_obligation_entries"];
    private static readonly string[] TaxNoDelete = ["tax_dossiers", "tax_obligations", "cit_adjustments", "cit_losses", "cit_loss_uses", "pit_profiles", "pit_dependants", "pit_income_items"];

    /// <summary>
    /// Phase 36 (hồ sơ thuế): nhật ký, xác nhận mẫu và sổ nghĩa vụ chỉ thêm; hồ sơ đã nộp (4, 5) giữ nguyên số liệu, định danh và không lùi trạng thái; đã có kết quả hoặc đã hủy (6, 7, 8) thì không đổi;
    /// chỉ tiêu chỉ sửa được khi hồ sơ còn là bản nháp (1).
    /// </summary>
    public static IEnumerable<string> TaxStatements()
    {
        foreach (var t in TaxAppendOnly) yield return $"CREATE TRIGGER trg_{t}_append_only BEFORE UPDATE OR DELETE ON {t} FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();";
        foreach (var t in TaxNoDelete) yield return $"CREATE TRIGGER trg_{t}_no_delete BEFORE DELETE ON {t} FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();";
        yield return """
            CREATE OR REPLACE FUNCTION hak_tax_dossier_frozen() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
              IF OLD.status >= 6 OR (OLD.status >= 4 AND (NEW.status < OLD.status OR NEW.status = 8
                   OR NEW.company_id IS DISTINCT FROM OLD.company_id OR NEW.tax_type IS DISTINCT FROM OLD.tax_type OR NEW.form_key IS DISTINCT FROM OLD.form_key OR NEW.form_code IS DISTINCT FROM OLD.form_code
                   OR NEW.form_hash IS DISTINCT FROM OLD.form_hash OR NEW.period_from IS DISTINCT FROM OLD.period_from OR NEW.period_to IS DISTINCT FROM OLD.period_to OR NEW.unit_scope IS DISTINCT FROM OLD.unit_scope
                   OR NEW.kind IS DISTINCT FROM OLD.kind OR NEW.supplement_no IS DISTINCT FROM OLD.supplement_no OR NEW.attempt IS DISTINCT FROM OLD.attempt OR NEW.previous_id IS DISTINCT FROM OLD.previous_id
                   OR NEW.data_hash IS DISTINCT FROM OLD.data_hash OR NEW.source_hash IS DISTINCT FROM OLD.source_hash OR NEW.prepared_by IS DISTINCT FROM OLD.prepared_by OR NEW.reviewed_by IS DISTINCT FROM OLD.reviewed_by
                   OR NEW.approved_by IS DISTINCT FROM OLD.approved_by OR NEW.submission_reference IS DISTINCT FROM OLD.submission_reference OR NEW.submitted_at IS DISTINCT FROM OLD.submitted_at OR NEW.submitted_by IS DISTINCT FROM OLD.submitted_by)) THEN
                RAISE EXCEPTION 'LEDGER_IMMUTABLE';
              END IF;
              RETURN NEW;
            END $$;
            CREATE TRIGGER trg_tax_dossiers_filed_frozen BEFORE UPDATE ON tax_dossiers FOR EACH ROW EXECUTE FUNCTION hak_tax_dossier_frozen();

            CREATE OR REPLACE FUNCTION hak_tax_dossier_lines_draft() RETURNS trigger LANGUAGE plpgsql AS $$
            DECLARE v_status integer;
            BEGIN
              SELECT status INTO v_status FROM tax_dossiers WHERE id = CASE WHEN TG_OP = 'INSERT' THEN NEW.dossier_id ELSE OLD.dossier_id END;
              IF v_status <> 1 THEN RAISE EXCEPTION 'LEDGER_IMMUTABLE'; END IF;
              IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
              RETURN NEW;
            END $$;
            CREATE TRIGGER trg_tax_dossier_lines_draft_only BEFORE INSERT OR UPDATE OR DELETE ON tax_dossier_lines FOR EACH ROW EXECUTE FUNCTION hak_tax_dossier_lines_draft();
            """;
    }

    /// <summary>Phase 51: dòng theo dõi thuế GTGT được hoàn, miễn giảm không xóa; đã hủy thì không sửa, chưa hủy chỉ được ghi việc hủy.</summary>
    public static IEnumerable<string> VatReliefStatements()
    {
        yield return "CREATE TRIGGER trg_vat_relief_entries_no_delete BEFORE DELETE ON vat_relief_entries FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();";
        yield return "CREATE TRIGGER trg_vat_relief_entries_frozen BEFORE UPDATE ON vat_relief_entries FOR EACH ROW WHEN (OLD.voided_at IS NOT NULL OR NEW.amount IS DISTINCT FROM OLD.amount OR NEW.settled IS DISTINCT FROM OLD.settled OR NEW.kind IS DISTINCT FROM OLD.kind OR NEW.entry_date IS DISTINCT FROM OLD.entry_date) EXECUTE FUNCTION hak_ledger_immutable();";
    }

    /// <summary>Phase 55: biên bản kiểm kê kho đã xác nhận (2) chỉ đổi trạng thái; bậc và lần trích dự phòng, khoản thu hồi nợ đã xóa chỉ thêm; nhóm khớp sao kê không đổi.</summary>
    public static IEnumerable<string> StockControlStatements()
    {
        foreach (var t in new[] { "allowance_policies", "allowance_runs", "allowance_lines", "debt_recoveries" })
            yield return $"CREATE TRIGGER trg_{t}_append_only BEFORE UPDATE OR DELETE ON {t} FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();";
        yield return "CREATE TRIGGER trg_reconciliation_matches_group_frozen BEFORE UPDATE ON reconciliation_matches FOR EACH ROW WHEN (NEW.match_group_id IS DISTINCT FROM OLD.match_group_id) EXECUTE FUNCTION hak_ledger_immutable();";
        yield return "CREATE TRIGGER trg_inventory_counts_no_delete BEFORE DELETE ON inventory_counts FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();";
        yield return "CREATE TRIGGER trg_inventory_counts_frozen BEFORE UPDATE ON inventory_counts FOR EACH ROW WHEN (OLD.status = 4 OR (OLD.status <> 1 AND (NEW.status = 1 OR "
            + string.Join(" OR ", CountFrozen.Select(c => $"NEW.{c} IS DISTINCT FROM OLD.{c}")) + "))) EXECUTE FUNCTION hak_ledger_immutable();";
        yield return """
            CREATE OR REPLACE FUNCTION hak_inventory_count_lines_draft() RETURNS trigger LANGUAGE plpgsql AS $$
            DECLARE v_status integer;
            BEGIN
              SELECT status INTO v_status FROM inventory_counts WHERE id = CASE WHEN TG_OP = 'INSERT' THEN NEW.count_id ELSE OLD.count_id END;
              IF v_status <> 1 THEN RAISE EXCEPTION 'LEDGER_IMMUTABLE'; END IF;
              IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
              RETURN NEW;
            END $$;
            CREATE TRIGGER trg_inventory_count_lines_draft_only BEFORE INSERT OR UPDATE OR DELETE ON inventory_count_lines FOR EACH ROW EXECUTE FUNCTION hak_inventory_count_lines_draft();
            """;
    }

    private static readonly string[] CountFrozen = ["number", "warehouse_id", "count_date", "members_json", "note", "created_by", "created_at", "confirmed_by", "confirmed_at"];

    /// <summary>Phase 54: giá vốn hàng gửi đại lý và liên kết hóa đơn của bảng 01-BH chỉ thêm.</summary>
    public static IEnumerable<string> ConsignmentStatements()
    {
        foreach (var t in new[] { "consignment_costs", "consignment_invoices" })
            yield return $"CREATE TRIGGER trg_{t}_append_only BEFORE UPDATE OR DELETE ON {t} FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();";
    }

    /// <summary>Bộ phận, ngân sách, lịch phân bổ, thuế tài nguyên, thuế nhà thầu (Phase61). Danh sách cột chép vào đây, không lấy từ mã đang sửa để bản nâng cấp cũ không đổi.</summary>
    public static IEnumerable<string> ManagementStatements()
    {
        const string Run = "EXECUTE FUNCTION hak_ledger_immutable();";
        static string Changed(IEnumerable<string> columns) => string.Join(" OR ", columns.Select(c => $"NEW.{c} IS DISTINCT FROM OLD.{c}"));
        foreach (var t in new[] { "withholding_tax_entries", "vat_apportionments" })
            yield return $"CREATE TRIGGER trg_{t}_append_only BEFORE UPDATE OR DELETE ON {t} FOR EACH ROW {Run}";
        foreach (var (t, columns) in ManagementFrozen)
        {
            yield return $"CREATE TRIGGER trg_{t}_no_delete BEFORE DELETE ON {t} FOR EACH ROW {Run}";
            yield return $"CREATE TRIGGER trg_{t}_frozen BEFORE UPDATE ON {t} FOR EACH ROW WHEN (OLD.voided_at IS NOT NULL OR {Changed(columns)}) {Run}";
        }
        foreach (var t in new[] { "deferred_schedules", "deferred_schedule_runs", "budgets" })
            yield return $"CREATE TRIGGER trg_{t}_no_delete BEFORE DELETE ON {t} FOR EACH ROW {Run}";
        yield return "CREATE TRIGGER trg_deferred_schedules_frozen BEFORE UPDATE ON deferred_schedules FOR EACH ROW WHEN (OLD.status = 2 OR "
            + Changed(["company_id", "number", "direction", "method", "journal_line_id", "total_amount", "start_date", "end_date", "deferred_account_id", "target_account_id", "cost_center_id"]) + $") {Run}";
        yield return $"CREATE TRIGGER trg_deferred_schedule_runs_frozen BEFORE UPDATE ON deferred_schedule_runs FOR EACH ROW WHEN (OLD.status = 2 OR {Changed(["company_id", "period_id"])} OR (OLD.voucher_id IS NOT NULL AND NEW.voucher_id IS DISTINCT FROM OLD.voucher_id)) {Run}";
        yield return """
            CREATE OR REPLACE FUNCTION hak_budget_lines_draft() RETURNS trigger LANGUAGE plpgsql AS $$
            DECLARE v_status integer;
            BEGIN
              SELECT status INTO v_status FROM budgets WHERE id = CASE WHEN TG_OP = 'INSERT' THEN NEW.budget_id ELSE OLD.budget_id END;
              IF v_status <> 1 THEN RAISE EXCEPTION 'LEDGER_IMMUTABLE'; END IF;
              IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
              RETURN NEW;
            END $$;
            CREATE TRIGGER trg_budget_lines_draft_only BEFORE INSERT OR UPDATE OR DELETE ON budget_lines FOR EACH ROW EXECUTE FUNCTION hak_budget_lines_draft();
            """;
    }

    public static readonly (string Table, string[] Columns)[] ManagementFrozen =
    [
        ("resource_tax_rates", ["company_id", "source_id", "effective_from", "unit_price", "tax_percent", "legal_basis"]),
        ("resource_tax_entries", ["company_id", "source_id", "period_id", "extracted_quantity", "commercial_quantity", "taxable_quantity", "unit_price", "tax_percent", "gross_tax", "relief", "tax"]),
        ("withholding_tax_terms", ["company_id", "partner_id", "contract_no", "method", "vat_percent", "cit_percent", "vat_deductible", "expense_account_id"]),
        ("cash_payment_thresholds", ["company_id", "effective_from", "amount", "legal_basis"]),
        ("tax_line_marks", ["company_id", "journal_line_id", "kind"]),
        ("deferred_schedule_entries", ["company_id", "schedule_id", "run_id", "period_end", "amount"]),
    ];

    /// <summary>
    /// Phase 55: biên bản bàn giao công trình chỉ thêm; tham số lương, mức lương chỉ được hủy hoặc ghi ngày hết hiệu lực; bảng tính lương đã xác nhận (2) chỉ được hủy (3) hoặc mở lại bản mới (1, tăng version),
    /// dòng chỉ sửa khi còn nháp (1).
    /// </summary>
    public static IEnumerable<string> NativePayrollStatements()
    {
        foreach (var t in new[] { "construction_handovers", "construction_handover_lines" })
            yield return $"CREATE TRIGGER trg_{t}_append_only BEFORE UPDATE OR DELETE ON {t} FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();";
        foreach (var t in new[] { "payroll_insurance_policies", "employee_compensations", "internal_payroll_runs" })
            yield return $"CREATE TRIGGER trg_{t}_no_delete BEFORE DELETE ON {t} FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();";
        foreach (var (t, columns) in PayrollFrozen)
            yield return $"CREATE TRIGGER trg_{t}_frozen BEFORE UPDATE ON {t} FOR EACH ROW WHEN (OLD.voided_at IS NOT NULL OR {string.Join(" OR ", columns.Select(c => $"NEW.{c} IS DISTINCT FROM OLD.{c}"))}) EXECUTE FUNCTION hak_ledger_immutable();";
        yield return "CREATE TRIGGER trg_internal_payroll_runs_frozen BEFORE UPDATE ON internal_payroll_runs FOR EACH ROW WHEN (OLD.status = 3 OR (OLD.status = 2 AND NOT (NEW.status = 3 OR (NEW.status = 1 AND NEW.version = OLD.version + 1)))) EXECUTE FUNCTION hak_ledger_immutable();";
        yield return """
            CREATE OR REPLACE FUNCTION hak_internal_payroll_lines_draft() RETURNS trigger LANGUAGE plpgsql AS $$
            DECLARE v_status integer;
            BEGIN
              SELECT status INTO v_status FROM internal_payroll_runs WHERE id = CASE WHEN TG_OP = 'INSERT' THEN NEW.run_id ELSE OLD.run_id END;
              IF v_status <> 1 THEN RAISE EXCEPTION 'LEDGER_IMMUTABLE'; END IF;
              IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
              RETURN NEW;
            END $$;
            CREATE TRIGGER trg_internal_payroll_lines_draft_only BEFORE INSERT OR UPDATE OR DELETE ON internal_payroll_lines FOR EACH ROW EXECUTE FUNCTION hak_internal_payroll_lines_draft();
            """;
    }

    public static readonly (string Table, string[] Columns)[] PayrollFrozen =
    [
        ("payroll_insurance_policies", ["effective_from", "employee_social_percent", "employee_health_percent", "employee_unemployment_percent", "employer_social_percent", "employer_health_percent", "employer_unemployment_percent",
            "employer_union_percent", "social_health_cap", "unemployment_cap", "flat_tax_percent", "flat_tax_threshold", "non_resident_tax_percent", "overtime_exemption", "legal_basis"]),
        ("employee_compensations", ["employee_id", "effective_from", "agreed_salary", "insurance_salary", "taxable_allowance", "exempt_allowance", "expense_group", "cost_object_id", "construction_project_id"]),
    ];

    /// <summary>Phase 53: kết quả đánh giá lại TSCĐ chỉ thêm.</summary>
    public static IEnumerable<string> RevaluationStatements()
    {
        yield return "CREATE TRIGGER trg_asset_revaluations_append_only BEFORE UPDATE OR DELETE ON asset_revaluations FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();";
    }

    private static readonly string[] ImprovementColumns = ["company_id", "asset_id", "date", "old_cost", "old_wear", "new_cost", "new_wear", "schedule_start", "remaining_months", "schedule_end", "remaining_units", "declining_factor", "repair_id", "document_no", "description"];
    private static readonly string[] SuspensionColumns = ["company_id", "asset_id", "from_date", "pause_depreciation", "document_no", "reason"];

    /// <summary>Phase 62 (AssetLifecycle): lần nâng cấp tăng nguyên giá chỉ được hủy một lần, nguồn của nó chỉ thêm; lần tạm dừng chỉ được ghi ngày dùng lại hoặc hủy.</summary>
    public static IEnumerable<string> AssetLifecycleStatements()
    {
        static string Changed(string[] columns) => string.Join(" OR ", columns.Select(c => $"NEW.{c} IS DISTINCT FROM OLD.{c}"));
        foreach (var t in new[] { "asset_improvements", "asset_suspensions" })
            yield return $"CREATE TRIGGER trg_{t}_no_delete BEFORE DELETE ON {t} FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();";
        yield return $"CREATE TRIGGER trg_asset_improvements_frozen BEFORE UPDATE ON asset_improvements FOR EACH ROW WHEN (OLD.voided_at IS NOT NULL OR {Changed(ImprovementColumns)}) EXECUTE FUNCTION hak_ledger_immutable();";
        yield return $"CREATE TRIGGER trg_asset_suspensions_frozen BEFORE UPDATE ON asset_suspensions FOR EACH ROW WHEN (OLD.cancelled_at IS NOT NULL OR {Changed(SuspensionColumns)}) EXECUTE FUNCTION hak_ledger_immutable();";
        yield return "CREATE TRIGGER trg_asset_improvement_sources_append_only BEFORE UPDATE OR DELETE ON asset_improvement_sources FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();";
    }

    /// <summary>Phase 52: chứng từ ghi nhận số liệu không xóa; đã chốt (2) chỉ được hủy, đã hủy (3) không sửa; dòng chỉ sửa khi còn nháp (1).</summary>
    public static IEnumerable<string> FormRecordStatements()
    {
        yield return "CREATE TRIGGER trg_form_records_no_delete BEFORE DELETE ON form_records FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();";
        yield return "CREATE TRIGGER trg_form_records_frozen BEFORE UPDATE ON form_records FOR EACH ROW WHEN (OLD.status = 3 OR (OLD.status = 2 AND (NEW.status <> 3 OR "
            + string.Join(" OR ", new[] { "form", "number", "record_date", "period_from", "period_to", "department", "partner_id", "payroll_sheet_id", "voucher_id", "values_json", "total", "confirmed_at" }.Select(c => $"NEW.{c} IS DISTINCT FROM OLD.{c}"))
            + "))) EXECUTE FUNCTION hak_ledger_immutable();";
        yield return """
            CREATE OR REPLACE FUNCTION hak_form_record_lines_draft() RETURNS trigger LANGUAGE plpgsql AS $$
            DECLARE v_status integer;
            BEGIN
              SELECT status INTO v_status FROM form_records WHERE id = CASE WHEN TG_OP = 'INSERT' THEN NEW.record_id ELSE OLD.record_id END;
              IF v_status <> 1 THEN RAISE EXCEPTION 'LEDGER_IMMUTABLE'; END IF;
              IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
              RETURN NEW;
            END $$;
            CREATE TRIGGER trg_form_record_lines_draft_only BEFORE INSERT OR UPDATE OR DELETE ON form_record_lines FOR EACH ROW EXECUTE FUNCTION hak_form_record_lines_draft();
            """;
    }

    /// <summary>Phase 37 (chuyển chế độ kế toán): số hiệu cũ chỉ thêm; hồ sơ chỉ sửa khi còn là bản nháp (1).</summary>
    public static IEnumerable<string> RegimeStatements()
    {
        yield return "CREATE TRIGGER trg_account_code_histories_append_only BEFORE UPDATE OR DELETE ON account_code_histories FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();";
        yield return "CREATE TRIGGER trg_regime_changes_no_delete BEFORE DELETE ON regime_changes FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();";
        yield return "CREATE TRIGGER trg_regime_changes_frozen BEFORE UPDATE ON regime_changes FOR EACH ROW WHEN (OLD.status <> 1) EXECUTE FUNCTION hak_ledger_immutable();";
    }

    public static IEnumerable<string> RegimeDownStatements()
    {
        yield return "DROP TRIGGER IF EXISTS trg_account_code_histories_append_only ON account_code_histories;";
        yield return "DROP TRIGGER IF EXISTS trg_regime_changes_no_delete ON regime_changes;";
        yield return "DROP TRIGGER IF EXISTS trg_regime_changes_frozen ON regime_changes;";
    }

    /// <summary>Bộ báo cáo đã chốt (Phase39): không sửa, không xóa.</summary>
    public static IEnumerable<string> ReportPackageStatements()
    {
        yield return "CREATE TRIGGER trg_report_packages_append_only BEFORE UPDATE OR DELETE ON report_packages FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();";
    }

    /// <summary>Bản phát hành báo cáo tài chính (Phase45): không sửa, không xóa; đính chính bằng bản thay thế.</summary>
    /// <summary>Bảng phân bổ chi phí mua: sau khi rời trạng thái nháp chỉ còn đổi được trạng thái (đã ghi sổ sang đã đảo); dòng nguồn và dòng nhận đứng yên.</summary>
    public static IEnumerable<string> LandedCostStatements()
    {
        yield return """
            CREATE OR REPLACE FUNCTION hak_landed_cost_frozen() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
              IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'LEDGER_IMMUTABLE'; END IF;
              IF OLD.status <> 1 AND (NEW.status <> 3 OR OLD.status <> 2 OR (to_jsonb(NEW) - 'status' - 'row_version') IS DISTINCT FROM (to_jsonb(OLD) - 'status' - 'row_version')) THEN RAISE EXCEPTION 'LEDGER_IMMUTABLE'; END IF;
              RETURN NEW;
            END $$;
            """;
        yield return "CREATE TRIGGER trg_landed_costs_frozen BEFORE UPDATE OR DELETE ON landed_costs FOR EACH ROW EXECUTE FUNCTION hak_landed_cost_frozen();";
        yield return """
            CREATE OR REPLACE FUNCTION hak_landed_cost_line_frozen() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
              IF TG_OP <> 'INSERT' AND EXISTS (SELECT 1 FROM landed_costs WHERE id = OLD.landed_cost_id AND status <> 1) THEN RAISE EXCEPTION 'LEDGER_IMMUTABLE'; END IF;
              IF TG_OP <> 'DELETE' AND EXISTS (SELECT 1 FROM landed_costs WHERE id = NEW.landed_cost_id AND status <> 1) THEN RAISE EXCEPTION 'LEDGER_IMMUTABLE'; END IF;
              IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
              RETURN NEW;
            END $$;
            """;
        foreach (var t in new[] { "landed_cost_sources", "landed_cost_targets" })
            yield return $"CREATE TRIGGER trg_{t}_frozen BEFORE INSERT OR UPDATE OR DELETE ON {t} FOR EACH ROW EXECUTE FUNCTION hak_landed_cost_line_frozen();";
    }

    /// <summary>Phụ lục thuế đã khóa: chỉ thêm, và chỉ thêm được khi hồ sơ đang ở bước soát xong hoặc đã duyệt. Dữ liệu ưu đãi, phân bổ thuế TNDN không xóa.</summary>
    public static IEnumerable<string> TaxAppendixStatements()
    {
        yield return "CREATE TRIGGER trg_tax_dossier_appendices_append_only BEFORE UPDATE OR DELETE ON tax_dossier_appendices FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();";
        yield return """
            CREATE OR REPLACE FUNCTION hak_tax_appendix_window() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
              IF NOT EXISTS (SELECT 1 FROM tax_dossiers WHERE id = NEW.dossier_id AND status IN (2, 3)) THEN RAISE EXCEPTION 'LEDGER_IMMUTABLE'; END IF;
              RETURN NEW;
            END $$;
            """;
        yield return "CREATE TRIGGER trg_tax_dossier_appendices_window BEFORE INSERT ON tax_dossier_appendices FOR EACH ROW EXECUTE FUNCTION hak_tax_appendix_window();";
        foreach (var t in new[] { "cit_incentives", "cit_allocation_units" }) yield return $"CREATE TRIGGER trg_{t}_no_delete BEFORE DELETE ON {t} FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();";
    }

    public static IEnumerable<string> ReportIssueStatements()
    {
        yield return "CREATE TRIGGER trg_report_issues_append_only BEFORE UPDATE OR DELETE ON report_issues FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();";
    }

    public static IEnumerable<string> PrintStatements()
    {
        yield return "CREATE TRIGGER trg_document_print_facts_append_only BEFORE UPDATE OR DELETE ON document_print_facts FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();";
        yield return "CREATE TRIGGER trg_print_templates_no_delete BEFORE DELETE ON print_templates FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();";
        yield return """
            CREATE OR REPLACE FUNCTION hak_print_frozen() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN RAISE EXCEPTION 'LEDGER_IMMUTABLE'; END $$;
            """;
        yield return """
            CREATE TRIGGER trg_print_templates_approved_frozen BEFORE UPDATE ON print_templates FOR EACH ROW
            WHEN (OLD.status <> 1 AND (NEW.layout_json IS DISTINCT FROM OLD.layout_json OR NEW.name IS DISTINCT FROM OLD.name OR NEW.kind IS DISTINCT FROM OLD.kind
                OR NEW.version IS DISTINCT FROM OLD.version OR NEW.effective_from IS DISTINCT FROM OLD.effective_from OR NEW.company_id IS DISTINCT FROM OLD.company_id))
            EXECUTE FUNCTION hak_print_frozen();
            """;
        yield return """
            CREATE TRIGGER trg_vouchers_print_frozen BEFORE UPDATE ON vouchers FOR EACH ROW
            WHEN (OLD.status IN (4, 5) AND (NEW.attached_count IS DISTINCT FROM OLD.attached_count OR NEW.counterparty_name IS DISTINCT FROM OLD.counterparty_name
                OR NEW.counterparty_unit IS DISTINCT FROM OLD.counterparty_unit))
            EXECUTE FUNCTION hak_print_frozen();
            """;
    }

    /// <summary>Tệp logo trên bản in (Phase42): không sửa, không xóa.</summary>
    public static IEnumerable<string> PrintLogoStatements()
    {
        yield return "CREATE TRIGGER trg_print_logos_append_only BEFORE UPDATE OR DELETE ON print_logos FOR EACH ROW EXECUTE FUNCTION hak_ledger_immutable();";
    }

    public static IEnumerable<string> PrintDownStatements()
    {
        yield return "DROP TRIGGER IF EXISTS trg_vouchers_print_frozen ON vouchers;";
        yield return "DROP TRIGGER IF EXISTS trg_document_print_facts_append_only ON document_print_facts;";
        yield return "DROP TRIGGER IF EXISTS trg_print_templates_no_delete ON print_templates;";
        yield return "DROP TRIGGER IF EXISTS trg_print_templates_approved_frozen ON print_templates;";
        yield return "DROP FUNCTION IF EXISTS hak_print_frozen();";
    }

    public static IEnumerable<string> TaxDownStatements()
    {
        foreach (var t in TaxAppendOnly) yield return $"DROP TRIGGER IF EXISTS trg_{t}_append_only ON {t};";
        foreach (var t in TaxNoDelete) yield return $"DROP TRIGGER IF EXISTS trg_{t}_no_delete ON {t};";
        yield return "DROP TRIGGER IF EXISTS trg_tax_dossiers_filed_frozen ON tax_dossiers;";
        yield return "DROP TRIGGER IF EXISTS trg_tax_dossier_lines_draft_only ON tax_dossier_lines;";
        yield return "DROP FUNCTION IF EXISTS hak_tax_dossier_frozen();";
        yield return "DROP FUNCTION IF EXISTS hak_tax_dossier_lines_draft();";
    }

    public static IEnumerable<string> EInvoiceDownStatements()
    {
        yield return "DROP TRIGGER IF EXISTS trg_einvoice_messages_append_only ON e_invoice_messages;";
        yield return "DROP TRIGGER IF EXISTS trg_einvoice_outbox_no_delete ON e_invoice_outbox;";
        yield return "DROP TRIGGER IF EXISTS trg_einvoice_documents_no_delete ON e_invoice_documents;";
        yield return "DROP TRIGGER IF EXISTS trg_einvoice_documents_issued_frozen ON e_invoice_documents;";
        yield return "DROP FUNCTION IF EXISTS hak_einvoice_issued_frozen();";
    }

    public static IEnumerable<string> DownStatements()
    {
        foreach (var t in AppendOnly) yield return $"DROP TRIGGER IF EXISTS trg_{t}_append_only ON {t};";
        foreach (var t in NoDelete) yield return $"DROP TRIGGER IF EXISTS trg_{t}_no_delete ON {t};";
        foreach (var (trg, tbl) in new[] { ("trg_vouchers_posted_frozen", "vouchers"), ("trg_voucher_lines_draft_only", "voucher_lines"),
                     ("trg_settlement_allocations_void_once", "settlement_allocations"), ("trg_bank_statement_lines_frozen", "bank_statement_lines"),
                     ("trg_reconciliation_matches_void_once", "reconciliation_matches"), ("trg_stock_valuations_void_once", "stock_valuations"),
                     ("trg_stock_measurements_supersede_once", "stock_measurements") })
            yield return $"DROP TRIGGER IF EXISTS {trg} ON {tbl};";
    }

    /// <summary>
    /// Phase69 (28/12/2026): cột tổng Nợ lưu sẵn của chứng từ. Điền số cho chứng từ cũ (tạm tắt trigger khóa sổ vì chứng từ đã đảo khóa mọi cột),
    /// rồi khóa luôn cột này khi chứng từ đã ghi sổ, như SQLite.
    /// </summary>
    public static IEnumerable<string> VoucherTotalStatements()
    {
        yield return "ALTER TABLE vouchers DISABLE TRIGGER trg_vouchers_posted_frozen;";
        yield return "UPDATE vouchers v SET total_debit_stored = COALESCE((SELECT SUM(l.amount) FROM voucher_lines l WHERE l.voucher_id = v.id AND l.side = 1), 0);";
        yield return "ALTER TABLE vouchers ENABLE TRIGGER trg_vouchers_posted_frozen;";
        yield return """
            CREATE OR REPLACE FUNCTION hak_vouchers_posted_frozen() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
              IF OLD.status IN (4, 5) AND NOT (
                   OLD.status = 4 AND NEW.status IN (4, 5)
                   AND NEW.company_id IS NOT DISTINCT FROM OLD.company_id AND NEW.number IS NOT DISTINCT FROM OLD.number
                   AND NEW.voucher_type IS NOT DISTINCT FROM OLD.voucher_type AND NEW.posting_date IS NOT DISTINCT FROM OLD.posting_date
                   AND NEW.voucher_date IS NOT DISTINCT FROM OLD.voucher_date AND NEW.description IS NOT DISTINCT FROM OLD.description
                   AND NEW.currency_code IS NOT DISTINCT FROM OLD.currency_code AND NEW.fiscal_year_id IS NOT DISTINCT FROM OLD.fiscal_year_id
                   AND NEW.posted_by IS NOT DISTINCT FROM OLD.posted_by AND NEW.posted_at IS NOT DISTINCT FROM OLD.posted_at
                   AND NEW.business_event IS NOT DISTINCT FROM OLD.business_event AND NEW.posting_rule_id IS NOT DISTINCT FROM OLD.posting_rule_id
                   AND NEW.posting_rule_version IS NOT DISTINCT FROM OLD.posting_rule_version AND NEW.main_account_id IS NOT DISTINCT FROM OLD.main_account_id
                   AND NEW.partner_id IS NOT DISTINCT FROM OLD.partner_id
                   AND NEW.total_debit_stored IS NOT DISTINCT FROM OLD.total_debit_stored) THEN
                RAISE EXCEPTION 'LEDGER_IMMUTABLE';
              END IF;
              RETURN NEW;
            END $$;
            """;
    }

    /// <summary>Trả hàm khóa sổ của chứng từ về như trước Phase69 (cột tổng bị xóa ngay sau đó).</summary>
    public static IEnumerable<string> VoucherTotalDownStatements()
    {
        yield return """
            CREATE OR REPLACE FUNCTION hak_vouchers_posted_frozen() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
              IF OLD.status IN (4, 5) AND NOT (
                   OLD.status = 4 AND NEW.status IN (4, 5)
                   AND NEW.company_id IS NOT DISTINCT FROM OLD.company_id AND NEW.number IS NOT DISTINCT FROM OLD.number
                   AND NEW.voucher_type IS NOT DISTINCT FROM OLD.voucher_type AND NEW.posting_date IS NOT DISTINCT FROM OLD.posting_date
                   AND NEW.voucher_date IS NOT DISTINCT FROM OLD.voucher_date AND NEW.description IS NOT DISTINCT FROM OLD.description
                   AND NEW.currency_code IS NOT DISTINCT FROM OLD.currency_code AND NEW.fiscal_year_id IS NOT DISTINCT FROM OLD.fiscal_year_id
                   AND NEW.posted_by IS NOT DISTINCT FROM OLD.posted_by AND NEW.posted_at IS NOT DISTINCT FROM OLD.posted_at
                   AND NEW.business_event IS NOT DISTINCT FROM OLD.business_event AND NEW.posting_rule_id IS NOT DISTINCT FROM OLD.posting_rule_id
                   AND NEW.posting_rule_version IS NOT DISTINCT FROM OLD.posting_rule_version AND NEW.main_account_id IS NOT DISTINCT FROM OLD.main_account_id
                   AND NEW.partner_id IS NOT DISTINCT FROM OLD.partner_id) THEN
                RAISE EXCEPTION 'LEDGER_IMMUTABLE';
              END IF;
              RETURN NEW;
            END $$;
            """;
    }
}
