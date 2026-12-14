using TonyaKit.Domain.Audit;

namespace TonyaKit.Domain.Billing;

/// <summary>
/// 入金(得意先から受け取ったお金)と、その消込(請求書に当てた額)。docs/03-business.md の「入金と消込」。
/// 扱う形:全額・一部だけ・まとめて(いくつもの請求書に当てる)・振込手数料が差し引かれている・多く入った(次回に回す)。
/// 消し込む額の合計と、入金額(と繰り越しを使った額)の差は、手数料・値引き・繰り越しのどれか1つとして記録する:
/// 消し込む額の合計 = 入金額 + 繰り越しを使った額 + (手数料か値引きの額) − (繰り越しの額)。
/// 入金は、書き換えも取り消しもしない(足すだけ。DBの側でも断る)。
/// 得意先ごとの連番(<see cref="CustomerSequence"/>)を持ち、同じ得意先の入金の登録が重なったときのぶつかりを、その連番で見つける。
/// </summary>
public sealed class CustomerPayment
{
    /// <summary>金額の上限(12桁)。入金額・繰り越しを使った額・差額・消し込む額の、どれも。</summary>
    public const decimal MaxAmount = 999_999_999_999m;

    private readonly List<PaymentApplication> _applications = [];

    // 保存の仕組みが読み出すときに使う
    private CustomerPayment()
    {
        Number = null!;
        RecordedByName = null!;
    }

    private CustomerPayment(Guid id, string number, int customerSequence, CustomerPaymentInput input)
    {
        Id = id;
        Number = number;
        CustomerId = input.CustomerId;
        CustomerSequence = customerSequence;
        ReceivedOn = input.ReceivedOn;
        ReceivedAmount = input.ReceivedAmount;
        CarryForwardUsed = input.CarryForwardUsed;
        DifferenceKind = input.DifferenceKind;
        DifferenceAmount = input.DifferenceAmount;
        RecordedAt = input.RecordedAt.ToUniversalTime();
        RecordedByUserId = input.RecordedByUserId;
        RecordedByName = input.RecordedByName;
    }

    public Guid Id { get; private set; }

    /// <summary>入金の番号(例:CP-2701-0001)。年月は、入金日ではなく、登録した日の年月(ほかの伝票と同じく、今日の年月)。</summary>
    public string Number { get; private set; }

    public Guid CustomerId { get; private set; }

    /// <summary>
    /// 得意先ごとの入金の連番(1から)。同じ得意先の入金を、2人が同じ時に登録すると、同じ連番になり、DBの一意の索引があとの人を断る。
    /// 画面は、開いたときの最後の連番を渡し、いまの最後の連番と違えば「ぶつかった」になる。
    /// </summary>
    public int CustomerSequence { get; private set; }

    /// <summary>入金日(日本時間の日付。今日より後にはできない)。</summary>
    public DateOnly ReceivedOn { get; private set; }

    /// <summary>入金額(円の整数。0以上)。振込手数料が差し引かれていれば、差し引かれたあとの額(実際に入った額)。</summary>
    public decimal ReceivedAmount { get; private set; }

    /// <summary>繰り越しを使った額(前の入金で次回に回した額のうち、この入金で請求書に当てた額。0以上)。</summary>
    public decimal CarryForwardUsed { get; private set; }

    /// <summary>差額の種類(差額が無ければ null)。</summary>
    public PaymentDifferenceKind? DifferenceKind { get; private set; }

    /// <summary>差額(種類があれば1以上、無ければ0)。</summary>
    public decimal DifferenceAmount { get; private set; }

    /// <summary>
    /// 消込の行(請求書の Id の順)。DBからは別の表として読むので、読んだ順は、DBの読み方しだいになる。
    /// 登録した時と読み直した時で、並び(監査の記録の中身など)が揺れないように、請求書の Id の順にそろえて返す
    /// (時刻順の UUID(版7)なので、発行した順。<see cref="Invoice.Sales"/> と同じ考え)。
    /// </summary>
    public IReadOnlyList<PaymentApplication> Applications => _applications.OrderBy(application => application.InvoiceId).ToList();

    /// <summary>登録した時刻(UTC)。</summary>
    public DateTimeOffset RecordedAt { get; private set; }

    /// <summary>登録した人(利用者の Id)。</summary>
    public Guid RecordedByUserId { get; private set; }

    /// <summary>登録した人(そのときの名前)。</summary>
    public string RecordedByName { get; private set; }

    /// <summary>消し込んだ額の合計。</summary>
    public decimal AppliedAmount => _applications.Sum(application => application.Amount);

