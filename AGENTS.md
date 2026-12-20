# AGENTS.md

ResoPon は VRM・VRChat アバターを Resonite パッケージに変換する Windows アプリ（C# / .NET 11 / WPF / x64）。
[実装・検証の索引](docs/README.md) で依頼に合うソースと手順を選ぶ。利用者向けの操作は [README](README.md) にある。
Codex で pstack を使うときは `$poteto-mode`、使い方は `$poteto-help`。Windows での [pstack の既存テスト保持チェック](tests/README.md#pstack-で既存テストを確認する) は WSL から実行する。
実アバターの回帰検証には [`$resopon-avatar-regression`](.agents/skills/resopon-avatar-regression/SKILL.md) を使える。

## 作業規約

- 原則として通常のワークスペースで作業する。追加の Git worktree は、作業を分ける必要がある場合にだけ使う。
- 関連する検証を実行し、その作業の変更をコミットする。既存の無関係な変更は保持し、コミットの対象から除く。
  最終回答にはコミットハッシュと検証結果を記載する。
- 再利用できる調査結果は対象の `docs/` に記録する。常に必要な規約を変えるときはこのファイルを更新する。
  モデル固有の回帰事例や数式は詳細資料に置く。
- 一時ビルド・展開物・変換結果は `.tmp_verify/` に置く。アバター本体（`.vrm`・`.unitypackage`）、環境固有パス、報告ログ、テスト出力はコミットしない。
- `.ps1` は Windows PowerShell 5.1 で動作するよう、本文を ASCII だけで記述する。

## PR とレビュー

- PR は通常の PR として作成する。`gh` は認証と API アクセスのため、常にサンドボックス外の通常環境で実行する。
- PR のマージには squash merge を使わず、個々のコミットを履歴に残す。
- レビューを指示された時と指摘の修正後は、マージ先との共通祖先から最新の head までの PR 全体を一つの変更として最初からレビューする。
  影響する呼び出し元とテストをたどり、変更を組み合わせて PR の目的と既存動作を満たすか確認する。
  PR 作成前は予定のマージ先を使い、ローカルレビューでは PR に含める予定の未コミット変更も対象にする。
- すべての PR で、作成前とマージ前に、変換結果の `AI_GeneratedContent` の更新要否をレビューする。
  タグ付け処理に変更がなくても、マージ先との共通祖先から最新の head までの差分全体を確認する。
  変換結果に残る生成 AI の用途と、タグの有無・`TagScope`・`Source`・`UsageDetails` の分類、段階、説明を照合する。
  更新が不要な場合も、判定と理由を PR 本文に記録する。レビュー後に差分が変わったら再確認する。
- GitHub のレビュー指摘は修正・検証・commit・push を済ませ、修正が PR の head に反映されたことを確認してから、対応済みのスレッドだけを resolve する。

## ビルドと検証

通常の [ビルド方法](docs/README.md#ビルド方法) と [配布手順](RELEASE.md) を参照する。
配布物は `SelfContained=false` の単一ファイル EXE で、Resonite DLL は実行環境から読み込む。
Resonite API の最終確認は実行対象のインストール済み DLL で行う。更新後の再ビルドと実 DLL の調べ方は [DLL 互換性](docs/headless-engine.md#resonite-apiのバイナリ互換性) にある。

- **手動検証・Smoke**　作業中の worktree で `.\scripts\run-agent-build.ps1 ResoPon <引数>` または同ランナーの [Smoke コマンド](tests/README.md) を実行する。登録ケースは `scripts/test-local-avatar.ps1` を使う。両ランナーは作業中のソースをビルドし、主 worktree の [固定 EXE](docs/local-avatar-tests.md#検証用-exe-の固定パス) を起動する。ケース名・日時は結果の保存先に使う。自動実行では `RESOPON_NOPAUSE=1` を設定する。
- **アバター登録**　新しいアバターを検証するときは、調査の最初に `.local/avatar-tests.json` に登録する。同じ入力・選択アバターのケースがあれば再利用し、別の Prefab Variant は個別に登録する。`.prefab`・`.unitypackage`・`.vrm` とも、同じ入力・選択アバターの解析情報を Unity Editor で採取し、保存先を該当ケースに記録する。採取できなければ理由を記録し、登録未完了と報告する。[登録手順](docs/local-avatar-tests.md#テストアバターを追加する)
- **実変換の回帰確認**　生成パッケージを `--inspect` で再読込する。骨・スロットの増加や接続不良は Unity・変換前解析・保存パッケージの三者を照合し、対応不明な階層・未検証項目を成功扱いにしない。[変換後の階層比較](docs/converted-structure-tests.md)
- **網羅的テスト**　同じ入力・選択アバターについて Unity の解析結果と ResoPon の解析結果を必ず比較する。変換成功、解析一致、不一致、未採取・未検証を区別して報告する。[ローカルアバター回帰テスト](docs/local-avatar-tests.md)

## Resonite の生成 AI タグ

- タグ付けに影響する変更の前に、Resonite の[生成 AI ポリシー](https://policies.resonite.com/GenerativeAI)、[ユーザーコンテンツ向けポリシー](https://policies.resonite.com/UserContentAI_Policy)、[詳細タグの仕様](https://policies.resonite.com/GranularUserContentAI_Policy)の最新版を確認する。現行ポリシーを優先し、確認日・分類・判断根拠・未確認事項を PR に記録する。
- ResoPon の設計・実装のほぼ全てに生成 AI を使っている。この割合を変換物の生成割合に転用しない。既存の汎用ツールを生成 AI 機能を使わずに利用するだけなら開示対象外。特定の作品のために作った専用ツールにはこの例外を適用しない。
- 公式チャンネルへの一般公開に備え、AI が作成・修正した要素や設計を組み込む場合は `AI_GeneratedContent` を変換時に保存する。既存タグは保持する。入力モデルやテクスチャの形式変換だけで AI 利用を推定しない。
- [出力別の判定](docs/avatar-conversion.md#変換結果の生成-ai-タグ)に従い、実際に残る全用途を説明し、分類ごとに最高段階を記す。独自の表情制御・口形合成は `CodeUsage = Generation`、人が作ったグラフを AI が一部修正した装着者判定・読み込み表示は `Modifications`。前者と後者が混在すれば `Generation`。
- 表情メニューの固定文言は生成 AI が作成した。メニューを出力した場合だけ `TextUsage = Generation` を記録する。入力由来の表情名と区別し、`--no-expression-menu` でも残るコードの開示は維持する。
- AI が設計した独自のアバター階層は `SceneUsage = Generation`。コードや素材を置くためだけのスロットは除く。全対象を覆うアバタールートに `AI_GeneratedContent` を一つ置き、`TagScope = ChildHierarchy` にする。
- `Source` には ResoPon が追加した階層・生成または修正したコード・メニュー文言のうち、出力に残る用途を英語で128文字以内に要約する。既存のルートタグは再利用し、記入済みの `Source` と既存の詳細を保持する。由来の詳細が不明な一般タグに、一部の用途だけを示す詳細を追加しない。
- `UsageDetails` の `ToolName` は英語で記載する（現行は `ResoPon`）。`Description` には生成 AI で何を作成・修正しどこに使ったかを、同じ欄に英語、日本語の順で書く。未確認のモデル名や人手での修正、他の部分での AI 不使用を断定しない。
- 標準、表情メニューなし、表情なし、セットアップ省略、既存タグありの保存結果を再読込し、対象の有無・ルートへの配置・範囲・`Source`・分類・説明・既存の開示を照合する。

## 外部コード・素材・依存関係のライセンス

- 作業前に、外部コード・素材・テスト用データ・依存関係の出典、版またはコミット、
  対象ファイルに適用される許諾、著作権表示、第三者由来の部分を確認する。
  ライセンスが不明、対象外、または利用・配布条件を満たせないものは取り込まない。
- 仕様や考え方を参照した独立実装と、コピー・翻訳・移植・改変・同梱を区別する。
  取り込み時は、必要な出典コメントと著作権表示・許諾文をソースに保持し、
  `THIRD-PARTY-NOTICES.md` と [ライセンス管理資料](docs/third-party-licenses.md) に
  対象範囲・参照版・配布範囲を反映する。開発・テスト専用コードも確認対象とする。
- コミット前に、適用される通知がソース・実際の配布物（単一ファイルEXEを含む）に
  残ることを確認する。参照だけで通知対象が増えない場合も、判断根拠と参照範囲を記録する。
  配布物を確認できなかった場合は未検証として報告する。

仕様や実装を調べる際の参照元は [VRM 仕様](https://github.com/vrm-c/vrm-specification)、[UniVRM](https://github.com/vrm-c/UniVRM)、[Resonite.UnitySDK](https://github.com/Yellow-Dog-Man/Resonite.UnitySDK)、[Resonite.UnityShaders](https://github.com/Yellow-Dog-Man/Resonite.UnityShaders)。
