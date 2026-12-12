using System.Text;

namespace TonyaKit.Domain;

/// <summary>
/// 人が書いた文字(注文書の品名・得意先の名前)を、比べられる形にそろえる。
/// NFKC(全角の英数字・記号・空白を半角に、半角のカタカナを全角に)→ 前後の空白を除く → 続く空白を、半角の空白1つにする。
/// 空白は、全角の空白・タブ・改行も含む(char.IsWhiteSpace)。
/// 呼び名の表の書き方(<see cref="MasterData.CustomerProductAlias"/>)と、注文書の取り込みの下書き(得意先の名前の照らし合わせ)が使う。
/// </summary>
internal static class WrittenText
{
    /// <summary>
    /// そろえた文字を返す。空白だけなら、空の文字になる。
    /// null と、そろえられない文字(対になっていないサロゲートなど、Unicode として正しくない文字)を含むものは、null を返す。
    /// </summary>
    public static string? Normalize(string? text)
    {
        if (text is null)
        {
            return null;
        }

        string folded;
        try
        {
            folded = text.Normalize(NormalizationForm.FormKC);
        }
        catch (ArgumentException)
        {
            // 読み取り役(外から来る文字)が、正しくない文字を返すこともある。例外にせず、「そろえられない」として返す
            return null;
        }

        var builder = new StringBuilder(folded.Length);
        var pendingSpace = false;
        foreach (var character in folded)
        {
            if (char.IsWhiteSpace(character))
            {
                // 頭の空白は捨てる。途中の空白は、次の文字の前に1つだけ入れる(終わりの空白は、入れずに終わる)
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(character);
        }

        return builder.ToString();
    }
}
