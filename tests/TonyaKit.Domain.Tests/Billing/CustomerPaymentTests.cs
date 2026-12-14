using System.Globalization;
using TonyaKit.Domain.Billing;

namespace TonyaKit.Domain.Tests.Billing;

/// <summary>
/// 入金と消込(docs/03-business.md の「入金と消込」)。
/// 扱う形:全額・一部だけ・まとめて・振込手数料が差し引かれている・多く入った(次回に回す)。値引きと、繰り越しを使う形も。
/// 消し込む額の合計 = 入金額 + 繰り越しを使った額 + (手数料か値引きの額) − (繰り越しの額)。
/// 見本:得意先の発行済みの請求書 A(残り 10,000円)と B(残り 5,500円)。今日は 2027/01/29(日本時間)。
/// </summary>
public class CustomerPaymentTests
{
    private static readonly Guid CustomerId = Guid.CreateVersion7();
    private static readonly Guid InvoiceA = Guid.CreateVersion7();
    private static readonly Guid InvoiceB = Guid.CreateVersion7();
    private static readonly Guid ClerkId = Guid.CreateVersion7();
    private static readonly DateOnly January29 = new(2027, 1, 29);

    /// <summary>登録した時刻(日本時間の 1/29 の朝)。</summary>
    private static readonly DateTimeOffset RecordedAt = new(2027, 1, 29, 10, 0, 0, TimeSpan.FromHours(9));

    private static readonly Dictionary<Guid, decimal> OpenAmounts = new()
    {
        [InvoiceA] = 10_000m,
        [InvoiceB] = 5_500m,
    };

    [Fact(DisplayName = "全額:請求書の残りと同じ額が入ると、差額なしで、その額を消し込む。番号・得意先・連番・入金日・登録した人と時刻を持つ")]
    public void Full_payment_applies_the_whole_amount()
    {
        var id = Guid.CreateVersion7();

        var payment = CustomerPayment.Register(id, "CP-2701-0001", Input(10_000m, (InvoiceA, 10_000m)), State()).Value;

        Assert.Equal((id, "CP-2701-0001", CustomerId, 1), (payment.Id, payment.Number, payment.CustomerId, payment.CustomerSequence));
        Assert.Equal(January29, payment.ReceivedOn);
        Assert.Equal((10_000m, 0m), (payment.ReceivedAmount, payment.CarryForwardUsed));
        Assert.Equal(((PaymentDifferenceKind?)null, 0m), (payment.DifferenceKind, payment.DifferenceAmount));
        Assert.Equal([(InvoiceA, 10_000m)], Describe(payment));
        Assert.Equal(10_000m, payment.AppliedAmount);
        Assert.Equal((ClerkId, "経理(見本)"), (payment.RecordedByUserId, payment.RecordedByName));

        // 時刻は UTC で持つ
        Assert.Equal(new DateTimeOffset(2027, 1, 29, 1, 0, 0, TimeSpan.Zero), payment.RecordedAt);
        Assert.Equal(TimeSpan.Zero, payment.RecordedAt.Offset);
    }

    [Fact(DisplayName = "一部だけ:残りより少ない額を消し込むと、差額なしで、残りが減る")]
    public void Partial_payment_leaves_the_rest_open()
    {
        var payment = CustomerPayment.Register(
            Guid.CreateVersion7(), "CP-2701-0001", Input(4_000m, (InvoiceA, 4_000m)), State()).Value;

        Assert.Equal([(InvoiceA, 4_000m)], Describe(payment));
        Assert.Null(payment.DifferenceKind);
        Assert.Equal(6_000m, ReceivableRule.OpenAmount(10_000m, payment.AppliedAmount));
    }

    [Fact(DisplayName = "まとめて:1件の入金を、いくつもの請求書に消し込む。消込の行は、請求書の Id の順に並ぶ")]
    public void One_payment_can_settle_several_invoices()
    {
        // わざと、請求書の Id の逆の順に入れる
        var (first, second) = InvoiceA.CompareTo(InvoiceB) < 0 ? (InvoiceA, InvoiceB) : (InvoiceB, InvoiceA);
        var input = Input(15_500m, (second, OpenAmounts[second]), (first, OpenAmounts[first]));

        var payment = CustomerPayment.Register(Guid.CreateVersion7(), "CP-2701-0001", input, State()).Value;

        Assert.Equal([(first, OpenAmounts[first]), (second, OpenAmounts[second])], Describe(payment));
        Assert.Equal(15_500m, payment.AppliedAmount);
    }

