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

- タグ付けに影響する変換・出力を実装または変更する前に、[Resonite の生成 AI ポリシー](https://policies.resonite.com/GenerativeAI)、[ユーザーコンテンツ向けポリシー](https://policies.resonite.com/UserContentAI_Policy)、[詳細タグの仕様](https://policies.resonite.com/GranularUserContentAI_Policy) の最新版を確認する。この節や過去の判断より現行ポリシーを優先し、変更時は確認日・適用した分類・判断根拠を PR に記録する。
- ResoPon 本体の開発・配布と、変換物の由来を区別する。生成 AI で開発した汎用コンバーターを実行しただけで、変換物全体に `Modifications` などを付けない。一方、外部配布のパッケージも後から公式チャンネルに掲載されうるため、出力に残る AI 由来のコード・素材・構造は、現行ポリシーに従って変換時に開示する。
- 現行方針では、AI が生成したロジックを含む表情制御 ProtoFlux を出力した場合は `AI_GeneratedContent` の `CodeUsage: Generation` として扱う。人が修正・リファクタしても、生成ロジックが残る限り分類は変えない。AI の提案を参考に人が実装した場合は `Concepts`、既存の人製コードを AI で部分修正した場合は `Modifications` と区別する。タグの要否は実際の出力で判断し、メニューの有無だけで判定しない。
- `SceneUsage` は AI 利用が階層・構造そのものに及ぶ場合に分類し、ProtoFlux や素材を配置するためだけのスロットを重複計上しない。詳細タグは確認できる利用を漏れなく表し、該当する各分類の最も高い段階を設定する。分類が確定しないが開示が必要な場合は、推測で詳細を付けず一般タグを使用する。
- `ToolName` は英語で記載する（例: `ResoPon (AI-assisted development)`）。AI ツール名を明記する場合は、実際に使用したと確認できるものだけを記載する。
- `Description` は英語、日本語の順で同じ欄に記載する。何を生成 AI で作成し、出力のどこに使ったかを具体的に述べる。他の部分での AI 利用の有無を推測したり、使っていないと主張したりしない。確認できている別の利用は、必要に応じて別の一文や `UsageDetails` に記録する。
  - EN: The expression-control ProtoFlux added by ResoPon includes AI-generated logic that was revised by hand.
  - JA: ResoPon が追加する表情制御 ProtoFlux には、生成 AI で作成し、人が修正したロジックが含まれる。
- 元のコンテンツの開示を消さない。`ChildHierarchy` を使うときは、該当する出力がすべてタグ付きの範囲内にあることを確認する。実装時は標準変換、表情メニューなし、セットアップ省略、既存タグありを保存済みパッケージの再読込で確認する。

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
