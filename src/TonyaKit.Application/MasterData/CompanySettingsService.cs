using TonyaKit.Application.Audit;
using TonyaKit.Domain;
using TonyaKit.Domain.Audit;
using TonyaKit.Domain.Auth;
using TonyaKit.Domain.MasterData;

namespace TonyaKit.Application.MasterData;

/// <summary>会社の設定のユースケース(事務のアプリの「会社の設定」の画面が使う)。管理者だけが変えられる。</summary>
public sealed class CompanySettingsService(
    IUnitOfWorkFactory unitOfWorkFactory,
    IMasterDataQueries queries,
    TimeProvider clock)
{
    /// <summary>会社の設定の中身と、読み出したときの版。まだ無ければ null。</summary>
    public Task<CompanySettingsDetail?> FindAsync(CancellationToken cancellationToken = default) =>
        queries.FindCompanySettingsAsync(cancellationToken);

    /// <summary>
    /// 会社の設定を保存する。管理者だけができる。
    /// 画面を開いたときの版(update.Version)から変わっていたら、何も変えずに「ぶつかった」を返す。
    /// まだ会社の設定が無いとき(開発の環境のほかで、初めて保存するとき)は、版なしで送ると、作る。
    /// 2人が同じ時に初めて保存したときは、DBの決まり(会社の設定は1行だけ)が、あとの人の保存を断り、「ぶつかった」を返す。
    /// 保存は、監査の記録(前と後)といっしょに行う。
    /// </summary>
    public async Task<Result<CompanySettingsSaved>> SaveAsync(
        CompanySettingsUpdate update, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        ArgumentNullException.ThrowIfNull(actor);

        // 画面でも管理者だけに開かせているが、ユースケースでも確かめる
        if (!actor.IsInRole(UserRole.Admin))
        {
            return ApplicationErrors.AdminOnly;
        }

        await using var unitOfWork = unitOfWorkFactory.Begin();

        var input = new CompanySettingsInput(
            update.CompanyName, update.Address, update.Phone, update.RegistrationNumber, update.RoundingMode);

        var now = clock.GetUtcNow();
        var settings = await unitOfWork.CompanySettings.FindAsync(cancellationToken);
        CompanySettingsSnapshot? before = null;
        if (settings is null)
        {
            // 版を持っている画面は、会社の設定があるときに開いたもの。無くなることはないので、ぶつかったものとして扱う
            if (update.Version is not null)
            {
                return ApplicationErrors.Conflict;
            }

            var created = CompanySettings.Create(Guid.CreateVersion7(now), input);
            if (created.IsFailure)
            {
                return created.Error;
            }

            settings = created.Value;
            unitOfWork.CompanySettings.Add(settings);
        }
        else
        {
            // 何かを変える前、入力を確かめる前に、画面を開いてからの間に、ほかの人が更新していないかを確かめる。
            // 版なしの画面は、会社の設定が無いときに開いたもの。その間に、ほかの人が作っている
            if (update.Version is null || unitOfWork.CompanySettings.VersionOf(settings) != update.Version)
            {
                return ApplicationErrors.Conflict;
            }

            before = CompanySettingsSnapshot.Of(settings);
            var updated = settings.Update(input);
            if (updated.IsFailure)
            {
                return updated.Error;
            }
        }

        // 会社の設定と、監査の記録を、1回で保存する(全部通るか、何も変わらないか)
        unitOfWork.AuditLogs.Record(
            actor,
            now,
            new AuditTarget(AuditTargetType.CompanySettings, settings.Id, null),
            before is null ? AuditAction.Create : AuditAction.Update,
            before,
            CompanySettingsSnapshot.Of(settings));

        var saved = await unitOfWork.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        return new CompanySettingsSaved(unitOfWork.CompanySettings.VersionOf(settings));
    }
}

/// <summary>監査の記録に残す、会社の設定の中身。</summary>
internal sealed record CompanySettingsSnapshot(
    string CompanyName,
    string? Address,
    string? Phone,
    string? RegistrationNumber,
    RoundingMode RoundingMode)
{
    public static CompanySettingsSnapshot Of(CompanySettings settings) => new(
        settings.CompanyName, settings.Address, settings.Phone, settings.RegistrationNumber, settings.RoundingMode);
}