    [Fact(DisplayName = "手数料:振込手数料 660円が差し引かれた入金を、請求書の残りの全部に消し込み、差額 660円を手数料として記録する(S13 の形)")]
    public void Transfer_fee_is_recorded_as_the_difference()
    {
        var input = Input(9_340m, (InvoiceA, 10_000m)) with { DifferenceKind = PaymentDifferenceKind.Fee, DifferenceAmount = 660m };

        var payment = CustomerPayment.Register(Guid.CreateVersion7(), "CP-2701-0001", input, State()).Value;

        Assert.Equal((9_340m, PaymentDifferenceKind.Fee, 660m), (payment.ReceivedAmount, payment.DifferenceKind, payment.DifferenceAmount));
        Assert.Equal([(InvoiceA, 10_000m)], Describe(payment));
        Assert.Equal(0m, ReceivableRule.OpenAmount(10_000m, payment.AppliedAmount));
    }

    [Fact(DisplayName = "値引き:少ない分を値引きとして受け、請求書の残りの全部に消し込む")]
    public void Discount_is_recorded_as_the_difference()
    {
        var input = Input(9_900m, (InvoiceA, 10_000m)) with { DifferenceKind = PaymentDifferenceKind.Discount, DifferenceAmount = 100m };

        var payment = CustomerPayment.Register(Guid.CreateVersion7(), "CP-2701-0001", input, State()).Value;

        Assert.Equal((PaymentDifferenceKind.Discount, 100m), (payment.DifferenceKind, payment.DifferenceAmount));
        Assert.Equal(10_000m, payment.AppliedAmount);
    }

    [Fact(DisplayName = "多く入った:請求書の残りより多い分を、繰り越し(次回に回す)として記録する")]
    public void Overpayment_is_carried_forward()
    {
        var input = Input(12_000m, (InvoiceA, 10_000m)) with
        {
            DifferenceKind = PaymentDifferenceKind.CarryForward,
            DifferenceAmount = 2_000m,
        };

        var payment = CustomerPayment.Register(Guid.CreateVersion7(), "CP-2701-0001", input, State()).Value;

        Assert.Equal((12_000m, PaymentDifferenceKind.CarryForward, 2_000m), (payment.ReceivedAmount, payment.DifferenceKind, payment.DifferenceAmount));
        Assert.Equal(10_000m, payment.AppliedAmount);
        Assert.Equal(2_000m, ReceivableRule.CarryForwardBalance(payment.DifferenceAmount, 0m, 0m));
    }

    [Fact(DisplayName = "繰り越しを使う:前に繰り越した額を、入金といっしょに(入金なしでも)請求書に当てる。連番は、得意先の最後の連番の次")]
    public void Carried_forward_amount_can_be_used()
    {
        var withMoney = Input(3_500m, (InvoiceB, 5_500m)) with { CarryForwardUsed = 2_000m };
        var withoutMoney = Input(0m, (InvoiceA, 2_000m)) with { CarryForwardUsed = 2_000m };

        var first = CustomerPayment.Register(Guid.CreateVersion7(), "CP-2701-0004", withMoney, State(2_000m, lastSequence: 3)).Value;
        var second = CustomerPayment.Register(Guid.CreateVersion7(), "CP-2701-0004", withoutMoney, State(2_000m, lastSequence: 3)).Value;

        Assert.Equal((3_500m, 2_000m, 5_500m, 4), (first.ReceivedAmount, first.CarryForwardUsed, first.AppliedAmount, first.CustomerSequence));
        Assert.Equal((0m, 2_000m, 2_000m), (second.ReceivedAmount, second.CarryForwardUsed, second.AppliedAmount));
    }

    [Fact(DisplayName = "入金日は今日(登録した時刻の、日本時間の日付)まで。日本時間で日付が変わった直後も、その日の入金を登録できる")]
    public void Received_on_can_be_today_in_japan_time()
    {
        // UTC では 1/28 だが、日本時間では 1/29 の 0:30
        var input = Input(10_000m, (InvoiceA, 10_000m)) with { RecordedAt = new DateTimeOffset(2027, 1, 28, 15, 30, 0, TimeSpan.Zero) };

        Assert.True(CustomerPayment.Register(Guid.CreateVersion7(), "CP-2701-0001", input, State()).IsSuccess);
        Assert.Equal(
            PaymentErrors.ReceivedOnInFuture,
            CustomerPayment.Register(
                Guid.CreateVersion7(), "CP-2701-0001", input with { ReceivedOn = January29.AddDays(1) }, State()).Error);
    }

