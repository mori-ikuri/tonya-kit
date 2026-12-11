namespace TonyaKit.Domain.Documents;

/// <summary>書類の保存の決まりに反したときの失敗。</summary>
public static class DocumentErrors
{
    public static readonly Error InvalidDocumentType =
        new("stored_document.invalid_document_type", "書類の種類を選んでください。");

    public static readonly Error TransactionDateRequired =
        new("stored_document.transaction_date_required", "取引の年月日を入れてください。");

    public static readonly Error InvalidAmount =
        new("stored_document.invalid_amount", "金額は、円の整数で入れてください(12桁まで)。");

    public static readonly Error CounterpartyRequired =
        new("stored_document.counterparty_required", "取引先を入れてください。");

    public static readonly Error CounterpartyTooLong =
        new("stored_document.counterparty_too_long", $"取引先は{StoredDocumentVersion.CounterpartyNameMaxLength}文字までです。");

    public static readonly Error FileNameRequired =
        new("stored_document.file_name_required", "ファイル名が要ります。");

    public static readonly Error FileNameTooLong =
        new("stored_document.file_name_too_long", $"ファイル名は{StoredDocumentVersion.FileNameMaxLength}文字までです。");

    public static readonly Error ContentTypeRequired =
        new("stored_document.content_type_required", "ファイルの中身の型(例:application/pdf)が要ります。");

    public static readonly Error ContentTypeTooLong =
        new("stored_document.content_type_too_long", $"中身の型は{StoredDocumentVersion.ContentTypeMaxLength}文字までです。");

    public static readonly Error EmptyContent =
        new("stored_document.empty_content", "中身が空のファイルは、保存できません。");

    public static readonly Error ContentTooLarge =
        new("stored_document.content_too_large", $"ファイルが大きすぎます({StoredDocumentVersion.MaxContentLength / 1024 / 1024}MBまで)。");

    public static readonly Error ReplaceReasonRequired =
        new("stored_document.replace_reason_required", "差し替えの理由を入れてください。");

    public static readonly Error ReplaceReasonTooLong =
        new(
            "stored_document.replace_reason_too_long",
            $"差し替えの理由は{StoredDocumentVersion.ReplaceReasonMaxLength}文字までです。");

    public static readonly Error ReplaceReasonHasLineBreak =
        new("stored_document.replace_reason_has_line_break", "差し替えの理由は、改行を入れずに1行で書いてください。");
}
