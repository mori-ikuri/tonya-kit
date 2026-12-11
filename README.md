# tonya-kit(問屋キット)

小さな卸売の会社のための、販売管理(販売・購買・在庫)の土台です。事務・倉庫・取引先の窓口の、3つのアプリでできています。会社名やロゴを設定で差し替えて、そのまま自分の会社用に使えることを目指しています。

> **いまの状態:期1(販売)の途中。** 事務のアプリで、受注から、出荷・売上・返品・赤黒・請求(締め請求・都度請求・適格請求書)までが動きます。入金と消込・注文書の取り込み・保存した書類の画面は、期1の最後の区切り(1-4)で作ります。進み具合は [docs/06-phases.md](docs/06-phases.md) と [docs/README.md](docs/README.md) の「状態」にあります。

**In English:** tonya-kit is an open-source starter for a small Japanese wholesaler's back office: sales, purchasing and inventory, delivered as three web apps (office, warehouse, partner portal) on .NET 10, Blazor and PostgreSQL. It is also an experiment in AI-driven development: one person decides and accepts, while AI agents design, build and review. Status: phase 1 (sales) in progress: orders, shipments, sales, returns, corrections and qualified invoices work; payments and order-document intake come next. The docs are in Japanese.

## これは何か

- **題材**:架空の卸売会社の販売管理。注文書をAIで読んで受注の下書きにすること、インボイス(適格請求書)、電子取引データの保存を含みます。
- **3つのアプリ**:事務(受注から請求・入金まで、発注から支払まで)/倉庫(スマホとバーコードで出荷・入荷・棚卸)/取引先の窓口(注文と請求書の確認)。
- **作り方の実験**:人ひとりが「決める・受け入れる」を受け持ち、設計・実装・確認はAIが受け持ちます。その過程も、このリポジトリに残します。

## 完成の線

1. 架空の会社の1か月分の業務が、3つのアプリで最初から最後まで通る([筋書き](docs/04-scenario.md))
2. 知らない人が、手順書どおり数コマンドで動かせる
3. 自動テストがあり、CIが緑
4. 会社名・ロゴ・帳票の社名を、設定で差し替えられる

## 入れないもの(大事な注意)

- 会計ソフトやネットショップなど、外のサービスとのつながり
- 本番で使うための性能とセキュリティの保証
- 法令に合っていることの保証

インボイスや電子帳簿保存法は題材として扱いますが、実務で使うときは、税理士などの専門家と所轄の案内でかならず確かめてください。

登場する会社・人・取引先・商品・登録番号は、すべて架空です。実在のものとは関係ありません。

## 技術

C# / .NET 10 / Blazor / PostgreSQL / EF Core / xUnit / Playwright / GitHub Actions。くわしくは [docs/05-architecture.md](docs/05-architecture.md)。

## 動かし方

要るものは、[.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) と、PostgreSQL 16以上です。PostgreSQL は、Docker で起こすか、手元に入れてあるものを使います。

.NET 10 は、10.0.16 以上を使います(それより古い ASP.NET Core ランタイムには、弱点の知らせが出ていて、10.0.16 で直っているためです)。ランタイムは、アプリを動かすための部品で、SDK を入れると、いっしょに入ります。入っている版は、次の2つで確かめます。

```bash
dotnet --list-sdks
```

```bash
dotnet --list-runtimes
```

1. 入っている SDK が出ます。10.0.1xx の系列なら 10.0.116 以上、10.0.4xx の系列なら 10.0.405 以上があるかを見ます。SDK の番号は、ランタイムと数え方が違い、10.0.16 のランタイムが付いてくるのが、10.0.116 と 10.0.405 です(10.0.2xx と 10.0.3xx の系列には、10.0.16 のランタイムが付いてくるものが無いので、この2つの系列だけでは足りません)。
   - 10.0 系の SDK が無く、11.0 系などの SDK だけが入っているときも、足りません。このリポジトリの `global.json` が、10.0 系の SDK を求めるためです(`rollForward` が `latestFeature` なので、10.0 系の中からしか選びません)。このときは、`dotnet build` や `dotnet run` が、合う SDK が見つからない(`A compatible .NET SDK was not found.`)と出て止まります。11.0 系の SDK はそのままにして、10.0 系の SDK を、いっしょに入れます。
   - Windows では、`winget install Microsoft.DotNet.SDK.10` でも入れられます(Microsoft の .NET の入れ方の文書にある方法です)。