    public static TheoryData<string, CustomerPaymentInput, Error> InvalidInputs => new()
    {
        { "残りより多く消し込む", Input(10_001m, (InvoiceA, 10_001m)), PaymentErrors.ApplicationExceedsOpenAmount },
        { "差額の式が合わない(差額なしで足りない)", Input(9_000m, (InvoiceA, 10_000m)), PaymentErrors.DifferenceMismatch },
        {
            "差額の式が合わない(手数料の額が違う)",
            Input(9_000m, (InvoiceA, 10_000m)) with { DifferenceKind = PaymentDifferenceKind.Fee, DifferenceAmount = 660m },
            PaymentErrors.DifferenceMismatch
        },
        {
            "差額の式が合わない(多く入った分を、手数料にした)",
            Input(12_000m, (InvoiceA, 10_000m)) with { DifferenceKind = PaymentDifferenceKind.Fee, DifferenceAmount = 2_000m },
            PaymentErrors.DifferenceMismatch
        },
        {
            "差額の式が合わない(足りない分を、繰り越しにした)",
            Input(9_340m, (InvoiceA, 10_000m)) with { DifferenceKind = PaymentDifferenceKind.CarryForward, DifferenceAmount = 660m },
            PaymentErrors.DifferenceMismatch
        },
        { "同じ請求書を2回", Input(10_000m, (InvoiceA, 5_000m), (InvoiceA, 5_000m)), PaymentErrors.DuplicateInvoice },
        {
            "入金額と繰り越しを使った額の和が0",
            Input(0m, (InvoiceA, 10_000m)) with { DifferenceKind = PaymentDifferenceKind.Discount, DifferenceAmount = 10_000m },
            PaymentErrors.NothingReceived
        },
        {
            "差額の種類があるのに額が0",
            Input(10_000m, (InvoiceA, 10_000m)) with { DifferenceKind = PaymentDifferenceKind.Fee },
            PaymentErrors.DifferenceAmountRequired
        },
        { "差額の額があるのに種類が無い", Input(9_340m, (InvoiceA, 10_000m)) with { DifferenceAmount = 660m }, PaymentErrors.DifferenceKindRequired },
        {
            "差額の種類が、決まった3つのどれでもない",
            Input(9_340m, (InvoiceA, 10_000m)) with { DifferenceKind = (PaymentDifferenceKind)99, DifferenceAmount = 660m },
            PaymentErrors.InvalidDifferenceKind
        },
        { "未来の入金日", Input(10_000m, (InvoiceA, 10_000m)) with { ReceivedOn = new DateOnly(2027, 1, 30) }, PaymentErrors.ReceivedOnInFuture },
        { "入金日が無い", Input(10_000m, (InvoiceA, 10_000m)) with { ReceivedOn = default }, PaymentErrors.ReceivedOnRequired },
        { "入金額が上限を超える", Input(1_000_000_000_000m, (InvoiceA, 10_000m)), PaymentErrors.InvalidAmount },
        {
            "繰り越しを使った額が上限を超える",
            Input(0m, (InvoiceA, 10_000m)) with { CarryForwardUsed = 1_000_000_000_000m },
            PaymentErrors.InvalidAmount
        },
        {
            "差額が上限を超える",
            Input(10_000m, (InvoiceA, 10_000m)) with { DifferenceKind = PaymentDifferenceKind.CarryForward, DifferenceAmount = 1_000_000_000_000m },
            PaymentErrors.InvalidAmount
        },
        { "消し込む額が上限を超える", Input(10_000m, (InvoiceA, 1_000_000_000_000m)), PaymentErrors.InvalidApplicationAmount },
        { "入金額がマイナス", Input(-1m, (InvoiceA, 10_000m)), PaymentErrors.InvalidAmount },
        { "入金額が円の整数でない", Input(9_999.5m, (InvoiceA, 10_000m)), PaymentErrors.InvalidAmount },
        {
            "差額が円の整数でない",
            Input(9_340m, (InvoiceA, 10_000m)) with { DifferenceKind = PaymentDifferenceKind.Fee, DifferenceAmount = 659.5m },
            PaymentErrors.InvalidAmount
        },
        { "消込の行が無い", Input(10_000m), PaymentErrors.NoApplications },
        { "消し込む額が0", Input(10_000m, (InvoiceA, 0m), (InvoiceB, 10_000m)), PaymentErrors.InvalidApplicationAmount },
        { "消し込む額が円の整数でない", Input(10_000m, (InvoiceA, 9_999.5m)), PaymentErrors.InvalidApplicationAmount },
        { "その得意先の発行済みの請求書ではない", Input(10_000m, (Guid.CreateVersion7(), 10_000m)), PaymentErrors.InvoiceNotOpen },
        {
            "繰り越しの残り(0円)より多く使う",
            Input(0m, (InvoiceA, 1m)) with { CarryForwardUsed = 1m },
            PaymentErrors.CarryForwardUsedExceedsBalance
        },
    };

