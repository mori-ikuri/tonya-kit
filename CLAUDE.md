# tonya-kit で作業するAIへの決まり

このリポジトリで作業するAI(実装役・確認役)が、最初に読む決まりです。

## これは何か

小さな卸売の会社のための販売管理(販売・購買・在庫)のOSSです。3つのアプリ(事務・倉庫・取引先の窓口)を、C# / .NET 10 / Blazor / PostgreSQL で作ります。

## 作業の前に読むもの

1. `docs/README.md`(地図の入口)
2. 頼まれた期の指示書(例:`docs/phase-0.md`)
3. `docs/05-architecture.md`(技術の決まり)と、`docs/03-business.md` の用語集

## 役割

- オーナー(人):決める・受け入れる・止める。main へのmergeは、オーナーだけが行う。
- 設計役:`docs/` の地図と、期ごとの指示書を書く。
- 実装役:指示書の範囲を作り、テストを書き、PRで出す。
- 確認役:CI(自動テスト)と、別のセッションのAIによるレビュー。

## 進め方

- 指示書に書いてある範囲だけを作る。範囲の外で要ると思ったものは、作らずに、PRの説明の「決めてほしいこと」に書く。
- 地図(`docs/`)と違う作りにしたいときは、コードより先に、理由を「決めてほしいこと」に書く。`docs/` を自分の判断で書き換えない(誤字の直しと、指示書が求めた追記は除く)。
- 迷ったら、いちばん単純な作りを選び、選んだ理由を一行残す。
- 分からないことを推測で埋めない。確かめたこと・推測・未確認を分けて書く。

## Gitの決まり

- main に直接pushしない。作業用の枝で作業し、PRを開く。
- 自分でmergeしない。force pushしない。枝やタグを消さない。
- リポジトリの設定・公開の範囲・Actionsの設定・secretsに触らない。
- コミットは、意味のまとまりごとに小さく分ける。メッセージは日本語で、何をなぜ変えたかを書く。
- コミットのメッセージとPRの説明に、作業の記録のURL(Claude-Session の行など)を付けない。Co-Authored-By の行は付けてよい。

## 品質の線(PRを出す前に)

- ビルドが、警告0・エラー0
- テストが全部緑(単体・DBつき・筋書き)
- 足した機能には、同じPRでテストを足す
- 手順書(README)に書いたコマンドは、実際に打って確かめる

## コマンド

リポジトリのいちばん上のフォルダで打つ。くわしい説明と、見本の利用者・パスワードは、`README.md` の「動かし方」にある。

| すること | コマンド |
| --- | --- |
| ビルド | `dotnet build` |
| テスト(全部) | `dotnet test` |
| テスト(単体だけ) | `dotnet test tests/TonyaKit.Domain.Tests` |
| テスト(DBつきだけ) | `dotnet test tests/TonyaKit.Integration.Tests` |
| テスト(筋書きだけ) | `dotnet test tests/TonyaKit.Scenario.Tests` |
| テスト(期1の受け入れの通しだけ) | `dotnet test tests/TonyaKit.Scenario.Tests --filter "DisplayName~期1の受け入れの通し"` |
| DBの準備 | `dotnet run --project tools/TonyaKit.DevTools -- prepare-db` |
| 起動(3つのアプリ) | `dotnet run --project tools/TonyaKit.DevTools -- start` |
| 在庫を足す(開発の環境だけ) | `dotnet run --project tools/TonyaKit.DevTools -- add-stock <商品コード> <数量>` |
| マイグレーションを足す | `dotnet tool restore` のあとに `dotnet ef migrations add <名前> --project src/TonyaKit.Infrastructure` |
| 見本の注文書を作り直す | `dotnet run --project tools/TonyaKit.SampleDocuments -- <字体のファイル>` |