2. 入っているランタイムが出ます。`Microsoft.NETCore.App`(.NET ランタイム)と `Microsoft.AspNetCore.App`(ASP.NET Core ランタイム)の両方に、10.0.16 以上の 10.0 系の行があるかを見ます。ほかの名前の行は、見なくてかまいません。

1と2の両方がそろっていれば、足ります。ほかの版の行(古い 10.0 系や、11.0 系など)がいっしょに出ていても、かまいません(入っている 10.0 系の中で、番号のいちばん大きいものが使われます)。足りないときは、新しい .NET 10 SDK を入れます(上の「.NET 10 SDK」のリンクから。apt などで入れてあるときは、同じ道具で上げます)。

コマンドは、リポジトリを取ってきたフォルダ(このファイルがある場所)で打ちます。Windows・Mac・Linux で同じになるように作ってあります。打って確かめてあるのは、Linux と Windows です(Windows は、手元の PostgreSQL を使う場合の、起動と S00 まで。Docker で起こす場合と、テストは、まだ打っていません)。

### Docker で PostgreSQL を起こす場合

```bash
docker compose up -d --wait
```

```bash
dotnet run --project tools/TonyaKit.DevTools -- prepare-db
```

```bash
dotnet run --project tools/TonyaKit.DevTools -- start
```

1. PostgreSQL 16 を、このPCの 5432 番に起こします。
2. DBを作り、表を作り(マイグレーション)、見本データを入れます。何度打っても、同じ結果になります。
3. 3つのアプリを起こします。止めるときは Ctrl+C です。

PostgreSQL を止めるときは `docker compose down`(データは残ります)、データも消すときは `docker compose down -v` です。

### 手元の PostgreSQL を使う場合

PostgreSQL 16以上が、このPCの 5432 番で動いているものとします。最初の1回だけ、PostgreSQL の管理者(ふつうは `postgres`)で、開発用の利用者 `tonyakit` を作ります。DBは、次の `prepare-db` が作ります。

```bash
psql -U postgres -c "CREATE ROLE tonyakit LOGIN CREATEDB PASSWORD 'tonyakit_dev_only'"
```

Linux で、管理者 `postgres` にパスワードを決めていないときは、頭を `sudo -u postgres psql -c` に替えて、同じ中身を打ちます。

Windows で、`psql` が見つからないと出るときは、PostgreSQL を入れた場所の `bin` フォルダにある `psql.exe` を、場所ごと書いて打ちます。PowerShell で、PostgreSQL 16 を既定の場所に入れた場合は、次のとおりです。

```powershell
& "C:\Program Files\PostgreSQL\16\bin\psql.exe" -U postgres -c "CREATE ROLE tonyakit LOGIN CREATEDB PASSWORD 'tonyakit_dev_only'"
```

そのあとは、Docker の場合の2つめ・3つめと同じです。

```bash
dotnet run --project tools/TonyaKit.DevTools -- prepare-db
```

```bash
dotnet run --project tools/TonyaKit.DevTools -- start
```

別の利用者・ポート・DBの名前を使うときは、環境変数 `ConnectionStrings__Default` に接続文字列を入れてから、同じコマンドを打ちます。既定の値は、次のとおりです(開発用の見本の値です。本番では使わないでください)。

```text
Host=localhost;Port=5432;Database=tonyakit_dev;Username=tonyakit;Password=tonyakit_dev_only
```

### 開いて確かめる

| アプリ | 場所 | 見本の利用者 |
| --- | --- | --- |
| 事務 | <http://localhost:5101> | `office`(事務)・`admin`(管理者) |
| 倉庫 | <http://localhost:5102> | `warehouse`(倉庫) |
| 取引先の窓口 | <http://localhost:5103> | `partner-a`(みなも東町ストアの担当)・`partner-b`(食堂みなも亭の担当) |

