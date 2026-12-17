# 実装・検証資料

[プロジェクト README](../README.md) に対応形式と必要環境をまとめている。
操作手順は[画像付きガイド](user-guide/ja.md)、[スタンドアロン版の設定と変換](standalone.md)、[Unity 拡張](unity-extension.md)を参照。

ガイドの更新は[原稿の編集・公開手順](user-guide/README.md)、PR のレビューと指摘への対応は[作業規約](../AGENTS.md#pr-とレビュー)に従う。

## ビルド方法

Windows x64 用の .NET 11 SDK を使い、リポジトリ直下で PowerShell から実行する。

### 配布用ビルド

```powershell
.\publish.ps1
```

配布用の単一ファイル EXE が `publish\ResoPon.exe` に生成される。
Resonite が Steam の標準フォルダ以外にある場合は、`-ResonitePath` でインストール先を指定する。

```powershell
.\publish.ps1 -ResonitePath "D:\Games\Resonite"
```

公開の手順は[リリース手順](../RELEASE.md)を参照。

### 開発用ビルド

```powershell
dotnet build src/ResoPon -c Release
```

Steam の標準フォルダか環境変数 `RESONITE_PATH` で指定した場所から Resonite の DLL を参照する。
ビルドごとに参照先を変える場合は、`ResonitePath` にインストール先を指定する。

```powershell
dotnet build src/ResoPon -c Release -p:ResonitePath="D:\Games\Resonite"
```

## UI の言語を追加する

UI の言語を追加するには、[Locales](../src/ResoPon/Application/Desktop/Locales) の `en.json` を同じフォルダにコピーする。
`fr.json` や `pt-BR.json` のようにファイル名を決め、`code` に一意の BCP 47 言語タグ、`name` にその言語での表示名、`strings` に翻訳を記入する。
ビルド時に JSON が埋め込まれ、設定画面の言語一覧に加わる。翻訳がないキーは英語で表示する。

## ソースの配置

ビルド時の参照は `ResoPon.exe → ResoPon.Core → ResoPon.Contracts` の一方向。配布用の単一 EXE には両ライブラリが含まれる。

- [ResoPon.Contracts](../src/ResoPon.Contracts) は Unity と変換処理が共有する入力型と[進捗・出力通知](../src/ResoPon.Contracts/ConversionMessage.cs)を定義する。リポジトリ直下で `dotnet build src/ResoPon.Contracts -c Release` を実行すると、`src/ResoPon.Contracts/bin/Release/netstandard2.1/ResoPon.Contracts.dll` ができる。Unity への配置は[導入手順](unity-extension.md#unity-拡張を手動でインストールする)を参照。
- [ResoPon.Core](../src/ResoPon.Core) は `ConversionOptions` を受け取る `Converter.RunAsync`、候補の取得、診断処理を提供する。下表の `Formats/` と `Conversion/` もこのライブラリにコンパイルする。画像処理には WPF を使う。
- [ResoPon.exe](../src/ResoPon) は GUI・CLI とワーカープロセスを管理する。ワーカーが Resonite の DLL 解決を設定してから変換処理を呼ぶ。Unity 拡張は同じ EXE を別プロセスで起動する。

`src/ResoPon/` のソースは次の場所にある。

| フォルダ | 担当すること | 主な配置 |
|---|---|---|
| [Application](../src/ResoPon/Application) | アプリの起動、操作、設定、更新 | `Program.cs` が起動方法を選ぶ。`Cli/` は引数の解析、`Desktop/` は WPF の画面とその翻訳・画像・テーマを持つ。診断レポートは [Core の Diagnostics](../src/ResoPon.Core/Diagnostics) で作る。 |
| [Formats](../src/ResoPon/Formats) | 元のアバター形式に固有のデータを読み、変換に反映する | `Vrm/` は GLB 前処理と VRM の材質・表情・メタデータ、`Unity/` はアセット・Prefab・FBX の読み取りと参照解決、`Vrchat/` はその上で Descriptor・PhysBone・材質・FX を解釈する。 |
| [Conversion](../src/ResoPon/Conversion) | 変換の実行順を決め、Resonite のアバターを組み立ててパッケージを保存・検査する | `Converter*.cs` は形式ごとの工程をつなぐ。`Runtime/` は DLL の検出と LocalDB の管理、`Avatar/` はリグ・描画・揺れもの、`Expressions/` は共通の表情モデルと再生処理を持つ。 |

たとえば、VRChat の FX から取り込む表情を変えるなら `Formats/Vrchat/Expressions/`、VRM と VRChat の両方で使う再生方法を変えるなら `Conversion/Expressions/` を開く。画像も使う側に置く。画面に表示するロゴは `Application/Desktop/Images/`、変換後のアバターが読み込み中に表示する代替画像は `Conversion/Avatar/` にある。

プロジェクト直下の `AssemblyInfo.cs` はテスト用アセンブリに内部型へのアクセスを許可し、`GlobalUsings.cs` は共通の using を定義する。ビルド時に作られる `bin/` は実行ファイルなどの出力先、`obj/` は中間生成物の保存先。

## アバターを検証する

| 目的 | 手順 |
|---|---|
| 変更に合う回帰ケース・比較方法を選ぶ | [ResoPon のアバター回帰検証スキル](../.agents/skills/resopon-avatar-regression/SKILL.md) |
| テストアバターを登録する | [同じ入力・選択アバターの Unity 基準を採取し、ケースに記録する](local-avatar-tests.md#テストアバターを追加する) |
| Prefab の解析結果を Unity と比較する | [単体または登録済み Prefab の一括検証](unity-reference-tests.md#プロジェクト内prefabから採取と比較を一括実行する) |
| 全件変換して集約する | [登録ケースの引数を使って一括変換する](local-avatar-tests.md#登録アバターをすべて変換して一か所へ集約する) |
| Unity Editor で基準値を採取し、解析と照合する | [Prefab・unitypackage の解決済みデータ](unity-reference-tests.md)・[VRM の登録と UniVRM による採取](local-avatar-tests.md#テストアバターを追加する) |
| 保存後の階層・骨順・衣装の大きさ・口形をUnityと照合する | [変換後の階層比較](converted-structure-tests.md) |
| 視点位置のずれを調べる | [DescriptorとHead Proxy／Targetの比較](avatar-viewpoint-tests.md) |
| 比較スクリプト、Prefab 入力、シーン生成、表情をテストする | [変更内容別の実行コマンド・必要環境・確認範囲](../tests/README.md) |

同じ入力・選択アバターで比較する。変換の成否、Unity解析との一致、保存後の検査、クライアントでの装着・動作確認はそれぞれ記録する。
[tools/unity/Editor](../tools/unity/Editor) には Unity 側の基準値を採取するスクリプトと、利用者が導入する[右クリック変換拡張](../tools/unity/Editor/ResoPonPrefabConverter.cs)がある。[scripts](../scripts) はケースの選択・変換・比較を実行し、[tests](../tests) は変換前・保存後のデータ採取と回帰テストを担う。`.local/` は再利用するケース登録と基準値、`.tmp_verify/` は一時ビルドと実行ごとの結果の保存先。

## 変換処理を調べる

[Program.cs](../src/ResoPon/Application/Program.cs) は起動引数に応じて CLI と GUI を切り替える。引数の解析は [CliOptions.cs](../src/ResoPon/Application/Cli/CliOptions.cs)、画面の操作と設定は [Desktop](../src/ResoPon/Application/Desktop) の各ウィンドウにある。

[Converter.cs](../src/ResoPon/Conversion/Converter.cs) がエンジンを起動し、[VRM の変換](../src/ResoPon/Conversion/Converter.Vrm.cs)または [VRChat の変換](../src/ResoPon/Conversion/Converter.Vrchat.cs) を呼ぶ。
各経路は [Avatar](../src/ResoPon/Conversion/Avatar) のリグ・描画設定を使い、`PackageCreator.BuildPackage` で保存する。[PackageInspector.cs](../src/ResoPon/Conversion/PackageInspector.cs) が保存結果を再読込する。

VRChat アバターの単独変換では、ResoPon の [Formats/Unity](../src/ResoPon/Formats/Unity) が Prefab の参照を解決する。Unity 拡張を使う場合は、ResoPon.exe が [avatar.json とメッシュ](vrchat-conversion.md#unity-拡張の受け渡し形式-avatarjson) を読む。両経路とも [VrchatAvatarInput](../src/ResoPon/Formats/Vrchat/VrchatAvatarInput.cs) を `VrchatAvatarParser.Parse` に渡して `VrchatAvatar` を生成し、[VrchatModelAdapter](../src/ResoPon/Formats/Vrchat/VrchatModelAdapter.cs) で [AvatarModel](../src/ResoPon/Conversion/Avatar/AvatarModel.cs) に変換する。[VrchatAvatarBuilder](../src/ResoPon/Conversion/Avatar/VrchatAvatarBuilder.cs) がそのモデルを使ってリグ、揺れもの、表情を設定する。

| 依頼・症状 | 最初に読む実装 | 確認する結果・手順 |
|---|---|---|
| Resonite 更新後に起動しない | [ResoniteLocator.cs](../src/ResoPon/Conversion/Runtime/ResoniteLocator.cs)・[LocalDbMaintenance.cs](../src/ResoPon/Conversion/Runtime/LocalDbMaintenance.cs) | [検出したインストール先](resonite-setup.md)と[ログの DLL 指紋・再ビルド先](headless-engine.md#resonite-apiのバイナリ互換性)を照合する |
| VRM の向きやモーフが変わる | [VrmParser.cs](../src/ResoPon/Formats/Vrm/VrmParser.cs)・[GlbPreprocessor.cs](../src/ResoPon/Formats/Vrm/GlbPreprocessor.cs) | [VRM 0.x と 1.0 の回帰確認](vrm-conversion.md#回帰確認)で向き・左右・動く頂点・保存後の構成を確認する |
| 違う Prefab が選ばれる、衣装の骨が増える | [UnityPrefabInstances.cs](../src/ResoPon/Formats/Unity/Prefabs/UnityPrefabInstances.cs)・[VrchatAvatarParser.cs](../src/ResoPon/Formats/Vrchat/VrchatAvatarParser.cs) | [選択と合成の責務](vrchat-conversion.md#prefab解決と変換の責務)と[Prefab 階層・骨格](vrchat-prefab-hierarchy.md)を読み、[Unity・変換前・保存後の階層](converted-structure-tests.md)を照合する |
| VRChat の視点がずれる | [VrchatViewpoint.cs](../src/ResoPon/Formats/Vrchat/VrchatViewpoint.cs)・[AvatarSetup.cs](../src/ResoPon/Conversion/Avatar/AvatarSetup.cs) | [視点の判定基準](avatar-viewpoint-tests.md#判定と限界)に沿って、Unity の Descriptor 設定、保存後の Head Proxy と Head Target を各々の期待位置と比較する |
| FirstPerson や顔の追跡がおかしい | [AvatarSetup.cs](../src/ResoPon/Conversion/Avatar/AvatarSetup.cs) | [共通のリグ・描画設定](avatar-conversion.md)、[VRM の FirstPerson](vrm-conversion.md#vrm-firstperson)、[VRChat のブレンドシェイプ・顔の追跡](vrchat-blendshapes.md)から対象を選ぶ |
| 揺れものの骨やコライダーが違う | [SpringBoneSetup.cs](../src/ResoPon/Conversion/Avatar/SpringBoneSetup.cs) | [SpringBone](vrm-conversion.md#springbone)／[PhysBone](vrchat-prefab-hierarchy.md#physbone)の入力と[共通出力](avatar-conversion.md#揺れものの共通出力)を追い、[シーンの回帰例](../tests/PrefabSceneSmoke/SpringBoneChecks.cs)で対象骨・半径・配置を確認する |
| 材質の透明度や色が違う | VRM は [MaterialTuner.cs](../src/ResoPon/Formats/Vrm/MaterialTuner.cs)、VRChat は [VrchatMaterialBuilder.cs](../src/ResoPon/Formats/Vrchat/Materials/VrchatMaterialBuilder.cs) | [MToon の変換](vrm-conversion.md#mtoonからxiexetoon)または[VRChat の材質変換と回帰確認](vrchat-materials.md)で期待する保存値と外観を確認する |
| 変換が遅い | [ConversionProfile.cs](../src/ResoPon/Conversion/ConversionProfile.cs) | [同じケースを工程別に計測](conversion-performance.md)し、保存・再読込の成否も確認する |

## ライセンス

[MIT License](../LICENSE) ・ [外部コード・素材の著作権表示と許諾文](../THIRD-PARTY-NOTICES.md)

外部コード・素材・依存関係を扱う場合は[出典・許諾・配布通知の記録](third-party-licenses.md)を参照する。

## 表情システムを変更する

表情が再生されないときは、[VRChat の入力解析](../src/ResoPon/Formats/Vrchat/Expressions/VrchatExpressionParser.cs)または[VRM の表情取り込み](../src/ResoPon/Formats/Vrm/VrmExpressionAdapter.cs)で対象の表情が得られたかを確認し、[共通の再生処理](../src/ResoPon/Conversion/Expressions/ExpressionSystemSetup.Playback.cs)を追う。[ExpressionSmoke](../tests/ExpressionSmoke/README.md) で入力・再生・保存を検査できる。

| 対象 | 資料 |
|---|---|
| 操作、生成階層、装着・解除、公開API | [表情システム](expression-system.md) |
| 変数の名前・型・初期値、追跡との合成 | [変数リファレンス](expression-variables.md) |
| FX・FaceEmoの表情セット、ハンドサインへの割り当て | [VRChat表情の検出と割り当て](vrchat-expression-import.md) |
| コントローラー別の入力判定 | [コントローラー入力](controller-gestures.md) |

表情機能をリリースするときは、ReleaseビルドでExpressionSmokeと実アバターの変換・再読込を実行し、Resoniteクライアントで入力、メニュー、同期、再装着を確認する。