    /// <summary>
    /// 入金を登録する。得意先ごとの連番は、得意先の最後の連番の次。
    /// 決まりに反していれば、失敗を返す:
    /// ・入金日が無い・今日(登録した時刻の、日本時間の日付)より後。
    /// ・金額が、0以上の円の整数でない・上限(<see cref="MaxAmount"/>)を超える。入金額 + 繰り越しを使った額 が0。
    /// ・繰り越しを使った額が、繰り越しの残りを超える。
    /// ・差額の種類があるのに額が0・種類が無いのに額がある。
    /// ・消込の行が無い・同じ請求書が2回ある・当てる額が1円以上の円の整数でない・その得意先の発行済みの請求書でない・請求書の残りを超える。
    /// ・消し込む額の合計が、入金額 + 繰り越しを使った額 + (手数料か値引き) − (繰り越し) と合わない。
    /// 渡し方のまちがい(得意先の無い入金・ほかの得意先の売掛のいま・登録した人の名前が無い)は、例外にする。
    /// </summary>
    /// <param name="id">入金の Id。</param>
    /// <param name="number">入金の番号(CP)。</param>
    /// <param name="input">画面の中身と、登録した人と時刻。</param>
    /// <param name="state">得意先の売掛のいま(最後の連番・繰り越しの残り・消込の行の請求書の残り)。</param>
    public static Result<CustomerPayment> Register(Guid id, string number, CustomerPaymentInput input, ReceivableState state)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(state);
        EnsureWellFormed(input, state);

        var checkedInput = Check(input, state);
        if (checkedInput.IsFailure)
        {
            return checkedInput.Error;
        }

        var payment = new CustomerPayment(id, number, state.LastSequence + 1, input);
        foreach (var application in input.Applications)
        {
            payment._applications.Add(new PaymentApplication(application.InvoiceId, application.Amount));
        }