パスワードは、どの利用者も `Tonya-dev-0000` です。開発用の見本の値で、見本の利用者は、開発の環境のときだけ作られます。

受注から売上までの一本(筋書きの S00 と S02)は、次の順で通せます。

1. 事務に `office` で入り、「受注を登録する」から、得意先(窓口の担当がいる、みなも東町ストアか食堂みなも亭)と商品を選んで「下書きで保存」し、続けて「確定する」を押す。納品先は、得意先に1つしかなければ、はじめから入っている。数量は、ケースかバラで入れられる。確定すると、在庫から引き当てて、倉庫の出荷待ちに出る。
2. 倉庫に `warehouse` で入り、出荷待ちに出た受注の「出荷を確定する」を押す。確かめの画面で、出す商品と数量を見てから「確定する」を押すと、在庫が減り、売上が立つ。「納品書を見る」で、納品書が出る(金額は税抜で、消費税額は載らない。印刷もできる)。
3. 取引先の窓口に、その得意先の担当で入ると、注文が「出荷済み」と見える(確定のあと、出荷の前に見ると「受付」と出る。下書きのうちは、出ない)。もう一方の担当には、その注文は見えない。
4. 事務の受注の一覧から「売上の一覧」を開くと、出荷1回につき1件の売上が出る(売上の日は、出荷した日。金額は税抜)。「出荷の状況」では、出荷待ち・一部出荷・受注残が見られる。

在庫が足りないとき(筋書きの S07 の出荷の部分)と、受注の取り消しは、次のように試せます。

- 在庫より多い数の受注を確定すると、ある分だけ引き当て、足りない分は受注残になる(受注の一覧に「受注残あり」と出る)。見本の「P0012 ミネラルウォーター 2L」は、初めの在庫が4本。倉庫では、引き当てた分だけを出荷でき、受注は「一部出荷」になる。
- 下の「在庫を足す」で在庫を足すと、受注残を、古い受注から順に引き当て直して、出荷待ちに出す。倉庫で、残りを出荷できる。
- 確定した受注は、出荷の前なら、事務の受注の画面の「この受注を取り消す」で取り消せる。引き当てた在庫が戻り、倉庫の出荷待ちから消える。取引先の窓口では「取消」と出る。一部でも出荷した受注は、取り消せない。

返品・赤黒・請求(筋書きの S09・S10・S11・S16 と、S07 の請求の部分)は、出荷して売上を立ててから、次のように試せます。筋書きの日付で試すときは、下の「時計を差し替える」で日付を決めてから起こします。

- 返品:事務の「売上の一覧」で売上の番号を押し、売上の画面の「返品を立てる」から、返す数(ケースかバラ)を入れて立てる。元の売上を指すマイナスの売上が、今日の日付で立ち、返した商品は在庫に戻る(受注残があれば、古い受注から引き当て直す)。
- 赤黒:売上の画面の「赤黒で直す」から、直した単価を入れて立てる。元の売上を打ち消す赤(取り消しの伝票)と、直した中身の黒(正しい伝票)が、元の売上の日で立つ。元の売上は書き換えない。返品のある売上は、赤黒にできない。赤黒で直した売上の返品や、もう一度の直しは、黒からする。
- 請求:事務の受注の一覧から「請求」を開くと、締め請求の得意先ごとに、今日までのいちばん近い締めの日と、その日までの、まだ請求書に入れていない売上が出る。締めの日より後の売上は、次の締めの日が来てから出る(試すときは、時計を次の締めの日まで進める。14日より大きく進めたときは、ログインし直す)。都度請求の得意先は、まだ請求書を出していない売上が、1件ずつ出る。見本の得意先は、みなも東町ストアが20日締め、食堂みなも亭が末日締め、みなも西口商店が都度請求。
- 請求書:「請求書を出す」で出すと、写し(印刷できる見た目のHTML)を、書類の保存に入れる。「請求書の一覧」から請求書を開くと、宛名・登録番号・明細(返品と赤黒には、元の売上の日も出る)・税率ごとの合計と消費税額が出て、「写しを開く」で、発行した時の写しが開く。発行した請求書は書き換えられないので、直すときは「取り消して出し直す」を押す(取り消した請求書も残り、請求書の画面で前後をたどれる。番号は欠番なしで続く)。

