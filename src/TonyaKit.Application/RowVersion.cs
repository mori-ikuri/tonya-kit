namespace TonyaKit.Application;

/// <summary>
/// 伝票を読み出したときの版。画面は、これを持っておき、保存や確定のときに、そのまま渡す。
/// 渡された版と、DBの今の版が違っていたら、画面を開いてからの間に、ほかの人が更新している(楽観的な制御)。
/// 中身の意味は、保存の仕組み(Infrastructure)だけが知っている。Application と画面は、運ぶことと、比べることだけをする。
/// </summary>
public readonly record struct RowVersion(uint Value);
