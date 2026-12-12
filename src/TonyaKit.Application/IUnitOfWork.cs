using TonyaKit.Application.Audit;
using TonyaKit.Application.Billing;
using TonyaKit.Application.Documents;
using TonyaKit.Application.Inventory;
using TonyaKit.Application.MasterData;
using TonyaKit.Application.OrderIntake;
using TonyaKit.Application.Sales;
using TonyaKit.Domain;

namespace TonyaKit.Application;

/// <summary>
/// 作業のまとまり(1つのユースケースの中の、読み出しから保存まで)。
/// まとめて保存し、全部が通るか、何も変わらないかのどちらかになる。
/// 読み出しは、はじめの読み出しの時点にそろう(いくつもの表を読む途中に、ほかの人の保存が混ざらない)。
/// </summary>
public interface IUnitOfWork : IAsyncDisposable
{
    ISalesOrderRepository SalesOrders { get; }

    IShipmentRepository Shipments { get; }

    /// <summary>売上(出荷の確定で足すだけ)。</summary>
    ISaleRepository Sales { get; }

    /// <summary>請求書(発行と取り消しだけ。書き換えと削除は無い)。</summary>
    IInvoiceRepository Invoices { get; }

    /// <summary>入金と消込(足すだけ。書き換え・取り消し・削除は無い)。</summary>
    ICustomerPaymentRepository CustomerPayments { get; }

    ICompanySettingsRepository CompanySettings { get; }

    /// <summary>在庫(数を動かすと、同じ数の受け払いが足される)。</summary>
    IStockRepository Stock { get; }

    /// <summary>保存した書類(足すだけ。消す操作は無い)。</summary>
    IStoredDocumentRepository StoredDocuments { get; }

    /// <summary>注文書の取り込み(読み取り済み → 確定 の1回だけ書き換える)。</summary>
    IOrderIntakeRepository OrderIntakes { get; }

    /// <summary>呼び名の表(得意先の書き方 → 自社の商品)。</summary>
    ICustomerProductAliasRepository CustomerProductAliases { get; }

    /// <summary>監査の記録。業務の変更と同じ保存で書く。</summary>
    IAuditLogRepository AuditLogs { get; }

    /// <summary>
    /// 変更をまとめて保存する。
    /// 読み出してから保存するまでに、ほかの人が同じ伝票を更新していたら、
    /// 何も保存せずに失敗(<see cref="ApplicationErrors.Conflict"/>)を返す(楽観的な制御)。
    /// </summary>
    Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default);
}

/// <summary>作業のまとまりを始める口。</summary>
public interface IUnitOfWorkFactory
{
    /// <summary>作業のまとまりを始める。使い終わったら DisposeAsync する。</summary>
    IUnitOfWork Begin();
}