### 在庫を足す(開発の道具)

```bash
dotnet run --project tools/TonyaKit.DevTools -- add-stock P0012 12
```

商品コードと数量(1以上の整数)を渡すと、その商品の在庫を、調整の受け払いとして足します。足す先は、見本の倉庫(W01)の中の、その商品の在庫がある棚です(まだ在庫が無い商品は、棚のコードのいちばん小さい棚)。足したあとの、その棚の在庫の数を出します。受注残があれば、古い受注から順に引き当て直し、引き当てた受注と、出荷待ちの出荷の番号も出します。開発の環境でだけ動きます。入荷を作るまで(期2)は、入荷の代わりに使います。見本の初めの在庫は、[docs/02-company.md](docs/02-company.md) の「見本データの一覧」にあります。

### 時計を差し替える(開発の環境だけ)

筋書きの日付(例:2027年1月4日の朝9時)で動かすときは、日時を1行書いたファイルを作り、その場所を環境変数 `Clock__File`(構成なら `Clock:File`)に入れてから、アプリを起こします。

```bash
echo "2027-01-04T09:00:00+09:00" > "$HOME/tonyakit-clock.txt"
```

```bash
Clock__File="$HOME/tonyakit-clock.txt" dotnet run --project tools/TonyaKit.DevTools -- start
```

- 日時は、時差つきで書きます(`+09:00` が日本時間)。時差の無い書き方や、読めない中身のときは、本物の時計のままです。
- ファイルの場所は、フルパス(絶対パス)で渡します。3つのアプリの上の帯に、その日付が出ます。
- ファイルを書いた時から、本物の時計と同じ速さで進みます。ファイルを書き換えると、アプリを起こし直さなくても、その日時に変わります。ファイルを消すと、本物の時計に戻ります。
- 開発の道具(`prepare-db`・`add-stock`)も、同じ環境変数を付けて打つと、同じ時計で動きます。
- 開発の環境のほか(本番など)では、`Clock__File` があっても、本物の時計のままです。
- ログインの期限も、この時計で数えます。日付を大きく進めたとき(ログインの期限は、既定で14日)は、ログインし直します。
- Windows では、同じ中身のファイルを作り、環境変数 `Clock__File` にその場所を入れてから、`start` を打ちます。

### DBを作り直す

見本データを、[docs/02-company.md](docs/02-company.md) の「見本データの一覧」のとおりに入れ直したいとき(期0で作ったDBなど)は、アプリを止めてから、DBを消して、`prepare-db` を打ち直します。Docker の場合は、上の `docker compose down -v` でデータを消し、起こし直します。手元の PostgreSQL の場合は、次のとおりです(Linux で、管理者 `postgres` にパスワードを決めていないときは、頭を `sudo -u postgres psql -c` に替えます)。

```bash
psql -U postgres -c "DROP DATABASE tonyakit_dev"
```

```bash
dotnet run --project tools/TonyaKit.DevTools -- prepare-db
```

### テスト

PostgreSQL を起こして、開発用の利用者 `tonyakit` がある状態で打ちます。単体・DBつき・筋書き(ブラウザを動かす)の3段が走ります。DBつきと筋書きは、テストごとに使い捨てのDBを作って消すので、開発用のDBには触りません。

```bash
dotnet test
```

筋書きのテストのブラウザは、環境変数 `CHROME_PATH` に Chrome の場所が入っていれば、それを使います。なければ、Playwright の Chromium を使います。Playwright の Chromium は、ビルド(`dotnet build`)のあとに、次のコマンドで入れます(PowerShell 7 が要ります)。

```bash
pwsh tests/TonyaKit.Scenario.Tests/bin/Debug/net10.0/playwright.ps1 install chromium
```

テストの接続先を変えるときは、環境変数 `TONYAKIT_TEST_PG` に、DBを作れる利用者の接続文字列を入れます。

## 文書

[docs/README.md](docs/README.md) が入口です。

## ライセンス

[MIT](LICENSE)