        return payment;
    }

    /// <summary>
    /// 入金を登録できるかを確かめる(<see cref="Register"/> と同じ決まり)。伝票の番号を採る前に確かめるために使う。
    /// </summary>
    public static Result Validate(CustomerPaymentInput input, ReceivableState state)
    {
        var registered = Register(Guid.Empty, "(番号を採る前)", input, state);
        return registered.IsSuccess ? Result.Success() : registered.Error;
    }

    private static Result Check(CustomerPaymentInput input, ReceivableState state)
    {
        if (input.ReceivedOn == default)
        {
            return PaymentErrors.ReceivedOnRequired;
        }

        if (input.ReceivedOn > JapanCalendar.DateOf(input.RecordedAt))
        {
            return PaymentErrors.ReceivedOnInFuture;
        }

        if (!IsAmount(input.ReceivedAmount) || !IsAmount(input.CarryForwardUsed))
        {
            return PaymentErrors.InvalidAmount;
        }

        if (input.ReceivedAmount + input.CarryForwardUsed == 0)
        {
            return PaymentErrors.NothingReceived;
        }

        if (input.CarryForwardUsed > 0 && input.CarryForwardUsed > state.CarryForwardBalance)
        {
            return PaymentErrors.CarryForwardUsedExceedsBalance;
        }

        var difference = CheckDifference(input);
        if (difference.IsFailure)
        {
            return difference.Error;
        }

        var applications = CheckApplications(input.Applications, state);
        if (applications.IsFailure)
        {
            return applications.Error;
        }

        // 消し込む額の合計 = 入金額 + 繰り越しを使った額 + (手数料か値引きの額) − (繰り越しの額)
        var applied = input.Applications.Sum(application => application.Amount);
        if (applied != input.ReceivedAmount + input.CarryForwardUsed + SignedDifference(input))
        {
            return PaymentErrors.DifferenceMismatch;
        }

        return Result.Success();
    }

    /// <summary>差額は、種類があれば1以上、無ければ0。</summary>
    private static Result CheckDifference(CustomerPaymentInput input)
    {
        if (input.DifferenceKind is { } kind && !Enum.IsDefined(kind))
        {
            return PaymentErrors.InvalidDifferenceKind;
        }

        if (!IsAmount(input.DifferenceAmount))
        {
            return PaymentErrors.InvalidAmount;
        }

        if (input.DifferenceKind is not null && input.DifferenceAmount == 0)
        {
            return PaymentErrors.DifferenceAmountRequired;
        }

        if (input.DifferenceKind is null && input.DifferenceAmount != 0)
        {
            return PaymentErrors.DifferenceKindRequired;
        }

        return Result.Success();
    }

    /// <summary>消込の行は1行以上。同じ請求書は1回まで。当てる額は1以上で、その得意先の発行済みの請求書の残り以下。</summary>
    private static Result CheckApplications(IReadOnlyList<PaymentApplicationInput> applications, ReceivableState state)
    {
        if (applications.Count == 0)
        {
            return PaymentErrors.NoApplications;
        }

        if (applications.Select(application => application.InvoiceId).Distinct().Count() != applications.Count)
        {
            return PaymentErrors.DuplicateInvoice;
        }

        foreach (var application in applications)
        {
            if (application.Amount < 1 || !IsAmount(application.Amount))
            {
                return PaymentErrors.InvalidApplicationAmount;
            }

            if (!state.OpenAmounts.TryGetValue(application.InvoiceId, out var openAmount))
            {
                return PaymentErrors.InvoiceNotOpen;
            }

            if (application.Amount > openAmount)
            {
                return PaymentErrors.ApplicationExceedsOpenAmount;
            }
        }

        return Result.Success();
    }

    /// <summary>消し込む額の合計に足す差額:手数料と値引きはプラス(受け取らずに消す)、繰り越しはマイナス(当てずに残す)。</summary>
    private static decimal SignedDifference(CustomerPaymentInput input) => input.DifferenceKind switch
    {
        PaymentDifferenceKind.Fee or PaymentDifferenceKind.Discount => input.DifferenceAmount,
        PaymentDifferenceKind.CarryForward => -input.DifferenceAmount,
        _ => 0m,
    };

    /// <summary>0以上・上限以下の、円の整数か。</summary>
    private static bool IsAmount(decimal value) =>
        value >= 0 && value <= MaxAmount && value == decimal.Truncate(value);

    /// <summary>渡し方のまちがい(呼ぶ側のプログラムのまちがい)を、例外にする。</summary>
    private static void EnsureWellFormed(CustomerPaymentInput input, ReceivableState state)
    {
        ArgumentNullException.ThrowIfNull(input.Applications);
        ArgumentNullException.ThrowIfNull(state.OpenAmounts);
        if (input.CustomerId == Guid.Empty)
        {
            throw new ArgumentException("入金の得意先が空です。", nameof(input));
        }

        if (state.CustomerId != input.CustomerId)
        {
            throw new ArgumentException("売掛のいまが、入金の得意先のものではありません。", nameof(state));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(state.LastSequence);
        ArgumentException.ThrowIfNullOrWhiteSpace(input.RecordedByName);
        if (input.RecordedByName.Length > AuditLog.ActorNameMaxLength)
        {
            throw new ArgumentException($"登録した人の名前は{AuditLog.ActorNameMaxLength}文字までです。", nameof(input));
        }
    }
}

/// <summary>入金を登録するときに渡すもの(画面の中身と、登録した人と時刻)。</summary>
/// <param name="DifferenceKind">差額の種類(差額が無ければ null)。</param>
/// <param name="DifferenceAmount">差額(種類があれば1以上、無ければ0)。</param>
/// <param name="RecordedAt">登録した時刻。入金日が今日より後かは、この時刻の日本時間の日付と比べる。</param>
public sealed record CustomerPaymentInput(
    Guid CustomerId,
    DateOnly ReceivedOn,
    decimal ReceivedAmount,
    decimal CarryForwardUsed,
    PaymentDifferenceKind? DifferenceKind,
    decimal DifferenceAmount,
    IReadOnlyList<PaymentApplicationInput> Applications,
    DateTimeOffset RecordedAt,
    Guid RecordedByUserId,
    string RecordedByName);

/// <summary>消込の行の入力(請求書と、当てる額)。</summary>
public readonly record struct PaymentApplicationInput(Guid InvoiceId, decimal Amount);

/// <summary>
/// 入金を登録するときの、得意先の売掛のいま(消込の行と、繰り越しを使う額を確かめるため)。
/// OpenAmounts は、その得意先の発行済みの請求書の残り(請求書の Id ごと。消込の行の請求書の分だけでよい)。
/// ほかの得意先の請求書・取り消した請求書・無い請求書は入れない(入っていない請求書には、消し込めない)。
/// LastSequence は、その得意先の最後の入金の連番(まだ無ければ 0)。
/// </summary>
public sealed record ReceivableState(
    Guid CustomerId,
    int LastSequence,
    decimal CarryForwardBalance,
    IReadOnlyDictionary<Guid, decimal> OpenAmounts);
