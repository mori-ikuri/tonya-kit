# 見本の注文書

見本の読み取り役(`SampleOrderDocumentReader`。[docs/05-architecture.md](../../../../docs/05-architecture.md) の「10. AIの読み取りの口」)が読む、見本の注文書の置き場所です。筋書きの S01([docs/04-scenario.md](../../../../docs/04-scenario.md))で、事務がこの注文書を取り込みます。

注文書に出てくる会社・店・住所・電話・品名は、すべて架空です([docs/02-company.md](../../../../docs/02-company.md) の「見本データの決まり」)。宛先は見本データの自社(株式会社みなも商会)、差出人は見本データの得意先A(C0001 みなも東町ストア)です。

## ファイル

| ファイル | 中身 |
| --- | --- |
| `order-customer-a-2027-01-04.pdf` | 得意先Aの注文書(2027年1月4日付)。A4・1ページ |
| `order-customer-a-2027-01-04.png` | 同じ注文書の画像。PDF と同じ中身のページを、ブラウザで写したもの(1588 × 2246 ピクセル。およそ 192 dpi) |
| `order-customer-a-2027-01-04.answer.json` | 見本の読み取り役の答え。上の2つのファイルの SHA-256(`files`)と、読み取りの結果。アプリに埋め込む |

## 注文書の中身

- 表題:注文書
- 日付:2027年1月4日
- 宛先:株式会社みなも商会 御中
- 差出人:みなも東町ストア(〒000-0000 架空県みなも市東町1-1、電話 000-0000-0000)
- 納品希望日:2027年1月5日
- 明細(品名は、得意先の書き方(呼び名)のまま。値段は書いていません)

  | No | 品名 | 数量 | 自社の商品(正しい読み) |
  | --- | --- | --- | --- |
  | 1 | お茶 500ペット | 2ケース | P0001 緑茶 500ml(8%) |
  | 2 | 麦茶 2リットル | 3ケース | P0002 麦茶 2L(8%) |
  | 3 | 缶ビール 350 | 1ケース | P0023 ビール 350ml 缶(10%) |

- 備考:いつもありがとうございます。よろしくお願いいたします。

## 見本の読み取り役の答え

- 見本の読み取り役は、取り込んだファイルの SHA-256 で見本を見分けます。答えの `files` にあるハッシュのファイル(この PDF と PNG)には、答えの読み取りの結果を返します。ほかのファイルには「読めませんでした」の下書き(明細は空で、読めなかった所だけ)を返します。
- 答えの2行目の商品の候補は、わざと違えてあります(答えは P0011 ほうじ茶 2L。正しくは P0002 麦茶 2L)。S01 で、事務がこれを直して確定すると、直した所が残り、得意先ごとの呼び名の表に覚えられます(次からは、同じ書き方の行が、はじめから P0002 になります)。
- PDF か PNG が1バイトでも変われば、ハッシュが変わり、見本と分からなくなります。作り直したら、答えの `files` の `sha256` も直します(下の道具で作り直すと、道具が書き換えます)。リポジトリのファイルのハッシュと、答えのハッシュが合うことと、PDF に埋め込まれた字体が `NotoSansJP-Regular` の部分集合だけであることは、DBつきのテスト(`SampleOrderDocumentReaderTests`)が確かめます。
- git は、PDF と PNG を、改行の書き換えをしないファイル(binary)として扱います(リポジトリのいちばん上の `.gitattributes`)。Windows の `core.autocrlf` などで、中身が書き換わらないようにするためです。

## 字体

| 項目 | 内容 |
| --- | --- |
| 名前 | Noto Sans JP Regular(PostScript の名前は `NotoSansJP-Regular`。作ったときの版は 2.004) |
| ライセンス | SIL Open Font License 1.1 |
| 配布元 | <https://github.com/notofonts/noto-cjk> の `Sans/SubsetOTF/JP/NotoSansJP-Regular.otf` |

- 注文書の字体は、Noto Sans JP の Regular だけです(太字は使っていません)。注文書の字は、どれもこの字体にある字です(絵文字や特殊な記号は使っていません)。
- 字体のファイルは、リポジトリに置きません。作り直すときに、配布元から取った字体のファイルを、道具に渡します。
- PDF には、使った字の形だけが埋め込まれています(字体の部分集合)。字体を使って作った文書(この PDF と PNG)は、OFL で配る決まりの外です(OFL の前文)。

## 作り直し方

リポジトリのいちばん上のフォルダで、字体のファイルの場所を渡して打ちます。

```bash
dotnet run --project tools/TonyaKit.SampleDocuments -- <NotoSansJP-Regular.otf の場所>
```

- 道具(`tools/TonyaKit.SampleDocuments`)は、道具の中にある注文書の HTML に、渡された字体のファイルを埋め込み(`@font-face` の data: URL)、ブラウザで PDF(A4・1ページ)と PNG にして、この置き場所に書きます。そのあと、答えの `files` の `sha256` を、作ったファイルのハッシュに書き換えます(答えのほかの所は、1バイトも変えません)。
- 道具は、ページの字がどれも渡された字体(`NotoSansJP-Regular`)で描かれていること(ほかの字体に落ちていないこと)と、注文書が A4 の1枚に収まることを、ブラウザに確かめてから書きます。確かめられなければ、何も書かずに止まります。
- ブラウザは、筋書きのテストと同じく、環境変数 `CHROME_PATH` に Chrome の場所が入っていればそれを、なければ Playwright の Chromium を使います。Playwright の Chromium は、ビルドのあとに、次のコマンドで入れます(PowerShell 7 が要ります。筋書きのテストのために入れてあれば、同じものを使います)。

  ```bash
  pwsh tools/TonyaKit.SampleDocuments/bin/Debug/net10.0/playwright.ps1 install chromium
  ```

- PDF には作った日時が入るので、作り直すたびに PDF のハッシュが変わります。PNG も、OS やブラウザの版が変わると、字の描き方が変わって、中身が変わることがあります。作り直したら、PDF・PNG・答えの3つを、いっしょにコミットします。
- 答えはアプリに埋め込むので、作り直したあとは、ビルドし直してから、DBつきのテスト(`dotnet test tests/TonyaKit.Integration.Tests`)を通します。

## 埋め込まれた字体の確かめ方

PDF に埋め込まれた字体は、poppler の `pdffonts` で確かめられます(Linux なら poppler-utils に入っています)。

```bash
pdffonts src/TonyaKit.Infrastructure/SampleData/OrderDocuments/order-customer-a-2027-01-04.pdf
```

どの行も name が `AAAAAA+NotoSansJP-Regular`(頭の `AAAAAA+` は、部分集合の印)で、emb が `yes` なら、Noto Sans JP だけが埋め込まれています。ブラウザ(Chrome の PDF の部品)は、この字体(OTF)を Type 3 の字体(字の形を図形で持つ字体)にして、字の番号の 256 ごとに分けて埋め込むので、同じ名前の行がいくつも並びます(2026-12-12 に作ったものは、27行)。

```text
name                                 type              encoding         emb sub uni object ID
------------------------------------ ----------------- ---------------- --- --- --- ---------
AAAAAA+NotoSansJP-Regular            Type 3            Custom           yes yes yes      5  0
AAAAAA+NotoSansJP-Regular            Type 3            Custom           yes yes yes      6  0
…(同じ名前の行が続く)
```

字の取り出しは、`pdftotext` で確かめられます(uni が `yes` なのは、字体ごとに、字の番号から元の字への対応表(ToUnicode)があるため)。ページの数と大きさは、`pdfinfo` で確かめられます(Pages が 1、Page size が A4)。
