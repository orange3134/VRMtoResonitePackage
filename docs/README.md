# 実装・検証資料

利用者向けの操作は[ユーザーガイド](user-guide/README.md)、対応形式と必要環境は[プロジェクトREADME](../README.md)、配布手順は[リリース手順](../RELEASE.md)にある。PR のレビュー範囲・指摘修正後の検証・スレッド解決の順序は[作業規約](../AGENTS.md#pr-とレビュー)に従う。

## アバターを検証する

| 目的 | 手順 |
|---|---|
| 変更に合う回帰ケース・比較方法を選ぶ | [ResoPon のアバター回帰検証スキル](../.agents/skills/resopon-avatar-regression/SKILL.md) |
| テストアバターを登録する | [同じ入力・選択アバターの Unity 基準を採取し、ケースに記録する](local-avatar-tests.md#テストアバターを追加する) |
| 全件変換して集約する | [登録ケースの引数を使って一括変換する](local-avatar-tests.md#登録アバターをすべて変換して一か所へ集約する) |
| Unity Editor で基準値を採取し、解析と照合する | [Prefab・unitypackage の解決済みデータ](unity-reference-tests.md)・[VRM の登録と UniVRM による採取](local-avatar-tests.md#テストアバターを追加する) |
| 保存後の階層・骨順・衣装の大きさ・口形をUnityと照合する | [変換後の階層比較](converted-structure-tests.md) |
| 視点位置のずれを調べる | [DescriptorとHead Proxy／Targetの比較](avatar-viewpoint-tests.md) |
| 比較スクリプト、Prefab 入力、シーン生成、表情をテストする | [変更内容別の実行コマンド・必要環境・確認範囲](../tests/README.md) |

同じ入力・選択アバターで比較する。変換の成否、Unity解析との一致、保存後の検査、クライアントでの装着・動作確認はそれぞれ記録する。
[tools/unity/Editor](../tools/unity/Editor) は Unity 側の基準値を採取する。[scripts](../scripts) はケースの選択・変換・比較を実行し、[tests](../tests) は変換前・保存後のデータ採取と回帰テストを担う。`.local/` は再利用するケース登録と基準値、`.tmp_verify/` は一時ビルドと実行ごとの結果の保存先。

## 変換処理を調べる

[Program.cs](../src/VrmToResonitePackage/Program.cs) は起動引数に応じて CLI と GUI を切り替える。引数の解析は [CliOptions.cs](../src/VrmToResonitePackage/Cli/CliOptions.cs)、画面の操作と設定は [Desktop](../src/VrmToResonitePackage/Desktop) の各ウィンドウにある。

[Converter.cs](../src/VrmToResonitePackage/Conversion/Converter.cs) がエンジンを起動し、[VRM の変換](../src/VrmToResonitePackage/Conversion/Converter.Vrm.cs) または [VRChat の変換](../src/VrmToResonitePackage/Conversion/Converter.Vrchat.cs) を呼ぶ。
両経路は [Avatar](../src/VrmToResonitePackage/Avatar) のリグ・描画設定を使い、`PackageCreator.BuildPackage` で保存する。[PackageInspector.cs](../src/VrmToResonitePackage/Diagnostics/PackageInspector.cs) が保存結果を再読込する。

[Unity](../src/VrmToResonitePackage/Unity) はアセット・Prefab・モデルの参照解決と FBX の前処理を担う。[Vrchat](../src/VrmToResonitePackage/Vrchat) はその結果からアバターを解析し、材質（`Materials`）、表情（`Expressions`）、シーン（`Scene`）を組み立てる。

| 依頼・症状 | 最初に読む実装 | 確認する結果・手順 |
|---|---|---|
| Resonite 更新後に起動しない | [ResoniteLocator.cs](../src/VrmToResonitePackage/Runtime/ResoniteLocator.cs)・[LocalDbMaintenance.cs](../src/VrmToResonitePackage/Runtime/LocalDbMaintenance.cs) | [検出したインストール先](resonite-setup.md)と[ログの DLL 指紋・再ビルド先](headless-engine.md#resonite-apiのバイナリ互換性)を照合する |
| VRM の向きやモーフが変わる | [VrmParser.cs](../src/VrmToResonitePackage/Vrm/VrmParser.cs)・[GlbPreprocessor.cs](../src/VrmToResonitePackage/Vrm/GlbPreprocessor.cs) | [VRM 0.x と 1.0 の回帰確認](vrm-conversion.md#回帰確認)で向き・左右・動く頂点・保存後の構成を確認する |
| 違う Prefab が選ばれる、衣装の骨が増える | [UnityPrefabInstances.cs](../src/VrmToResonitePackage/Unity/Prefabs/UnityPrefabInstances.cs)・[VrchatAvatarParser.cs](../src/VrmToResonitePackage/Vrchat/VrchatAvatarParser.cs) | [選択と合成の責務](vrchat-conversion.md#prefab解決と変換の責務)と[Prefab 階層・骨格](vrchat-prefab-hierarchy.md)を読み、[Unity・変換前・保存後の階層](converted-structure-tests.md)を照合する |
| VRChat の視点がずれる | [VrchatViewpoint.cs](../src/VrmToResonitePackage/Vrchat/VrchatViewpoint.cs)・[AvatarSetup.cs](../src/VrmToResonitePackage/Avatar/AvatarSetup.cs) | [視点の判定基準](avatar-viewpoint-tests.md#判定と限界)に沿って、Unity の Descriptor 設定、保存後の Head Proxy と Head Target を各々の期待位置と比較する |
| FirstPerson や顔の追跡がおかしい | [AvatarSetup.cs](../src/VrmToResonitePackage/Avatar/AvatarSetup.cs) | [共通のリグ・描画設定](avatar-conversion.md)、[VRM の FirstPerson](vrm-conversion.md#vrm-firstperson)、[VRChat のブレンドシェイプ・顔の追跡](vrchat-blendshapes.md)から対象を選ぶ |
| 揺れものの骨やコライダーが違う | [SpringBoneSetup.cs](../src/VrmToResonitePackage/Avatar/SpringBoneSetup.cs) | [SpringBone](vrm-conversion.md#springbone)／[PhysBone](vrchat-prefab-hierarchy.md#physbone)の入力と[共通出力](avatar-conversion.md#揺れものの共通出力)を追い、[シーンの回帰例](../tests/PrefabSceneSmoke/SpringBoneChecks.cs)で対象骨・半径・配置を確認する |
| 材質の透明度や色が違う | VRM は [MaterialTuner.cs](../src/VrmToResonitePackage/Vrm/MaterialTuner.cs)、VRChat は [VrchatMaterialBuilder.cs](../src/VrmToResonitePackage/Vrchat/Materials/VrchatMaterialBuilder.cs) | [MToon の変換](vrm-conversion.md#mtoonからxiexetoon)または[VRChat の材質変換と回帰確認](vrchat-materials.md)で期待する保存値と外観を確認する |
| 変換が遅い | [ConversionProfile.cs](../src/VrmToResonitePackage/Conversion/ConversionProfile.cs) | [同じケースを工程別に計測](conversion-performance.md)し、保存・再読込の成否も確認する |

外部コード・素材・依存関係を扱う場合は[出典・許諾・配布通知の記録](third-party-licenses.md)を参照する。

## 表情システムを変更する

表情が再生されないときは、[VRChat の入力解析](../src/VrmToResonitePackage/Vrchat/Expressions/VrchatExpressionParser.cs)または[VRM の表情取り込み](../src/VrmToResonitePackage/Expressions/VrmExpressionAdapter.cs)で対象の表情が得られたかを確認し、[共通の再生処理](../src/VrmToResonitePackage/Expressions/ExpressionSystemSetup.Playback.cs)を追う。[ExpressionSmoke](../tests/ExpressionSmoke/README.md) で入力・再生・保存を検査できる。

| 対象 | 資料 |
|---|---|
| 操作、生成階層、装着・解除、公開API | [表情システム](expression-system.md) |
| 変数の名前・型・初期値、追跡との合成 | [変数リファレンス](expression-variables.md) |
| FX・FaceEmoの表情セット、ハンドサインへの割り当て | [VRChat表情の検出と割り当て](vrchat-expression-import.md) |
| コントローラー別の入力判定 | [コントローラー入力](controller-gestures.md) |

表情機能をリリースするときは、ReleaseビルドでExpressionSmokeと実アバターの変換・再読込を実行し、Resoniteクライアントで入力、メニュー、同期、再装着を確認する。
