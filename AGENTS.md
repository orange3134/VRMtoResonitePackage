# AGENTS.md

このファイルは、このリポジトリでコーディングエージェントが作業する際の入口です。
常に必要な規約だけを置き、変換処理の詳細は `docs/` の実装資料へ分離しています。
ユーザー向けの使い方は [README.md](README.md) を参照してください。

Codex では、このリポジトリの pstack を `$poteto-mode` で呼び出し、`$poteto-help` で使い方を確認できる。
回帰検証は [検証資料の索引](docs/README.md) から対象を選び、以下の作業規約に従う。

## 作業規約

- 作業完了時は関連する検証を実行し、その作業の変更をコミットする。
- 既存の無関係な変更は保持し、コミットに含めない。
- 最終回答にはコミットハッシュと検証結果を記載する。
- 調査で判明した再利用可能な知識は、対象に応じてこのファイルまたは `docs/` の実装資料へ反映する。
  `AGENTS.md` には常時必要なルールだけを残し、モデル固有の回帰事例や数式は詳細資料へ置く。
- レビュー指示時と指摘の修正後は、その時点の PR 全体を一つの変更として最初からレビューする。
  PR の目的を満たすか、各変更を組み合わせたときに既存の動作が保たれるかを確認する。
  マージ先ブランチとの共通祖先から最新の head までの全差分を対象とし、変更が影響する呼び出し元やテストも確認する。
  PR 作成前は予定のマージ先を基準とする。ローカルでレビューするときは、PR に含める予定の未コミットの変更も対象に含める。
- GitHub PR のレビュー指摘に対応した場合は、修正を commit・push して PR の head へ反映した後、
  対応済みのスレッドだけを resolve する。未対応・未検証・未 push の指摘は resolve しない。
- PR は Draft ではなく通常の PR として作成する。
- GitHub CLI (`gh`) はサンドボックス内では認証やAPIアクセスが失敗するため、常にサンドボックス外の
  通常環境で実行する。
- リポジトリ内の一時ビルド、展開物、変換結果は `.tmp_verify/` に置く。
  `.vrm`、`.unitypackage`、テスト出力はコミットしない。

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

## プロジェクト概要

VRM または VRChat アバター入り `.unitypackage` を Resonite の `.resonitepackage` に変換する
Windowsアプリ。ヘッドレス FrooxEngine と Resonite 本体の `ModelImporter` を使い、リグ、視点、
表情、揺れもの、マテリアル、VRM FirstPerson を設定する。

- C# / .NET 11 / WPF / x64
- `SelfContained=false` の単一ファイルEXE
- Resonite DLLは実行環境から読み込み、配布物には含めない

## ビルドとリリース

```powershell
dotnet build src/VrmToResonitePackage -c Release
.\publish.ps1
```

- DLL参照元は `ResonitePath`、環境変数 `RESONITE_PATH`、または既定のSteamパス。
  別パスの場合は `-p:ResonitePath="D:\Games\Resonite"` を指定する。
- ResoPonのバージョンは `.csproj` がビルド日時 `yyyy.MM.dd.HHmm` から生成する。
  `-p:Version=...` で上書きできる。ログ、コンソール、GUIで同じ値を使う。
- `publish.ps1` は配布EXEを生成し、`release.ps1` はタグ作成とGitHub Release公開を行う。
  詳細は [RELEASE.md](RELEASE.md) を参照する。
- `.ps1` は Windows PowerShell 5.1 で実行されるため、スクリプト本文はASCIIだけで記述する。

### Resonite更新後の再ビルド

ResoniteのAPI更新後に `MissingMethodException` や `TypeLoadException` が発生した場合は、更新済みの
Resonite DLLを `ResonitePath` に指定して再ビルドする。配布版も対象DLLに対して作り直す。

ログ冒頭の次の情報を比較する。同じ表示バージョンでもDLL内容が異なる場合がある。

- `ResoPonバージョン`
- `Resoniteバージョン`
- `FrooxEngine.dll` のサイズ、更新日時、SHA-256

詳細は [ヘッドレスエンジン実装](docs/headless-engine.md) を参照する。

## 実行と検証

- 修正後の手動検証と単体アバターテストは `dotnet build src/VrmToResonitePackage -c Release -o .tmp_verify/test-build`
  で同じ場所にビルドし、毎回 `.tmp_verify/test-build/ResoPon.exe` を実行する。ケース名や日時は結果の保存先に使う。
  直接起動時はこの EXE の絶対パスに揃え、実行中のテストが終わってから再ビルドする。
- テストアバターを追加するときは、全形式（`.prefab`・`.unitypackage`・`.vrm`）で、
  同じ入力・選択アバターの解析情報を必ず Unity Editor で取得する。採取結果の保存先を
  `.local/avatar-tests.json` の該当ケースに記録して登録完了とする。採取できない場合は
  理由を記録し、登録未完了として報告する。環境固有パス・報告ログ・検証結果はコミットしない。
  登録形式と実行コマンドは [ローカルアバター回帰テスト](docs/local-avatar-tests.md) を参照する。
