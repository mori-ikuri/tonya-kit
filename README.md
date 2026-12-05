# tonya-kit(問屋キット)

小さな卸売の会社のための、販売管理(販売・購買・在庫)の土台です。事務・倉庫・取引先の窓口の、3つのアプリでできています。会社名やロゴを設定で差し替えて、そのまま自分の会社用に使えることを目指しています。

> **いまの状態:準備中(期0)。** まだ動くものはありません。進み具合は [docs/06-phases.md](docs/06-phases.md) にあります。

**In English:** tonya-kit is an open-source starter for a small Japanese wholesaler's back office: sales, purchasing and inventory, delivered as three web apps (office, warehouse, partner portal) on .NET 10, Blazor and PostgreSQL. It is also an experiment in AI-driven development: one person decides and accepts, while AI agents design, build and review. Status: phase 0 (scaffolding). The docs are in Japanese.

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

期0でここに書きます。

## 文書

[docs/README.md](docs/README.md) が入口です。

## ライセンス

[MIT](LICENSE)