- ビルドと単体のテストのほかは、PostgreSQL が要る。クラウドの作業場は、始めるたびに新しくなるので、最初に次の3つを打つ(1つめは、.NET を、README の「動かし方」にある下限まで上げる。作業場に入っている .NET が、下限より古いことがあるため。3つめは、開発用の利用者を作る。見本の値)。
  - `apt-get update && apt-get install -y dotnet-sdk-10.0`
  - `service postgresql start`
  - `sudo -u postgres psql -c "CREATE ROLE tonyakit LOGIN CREATEDB PASSWORD 'tonyakit_dev_only'"`
- CIと同じ確かめ方にするときは、`dotnet build --configuration Release -warnaserror` でビルドし、テストにも `--configuration Release` を付ける。
- 起動したアプリは、事務が 5101、倉庫が 5102、取引先の窓口が 5103 番で動く。止めるときは Ctrl+C。
- 時計を差し替えるとき(開発の環境だけ)は、時差つきの日時を1行書いたファイル(例:`2027-01-04T09:00:00+09:00`)を作り、その場所(フルパス)を環境変数 `Clock__File` に入れてから起こす(例:`Clock__File="$HOME/tonyakit-clock.txt" dotnet run --project tools/TonyaKit.DevTools -- start`)。ファイルを書き換えると日付が変わり、消すと本物の時計に戻る。くわしくは `README.md` の「動かし方」。
- 筋書きのテストのブラウザは、環境変数 `CHROME_PATH` があればそのChrome、なければ Playwright の Chromium を使う。Playwright の Chromium は、ビルドのあとに `pwsh tests/TonyaKit.Scenario.Tests/bin/Debug/net10.0/playwright.ps1 install chromium` で入れる(PowerShell 7 が要る)。
- 期1の受け入れの通しの筋書き(`tests/TonyaKit.Scenario.Tests/Phase1AcceptanceTests.cs`)は、`README.md` の「期1の受け入れの手順」と、同じ順・同じ画面の操作で通す。どちらか(手順か、そこに出る画面の言葉)を直したら、もう一方も直し、上の表の「テスト(期1の受け入れの通しだけ)」を打つ。
- 見本の注文書を作る道具には、字体のファイル(Noto Sans JP Regular の OTF。リポジトリには置かない)の場所を渡す。ブラウザは、筋書きのテストと同じ選び方。作り直すと、見本の PDF・PNG と答えの JSON が書き換わる(PDF には作った日時が入るので、ハッシュが毎回変わる)。作り直すつもりがないときは、`git checkout -- src/TonyaKit.Infrastructure/SampleData/OrderDocuments` で戻す(パスを付けない `git checkout` では戻らない)。くわしくは `src/TonyaKit.Infrastructure/SampleData/OrderDocuments/README.md`。
- 構成と環境変数(DBの接続先・時計・書類の置き場所 `FileStore__Root`・テストのための `Database__ThrowOnMultipleCollectionInclude`)の一覧は、`README.md` の「構成と環境変数(一覧)」にある。

## 置かないもの

- 鍵・トークン・本物のパスワードや接続文字列(見本用の値は、見本用と分かる形にする)
- 実在の会社名・人名・住所・電話番号・登録番号・商品名(見本データの決まりは `docs/02-company.md`)
- 個人が分かる情報、手元のPCのパス、このリポジトリの外の記録の番号
- 利用の条件が分からない画像・フォント・データ

## 外に出る操作をしない

- 指示書に書いていない外のサービスやAPIを呼ばない。お金のかかるAPIや、鍵が要る作業は、止まって報告する。
- パッケージは、NuGet の公式の配布元から取る。ライセンスは MIT・Apache-2.0・BSD・PostgreSQL License のものだけ使う。それ以外が要るときは、止まって報告する。
- メールの送信・外への投稿・公開の操作をしない。

## 言葉の決まり

- 文書・PR・コミット・画面の言葉は日本語。コードの識別子は英語。
- 業務の言葉は、`docs/03-business.md` の用語集の訳に合わせる(例:受注 = SalesOrder)。新しい言葉が要るときは、用語集に足す案をPRに書く。

## PRの説明の形

1. やったこと
2. 確かめたこと(打ったコマンドと結果)
3. 決めてほしいこと(なければ「なし」)
4. 次にやること