- 自動実行では `RESOPON_NOPAUSE=1` を設定し、キー入力待ちを無効にする。
- 変換ログはEXEと同じディレクトリの `Logs/convert_*.log` に出力される。
- エンジンを起動せず生成物を確認する場合は `--inspect` / `--inspect-verbose` を使う。
- VRMのブレンドシェイプ診断には `--assimp-dump`、`.unitypackage` の解析には
  `--vrchat-dump` を使う。
- `.unitypackage` に複数アバターがある場合は `--avatar <name>` で対象を指定する。
- 実変換の回帰確認では、ログの「完了」だけでなく生成パッケージを `--inspect` で再読込する。
- 骨・スロットの増加や接続不良の調査では、[変換後の階層比較](docs/converted-structure-tests.md)で
  Unity・変換前解析・保存パッケージを照合し、対応不明な階層や未検証項目を成功扱いにしない。
- 網羅的テストでは、Unityの解析結果と同じ入力・選択アバターに対するResoPonの解析結果を
  比較する工程を必ず含める。変換成功・解析一致・未検証を分けて報告し、不一致や未採取を
  成功扱いにしない。手順は [ローカルアバター回帰テスト](docs/local-avatar-tests.md) を参照する。
- Resoniteを起動するテストは `%LOCALAPPDATA%\ResoPon` に実行ごとのLocalDBを作成する。
  サンドボックスでは通常環境での実行許可が必要になる場合がある。

## 主要な処理経路

1. `Program.cs` / `GuiApp.cs` が入力とオプションを受け取る。
2. `Converter.cs` がVRM経路とVRChat経路を拡張子で分岐する。
3. VRMは `VrmParser` と `GlbPreprocessor`、VRChatはUnity/VRChatパーサで中間モデルを作る。
4. Resoniteの `ModelImporter` でモデルを読み込む。
5. `AvatarSetup`、`SpringBoneSetup`、マテリアル変換を適用する。
6. `PackageCreator.BuildPackage` で `.resonitepackage` を出力する。

## リポジトリ構成

- `Program.cs` / `GuiApp.cs`: CLI、WPF GUI、引数、子プロセス制御
- `Converter.cs`: 変換全体の統括
- `AvatarSetup.cs`: BipedRig、VRIK、視点、口パク・瞬き・視線の追跡、FirstPerson
- `Expressions/`: VRM・VRChat共通の表情システム、入力、出力、メニュー、VRM表情の取り込み
- `SpringBoneSetup.cs`: VRM SpringBone / VRChat PhysBoneからDynamicBoneへの変換
- `MaterialTuner.cs`: VRM MToonからXiexeToonへの変換
- `Vrm/`: VRM 0.x / 1.0解析、GLB前処理、中間モデル
- `Unity/`: Unity YAML、unitypackage展開、FBX stable fileID解決
- `Vrchat/`: VRChatアバター解析、prefab合成、マテリアル変換
- `PackageInspector.cs`: 生成パッケージの構造検査
- `ResoniteLocator.cs`: ResoniteパスとDLL解決
- `LocalDbMaintenance.cs`: 実行ごとのDataディレクトリ管理

## 詳細資料の読み分け

作業対象に応じて必要な資料だけを読む。全体の索引は [docs/README.md](docs/README.md) を参照。

- 表情の操作・API・入力・出力・取り込み:
  [docs/expression-system.md](docs/expression-system.md)
- FrooxEngine起動、DLL互換性、LocalDB、終了処理:
  [docs/headless-engine.md](docs/headless-engine.md)
- 共通アバター設定、装着者判定、FirstPerson描画、読み込み表示、手のコライダー、揺れもの出力:
  [docs/avatar-conversion.md](docs/avatar-conversion.md)
- VRM解析、GLB前処理、座標系、humanoid・表情取り込み、FirstPerson annotation、MToon:
  [docs/vrm-conversion.md](docs/vrm-conversion.md)
- Unity YAML、prefab/FBX合成、VRChat設定、lilToon、回帰ケース:
  [docs/vrchat-conversion.md](docs/vrchat-conversion.md)

## 外部参照

- [VRM仕様](https://github.com/vrm-c/vrm-specification)
- [UniVRM](https://github.com/vrm-c/UniVRM)
- [Resonite.UnitySDK](https://github.com/Yellow-Dog-Man/Resonite.UnitySDK)
- [Resonite.UnityShaders](https://github.com/Yellow-Dog-Man/Resonite.UnityShaders)

Resonite APIの最終確認は、実行対象のインストール済みDLLに対して行う。デコンパイル済みソースは
古い場合があるため、`ilspycmd` 等で実DLLを確認する。