    [Theory(DisplayName = "決まりに反する入金は、理由つきの失敗になる(番号を採る前の確かめも、同じ失敗になる)")]
    [MemberData(nameof(InvalidInputs))]
    public void Invalid_payment_is_rejected_with_a_reason(string reason, CustomerPaymentInput input, Error expected)
    {
        var registered = CustomerPayment.Register(Guid.CreateVersion7(), "CP-2701-0001", input, State());

        Assert.True(registered.IsFailure, reason);
        Assert.Equal(expected, registered.Error);
        Assert.Equal(expected, CustomerPayment.Validate(input, State()).Error);
    }

    [Fact(DisplayName = "繰り越しを使える額は、繰り越しの残りまで(ちょうどは使える)")]
    public void Carry_forward_used_is_limited_to_the_balance()
    {
        var input = Input(8_000m, (InvoiceA, 10_000m)) with { CarryForwardUsed = 2_000m };

        Assert.True(CustomerPayment.Register(Guid.CreateVersion7(), "CP-2701-0001", input, State(2_000m)).IsSuccess);
        Assert.Equal(
            PaymentErrors.CarryForwardUsedExceedsBalance,
            CustomerPayment.Register(Guid.CreateVersion7(), "CP-2701-0001", input, State(1_999m)).Error);
    }

    [Theory(DisplayName = "金額は、上限(12桁)ちょうどまで使える")]
    [InlineData("999999999999", true)]
    [InlineData("1000000000000", false)]
    public void Amounts_are_limited_to_12_digits(string amount, bool accepted)
    {
        var value = decimal.Parse(amount, CultureInfo.InvariantCulture);
        var largeInvoice = Guid.CreateVersion7();
        var state = new ReceivableState(CustomerId, 0, 0m, new Dictionary<Guid, decimal> { [largeInvoice] = value });

        var registered = CustomerPayment.Register(Guid.CreateVersion7(), "CP-2701-0001", Input(value, (largeInvoice, value)), state);

        Assert.Equal(accepted, registered.IsSuccess);
    }

    [Fact(DisplayName = "ほかの得意先の売掛のいまを渡す・得意先が空・登録した人の名前が無いのは、プログラムのまちがい(例外)")]
    public void Malformed_inputs_are_programming_errors()
    {
        var input = Input(10_000m, (InvoiceA, 10_000m));

        Assert.Throws<ArgumentException>(() => CustomerPayment.Register(
            Guid.CreateVersion7(), "CP-2701-0001", input, State() with { CustomerId = Guid.CreateVersion7() }));
        Assert.Throws<ArgumentException>(() => CustomerPayment.Register(
            Guid.CreateVersion7(), "CP-2701-0001", input with { CustomerId = Guid.Empty }, State() with { CustomerId = Guid.Empty }));
        Assert.ThrowsAny<ArgumentException>(() => CustomerPayment.Register(
            Guid.CreateVersion7(), "CP-2701-0001", input with { RecordedByName = " " }, State()));
        Assert.ThrowsAny<ArgumentException>(() => CustomerPayment.Register(
            Guid.CreateVersion7(), "CP-2701-0001", input with { RecordedByName = new string('経', 101) }, State()));
        Assert.ThrowsAny<ArgumentException>(() => CustomerPayment.Register(Guid.CreateVersion7(), " ", input, State()));
    }

    private static CustomerPaymentInput Input(decimal receivedAmount, params (Guid InvoiceId, decimal Amount)[] applications) => new(
        CustomerId,
        January29,
        receivedAmount,
        CarryForwardUsed: 0m,
        DifferenceKind: null,
        DifferenceAmount: 0m,
        applications.Select(application => new PaymentApplicationInput(application.InvoiceId, application.Amount)).ToList(),
        RecordedAt,
        ClerkId,
        "経理(見本)");

    private static ReceivableState State(decimal carryForwardBalance = 0m, int lastSequence = 0) =>
        new(CustomerId, lastSequence, carryForwardBalance, OpenAmounts);

    private static List<(Guid InvoiceId, decimal Amount)> Describe(CustomerPayment payment) =>
        payment.Applications.Select(application => (application.InvoiceId, application.Amount)).ToList();
}
