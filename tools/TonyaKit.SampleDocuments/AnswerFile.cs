using System.Text;
using System.Text.Json.Nodes;

namespace TonyaKit.SampleDocuments;

/// <summary>
/// 見本の読み取り役の答え(*.answer.json)の files の sha256 を、作ったファイルのハッシュに書き換える。
/// 書き換えるのは、ハッシュの値の文字だけ。ほかの所(項目・並び・空白・改行)は、1バイトも変えない
/// (JSON を読んで書き直すと、書き方がそろえ直されて、ハッシュのほかの所まで変わりうるため)。
/// </summary>
internal static class AnswerFile
{
    /// <param name="answer">答えの JSON(UTF-8)。</param>
    /// <param name="hashes">ファイルの名前ごとの、新しい SHA-256(16進の小文字64文字)。どの名前も、答えの files にあること。</param>
    /// <returns>ハッシュだけを書き換えた答えの JSON。</returns>
    public static byte[] ReplaceHashes(byte[] answer, IReadOnlyDictionary<string, string> hashes)
    {
        // 書き換えたあとに、あるべき中身(前の答えの、files の sha256 だけを新しい値にしたもの)
        var expected = JsonNode.Parse(answer) ?? throw new InvalidOperationException("答えの JSON が空です。");
        var updated = answer;
        foreach (var (name, hash) in hashes)
        {
            var file = FindFile(expected, name);
            var oldValue = Encoding.UTF8.GetBytes($"\"{(string?)file["sha256"]}\"");

            // 古いハッシュの値(引用符を含めて)が、答えの中に1か所だけあるときに、そこだけを入れ替える
            var index = updated.AsSpan().IndexOf(oldValue);
            if (index < 0 || updated.AsSpan(index + 1).IndexOf(oldValue) >= 0)
            {
                throw new InvalidOperationException($"答えの中で、{name} の古い SHA-256 の場所が1か所に決まりません。");
            }

            updated = [.. updated.AsSpan(0, index), .. Encoding.UTF8.GetBytes($"\"{hash}\""), .. updated.AsSpan(index + oldValue.Length)];
            file["sha256"] = hash;
        }

        // 書き換えた答えを読み直して、あるべき中身と同じであることを確かめる
        if (!JsonNode.DeepEquals(expected, JsonNode.Parse(updated)))
        {
            throw new InvalidOperationException("答えの JSON を、SHA-256 のほかを変えずに書き換えられませんでした。");
        }

        return updated;
    }

    private static JsonNode FindFile(JsonNode answer, string name)
    {
        var files = answer["files"]?.AsArray() ?? throw new InvalidOperationException("答えの JSON に files がありません。");
        var matches = files.Where(file => (string?)file?["name"] == name).ToList();
        return matches is [{ } file] && file["sha256"] is not null
            ? file
            : throw new InvalidOperationException($"答えの files に、{name} と、その sha256 が1つだけある形になっていません。");
    }
}
