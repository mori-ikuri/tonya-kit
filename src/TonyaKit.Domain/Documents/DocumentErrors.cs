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

    /// <summary>
    /// ファイル名に、使えない文字がある(<see cref="StoredDocumentVersion.HasInvalidFileNameCharacter"/>)。
    /// 書類の差し替えと、注文書の取り込みで、同じ文を出す。
    /// </summary>
    public static readonly Error FileNameHasInvalidCharacter =
        new(
            "stored_document.file_name_has_invalid_character",
            "ファイル名に、使えない文字(改行・タブなどの制御文字や、文字の向きを変える文字)があります。ファイル名を変えてから、選び直してください。");

    public static readonly Error ContentTypeRequired =
        new("stored_document.content_type_required", "ファイルの中身の型(例:application/pdf)が要ります。");

    public static readonly Error ContentTypeTooLong =
        new("stored_document.content_type_too_long", $"中身の型は{StoredDocumentVersion.ContentTypeMaxLength}文字までです。");

    public static readonly Error EmptyContent =
        new("stored_document.empty_content", "中身が空のファイルは、保存できません。");

    public static readonly Error ContentTooLarge =
        new("stored_document.content_too_large", $"ファイルが大きすぎます({StoredDocumentVersion.MaxContentLength / 1024 / 1024}MBまで)。");

    /// <summary>
    /// 受け取る書類(注文書・仕入先の請求書)の中身が、PDF でも画像(PNG・JPEG)でもない(中身の頭のバイトで決める。<see cref="DocumentContentType"/>)。
    /// 書類の差し替えと、注文書の取り込みで、同じ文を出す。
    /// </summary>
    public static readonly Error UnsupportedContentType =
        new("stored_document.unsupported_content_type", "PDFか画像(PNG・JPEG)を選んでください。");

    public static readonly Error ReplaceReasonRequired =
        new("stored_document.replace_reason_required", "差し替えの理由を入れてください。");

    public static readonly Error ReplaceReasonTooLong =
        new(
            "stored_document.replace_reason_too_long",
            $"差し替えの理由は{StoredDocumentVersion.ReplaceReasonMaxLength}文字までです。");

    public static readonly Error ReplaceReasonHasLineBreak =
        new("stored_document.replace_reason_has_line_break", "差し替えの理由は、改行を入れずに1行で書いてください。");
}
