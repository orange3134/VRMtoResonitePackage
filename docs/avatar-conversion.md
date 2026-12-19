# アバター変換の共通実装

リグや揺れものを構築する順序は、VRM では `Converter.Vrm.cs`、VRChat では
[VrchatAvatarBuilder](../src/ResoPon/Conversion/Avatar/VrchatAvatarBuilder.cs) で確認できる。
VRChat では単独起動と Unity 拡張の両方で [Converter.ConvertVrchat](../src/ResoPon/Conversion/Converter.Vrchat.cs) がこのビルダーを呼び、パッケージを保存する。
入力形式ごとの解析・前処理・マテリアル変換は
[VRM変換](vrm-conversion.md)と[VRChat変換](vrchat-conversion.md)を参照する。
ルートの名前空間ごとの変数名、型、公開条件と互換性は[アバタールートの動的変数](avatar-dynamic-variables.md)を参照する。

## 共通モデルと処理の責務

すべての入力形式で、Resonite のコンポーネントを構築するために [AvatarModel](../src/ResoPon/Conversion/Avatar/AvatarModel.cs) を使う。
VRM では `VrmParser.Parse` が、VRChat では単独変換と Unity 拡張のどちらでも `VrchatModelAdapter.ToAvatarModel` がこのモデルを生成する。
各入力経路で骨・表情・揺れものの参照を解決する。座標変換などで入力形式を区別するときは `AvatarModel.Source` を参照する。

- `AvatarSetup` がリグ、視点、口パク・瞬き・視線の追跡、FirstPersonを構築する。
- マテリアルは各経路で適用し、その後に `AvatarSetup.ApplyFirstPersonAutoAsync` を実行して
  一人称用rendererにも最終マテリアルを参照させる。
- `SpringBoneSetup` が共通モデルの揺れものを構築する。
- 表情を取り込んで初期値を反映した後、VRM では `VrmExpressionAdapter.BuildAsync`、
  VRChat では `VrchatAvatarBuilder.BuildAsync` が共通の `ExpressionSystemSetup.BuildAsync` を呼ぶ。
- [Converter.ExportPackage](../src/ResoPon/Conversion/Converter.cs) は `MeshLoadingSetup.Apply` の後に 30 回の更新を待ち、ルート名を確定する。
  単独の VRChat 変換だけがこの時点で Prefab の並び順と FBX 階層を整理する。続いて全経路でアセットを整理し、パッケージを保存する。

VRM・VRChat とも、モデル取り込み時に作った `Assets` スロットを一人称設定でも共有する。
リグ設定がこのスロットを `CenteredRoot` 配下へ移すため、保存前にアバタールート直下へ戻す。
その子スロットをプロバイダーの型で `Meshes`、`Materials`、`Textures` に振り分ける。
既存スロットの親を変更することで、レンダラーやサムネイルからの参照を維持する。

`Assets`、`Avatar Settings`、`Avatar System`、`DV` はアバタールート直下に置く。
設定、システム、`DV` のスロット名は `<color=#00ffff>…</color>` でシアン表示する。
固定名の動的変数は `DV/<名前空間>/<変数名>` に置き、揺れものの設定は `DV/Avatar/dynamic_bone_template` にグループ別にまとめる。
旧名で参照する装備のため、`DV/modular_avatar` からも同じ値を公開する。VRM のメタデータは `DV/vrm/meta` にある。
表情の `Expressions`、装着者判定の `Avatar Root Identification`、メッシュの読み込み判定 `Mesh loaded check` と
代替表示は、必要な場合に `Avatar System` の子として生成する。
入力モデルの同名スロットとは `ResoPon/AvatarSystem` タグで区別する。
Resonite が作る `CenteredRoot` や各部位の Proxy は元の階層に置き、
骨に追従する目のピボット、コライダー、一人称用レンダラーも対象の骨・メッシュの下に置く。

エンジン起動・アセット待機・パッケージ出力は[ヘッドレスエンジン](headless-engine.md)、
工程別の計測は[変換性能の診断](conversion-performance.md)を参照する。

## 変換結果の生成 AI タグ

2026-12-19 に Resonite の[生成 AI ポリシー](https://policies.resonite.com/GenerativeAI)、[ユーザーコンテンツ向けポリシー](https://policies.resonite.com/UserContentAI_Policy)、[詳細タグの仕様](https://policies.resonite.com/GranularUserContentAI_Policy)を確認した。
公式チャンネルへの一般公開では、生成 AI の利用が明らかなコンテンツに `AI_GeneratedContent` を付けて保存する。
私的利用や外部だけでのパッケージ配布では任意だが、後から公式チャンネルに掲載できるよう、ResoPon は変換時に開示する。

### 出力別の判定

ResoPon の設計・実装のほぼ全てに生成 AI を使っている。これはプロジェクトの開発経緯を表す。
[既存ツールの例外](https://policies.resonite.com/UserContentAI_Policy)は、特定の作品を作るために用意したものではないツールを、生成 AI 機能を使わずに利用する場合に適用される。
一方、ツールに含まれる AI 生成のグラフや設計を変換物に組み込む場合は、その部分を開示する。以下はこの区別を ResoPon の出力に当てはめた判断である。

| 保存物 | ResoPon が記録する分類と根拠 |
|---|---|
| `Avatar System` や `Avatar Settings` を含む独自の構成 | 生成 AI が設計した階層を組み込むため `SceneUsage = Generation`。アセットや ProtoFlux の配置に必要なだけのスロットは数えない。 |
| `Expressions` | 生成 AI が作成した表情制御の ProtoFlux は `CodeUsage = Generation`。`--no-expression-menu` でも入力・再生のグラフが残る。 |
| `Expressions/Inputs/ContextMenu` | [表情メニュー](../src/ResoPon/Conversion/Expressions/ExpressionSystemSetup.Input.cs)の `Select expression` などの固定文言は生成 AI が作成したため `TextUsage = Generation`。メニューを省略した場合は対象外。 |
| 口形の割り当て | [AvatarSetup](../src/ResoPon/Conversion/Avatar/AvatarSetup.cs) が入力の対応を標準の `DirectVisemeDriver` または `DynamicVisemeDriver` に設定する。口形合成のコードを保存しないため、これだけでは `CodeUsage` を追加しない。 |
| `Avatar Root Identification` と `Avatar Loading Display` | 装着者判定と読み込み表示は、人が作ったグラフを生成 AI が一部修正したため `CodeUsage = Modifications`。[再利用した画像](third-party-licenses.md#使用範囲)にこの分類を適用しない。 |
| 入力由来のモデル・画像・表情名 | 形式変換、座標補正、材質の変換だけを理由に AI 利用とは扱わない。入力素材の由来は自動判定しない。提供元が AI 利用を明示している場合は公開前にその分も開示する。 |

制作経緯は開発者の申告に基づく。保存済みの構造から分かるのは配置と内容までである。
利用者が読む文言の生成は `TextUsage`、生成 AI による翻訳は `Translation`、生成 AI 機能との直接のやり取りは `LiveInteraction` に記す。
固定文言の作成は翻訳や実行時の AI 連携に含めない。

### タグの範囲と説明

[詳細タグの仕様](https://policies.resonite.com/GranularUserContentAI_Policy)では階層の指定と利用内容の詳細はそれぞれ任意。
保存階層内の一般タグ一つで開示できる。詳細を記す場合は、把握している全用途を含める。

[Converter.SaveAvatar](../src/ResoPon/Conversion/Converter.cs) は VRM・VRChat 共通の保存処理で、ResoPon が追加した構成を調べる。
ルート直下に `ResoPon/AvatarSystem` タグの付いた `Avatar System` か `ResoPon/DV` タグの付いた `DV` があれば、アバタールートに `AI_GeneratedContent` を一つ置く。
どちらもなければ開示を追加しない。

- `TagScope = ChildHierarchy` でルートと配下の全対象を覆う。Resonite がこのアバター単体の階層割合を計算すると、対象範囲は100%になる。これは入力モデルや画像の生成割合を示す値ではない。ワールド保存時はアバターを含む保存範囲で計算する。ほかに `Global` があると割合は算出されない。
- `Source` はインスペクターで読める英語の要約で、上限は128文字。標準変換の例は `ResoPon: AI-designed avatar hierarchy, AI-generated ProtoFlux, AI-edited ProtoFlux, AI-generated menu labels`。出力にない用途は省く。
- Resonite 2026.12.17.1160 の `FrooxEngine.dll` では、`UsageDetails` が空なら `Source`、詳細があれば各項目の `ToolName` を `ai_source:` タグに使う。同じスロットに同種のコンポーネントは一つだけなので、ルートの既存タグは再利用し、記入済みの `Source` を保持する。既存の詳細には ResoPon の項目を追加する。既存の一般タグは、元の用途を隠さないよう詳細を空のままにする。
- `UsageDetails` の一つの項目に用途をまとめ、分類ごとに最も高い `HighestUsageLevel` を記録する。対象なしは `None`、AI の案を基に人が制作した場合は `Concepts`、人の作品を AI が部分修正した場合は `Modifications`、AI が生成した要素が残る場合は人が後で修正しても `Generation` とする。
- `ToolName` に `ResoPon`、`Description` に英語と日本語の説明を入れる。言語と順序は ResoPon の規約。例えば、セットアップを省略し、追加した階層と読み込み表示だけが対象の場合は次の2行になる。

```text
AI designed the avatar hierarchy added by ResoPon. AI modified parts of the loading display ProtoFlux.
ResoPon が追加したアバター階層は生成 AI が設計しました。読み込み表示の ProtoFlux は生成 AI が一部修正しました。
```

### 保存結果の確認

Resonite 2026.12.17.1160 でおまねこ v1.1 を変換し、`--inspect` と保存データで次の結果を確認した。
いずれもアバタールートに `ChildHierarchy` のタグが1件あり、`Source` は出力内容に一致し、`SceneUsage` は `Generation` だった。

| 条件 | 保存した ProtoFlux の用途 | `CodeUsage` | `TextUsage` |
|---|---|---|---|
| 標準 | 表情制御、装着者判定、読み込み表示 | `Generation` | `Generation` |
| `--no-expression-menu` | 表情制御、装着者判定、読み込み表示 | `Generation` | `None` |
| `--no-avatar` | [読み込み表示](../src/ResoPon/Conversion/Avatar/MeshLoadingSetup.cs) | `Modifications` | `None` |

## 入力形式別のオプション対応

GUI と `--use-settings` を指定した CLI は [GuiSettings.ApplyConversionDefaults](../src/ResoPon/Application/Desktop/GuiSettings.cs) で保存設定を適用する。CLI で保存値を上書きするには `--no-face-tracking`、`--expression-menu`、`--no-default-user-scale` も使える。
Unity 拡張は変換ウィンドウを開くときに `%APPDATA%\ResoPon\settings.json` を読み、各項目の初期値にする。変換開始時には画面の値から引数を組み立てる。視点のオフセットと Near Clip は空欄なら引数を省略し、0 を入力した場合は 0 を渡す。**アバター保護を無効化** は毎回オフで、オンにした場合だけ `--no-protection` を渡す。

入力と EXE の確認後、Unity はアバターの取得前に次の表の共通設定を保存する。ファイルがなければ新規作成する。保存直前のファイルから他の設定を引き継ぎ、`NoProtection` は削除する。保存に失敗しても警告を表示して画面の値で変換を続ける。変換が失敗した場合や材質選択でキャンセルした場合も、保存済みの設定は残る。

| 設定 | スタンドアロン版 | Unity 拡張 | Unity が保存するキー |
|---|---|---|---|
| フェイストラッキング、表情メニュー、原寸維持 | GUI と CLI | 対応 | `FaceTracking`、`NoExpressionMenu`、`DefaultUserScale` |
| 視点の前後・上下、Near Clip | GUI と CLI | 対応 | `ViewForward`、`ViewUp`、`NearClip` |
| 出力先、Resonite フォルダ | GUI と CLI | 直接入力または参照 | `OutputDirectory`、`ResonitePath` |
| 半透明材質の変換先 | GUI で選択、CLI で対象を指定 | Unity で取得後に同じ選択画面を開く | `PromptMtoonTransparentBlendMode`。材質ごとの選択は今回限り |
| 作業ファイルの保持 | GUI と CLI | Unity の取得データも保持 | `KeepWorkingFiles` |
| 読み込みタイムアウト | GUI は保存値を使用。CLI で変更可 | Resonite でメッシュが利用可能になるまでの待機に適用。1～4294967 秒の整数、既定 300 秒 | `ImportTimeoutSeconds` |
| アバター保護の無効化 | GUI と CLI | 今回限り | 保存しない |
| セットアップの省略 | CLI | 今回限り。保護や表情も付かない | `NoAvatar` は読み込まず既存値を保持 |
| 変換対象 | ファイルとアバター候補を選択 | GameObject または Prefab を 1 件指定 | 保存しない |
| 表示言語 | GUI | GameObject 欄の右で日本語と英語を選択 | 切り替え時に `Language`（`ja` または `en`）だけを保存 |
| 更新確認 | GUI | 設定欄なし | `CheckForUpdates` は既存値を保持 |

CLI の `--use-settings` は先頭 2 行と Resonite フォルダ、タイムアウトを読み込む。明示した引数を優先する。次の表はスタンドアロン版での入力別の対応を示す。
○は対応、—は対象外。対応は設定を適用する処理があることを示し、任意のモデルでの完全再現を保証しない。
UnityPackageとUnityプロジェクト内のPrefabは同じVRChat変換経路を使う。
Prefabには所属プロジェクトと関連アセットが必要で、単独ファイルでは変換できない。

| 機能 | VRM | UnityPackage / Prefab | 設定方法・適用条件 |
|---|---|---|---|
| フェイストラッキング用ドライバー生成 | ○ | ○ | GUI / `--face-tracking`。既定OFF。Resoniteが認識できるシェイプキーが必要 |
| アバター保護を付けない | ○ | ○ | GUI / `--no-protection`。既定は保護あり。GUIでは起動ごとに再選択 |
| 表情メニューを生成しない | ○ | ○ | GUI / `--no-expression-menu`。既定は生成。ハンドサイン・キーボード・APIの操作は維持 |
| アバターの元のサイズを維持 | ○ | ○ | GUI / `--default-user-scale`。既定OFF。DefaultUserScaleを付与 |
| 視点の前方・上方オフセット | ○ | ○ | GUI / `--view-forward <m>`、`--view-up <m>` |
| NearClipの指定 | ○ | ○ | GUI / `--near-clip <m>`。既定0.075m、0でAvatarRenderSettingsの生成を省略 |
| 半透明材質のAlpha / Cutout選択 | ○ | ○ | GUIの「半透明マテリアルの変換先を手動で選ぶ」（既定OFF）。CLIは `--transparent-cutout` に材質名・パス・GUIDを指定。VRMはMToon材質名、UnityはAlphaに変換する材質が対象 |
| 作業用一時ファイルを残す | ○ | ○ | GUI / `--keep-working-files`。既定OFF |
| アバターセットアップを省略してモデルを変換 | ○ | ○ | `--no-avatar`。現在の設定画面には表示しない |
| モデルインポートのタイムアウト | ○ | ○ | `--import-timeout <sec>`。既定300秒。現在の設定画面には表示しない |
| 変換対象アバターの選択 | — | ○ | 複数候補がある場合のGUI選択 / `--avatar <name>` |
| 出力先フォルダ | ○ | ○ | GUI / `-o`、`--output <dir>`。既定は入力と同じフォルダ |
| Resoniteのインストール先 | ○ | ○ | GUI / `--resonite-path <dir>`。未指定時は自動検出 |

`--no-avatar` ではフェイストラッキング、保護、表情システム、原寸維持、視点・NearClip、
FirstPersonのセットアップを行わない。マテリアルと揺れものの変換は両形式で引き続き行う。
フェイストラッキングは両経路とも `AvatarCreator.TrySetupFaceTracking` を呼び、
VRChat側のAnimatorや独自フェイストラッキング設定をそのまま移植する機能ではない。

視点オフセットは、VRChatのDescriptorから得た視点に加算する。
VRMやDescriptorを取得できないアバターでは、GUIまたはCLIで指定した軸の値が
推定時の前方・上方オフセットを置き換える。未指定の軸には既定値を使う。

診断用CLIは変換オプションと分けて扱う。

| 診断 | 対象 |
|---|---|
| `--assimp-dump` | VRMのメッシュ・モーフ構造（GLB / FBXも直接入力可能）。UnityPackage / Prefabの直接入力は対象外 |
| `--vrchat-dump` | UnityPackage / Prefabの解析。`--avatar` で対象を指定可能 |
| `--inspect` / `--inspect-verbose` | 両形式から生成した `.resonitepackage` の構造検査。変換元ファイルには使用しない |
| `-h` / `--help` | 入力形式に依存しないCLIヘルプ |

GUIの表示言語・起動時の更新確認も入力形式に依存しない。
表情操作や自動変換の詳細は[表情システム](expression-system.md)、
[VRM変換](vrm-conversion.md)、[VRChat変換](vrchat-conversion.md)を参照する。

## アバター保護の設定

GUI の `GuiSettings.NoProtection` は起動中だけ保持し、`JsonIgnore` で設定 JSON の保存・復元から除外する。
以前の設定ファイルに `NoProtection: true` が残っていても読み込まないため、EXE 起動時は毎回保護が有効になる。
設定画面の `Clone` / `CopyFrom` と `ToCliOptions` では値を引き継ぎ、同じ起動中の変換には選択を反映する。
CLI では従来どおり `--no-protection` を指定した実行で保護を外す。

## ModelImporterの共通制約

- `ModelImporter.PreprocessScene` はシーン全体へXミラーとwinding反転を適用する。
  入力側の軸・単位・姿勢の補正は各形式の座標系に従い、この変換との合成を考慮する。
- インポートコルーチンが完了通知を返さない場合に備え、VRM・主FBX・追加FBXはモデルごとに
  `--import-timeout` の秒数だけ待つ。小数秒を指定でき、最小値は0.001秒。正常終了時は待機用タイマーを解放する。
  GUIの保存設定は従来どおり整数秒を使い、タイマーに指定できない保存値には既定の300秒を使う。
- Assimpの `JoinIdenticalVertices` は通常時の頂点属性を比較し、モーフデルタを同一点判定に含めない。
  通常時に重なる頂点でも表情で別々に動く場合、結合されると一部が動かなくなったり、
  別の頂点の変形を参照してポリゴンが引き伸ばされたりする。
  入力側で識別用の頂点属性を付与して誤結合を防ぐが、GLBとFBXでは実装と対象条件が異なる。
  [GLBの対策](vrm-conversion.md#joinidenticalvertices対策)と
  [FBXの対策](vrchat-blendshapes.md#同位置の頂点で異なる変形を保持する)を参照する。

## アバターセットアップ

- BipedRigは `AvatarModel.HumanBones` を正とし、インポータが名前推測で付けた分類を消してから
  割り当てる。装飾ボーンの誤分類を残さない。対応表を得る方法は各入力形式の仕様に従う。
- BipedRigとVRIKはモデル子ではなくアバタールートへ作成する。
- 手の基準方向は両手とも `+Z=手首から中指`、`+Y=手の甲`。
  指方向を骨格から求め、手の甲方向はモデルの上方向から指方向の成分を除いて直交させる。
- 明示的な視点がない場合は、目の中点から眉間側へ補正する。
  `--view-forward` と `--view-up` で推定時のオフセットを上書きできる。
  VRChatのDescriptor視点の優先順位とオプションの加算規則は[視点](vrchat-conversion.md#視点)を参照する。
- `Avatar Settings/AvatarRenderSettings` に既定 `NearClip=0.075`、`FarClip=null` を設定する。
- ビセームと瞬きはResoniteの名前推測による自動補完を避け、入力から解決した設定を使う。
  視線の `EyeRotationDriver.MaxSwing` はVRM・VRChatともに `Avatar/EyeSwing` と値を共有する。
  `DV/Avatar/EyeSwing` に `DynamicValueVariable<float>` を生成する。初期値はUnityPackage / Prefabが10、VRM 0.x / 1.0が4。
  同じスロットの `DynamicField<float>.TargetField` を Eye Manager の `MaxSwing` に接続する。
  `OverrideOnLink=false` とし、接続時は設定側の値を受け取り、接続後はどちらの編集も相手へ反映する。
  `MaxSwing` 自体も同じ初期値とする。値ドライバーによる駆動や未接続時の値リセットは行わない。
  両目ボーンが揃わず `EyeRotationDriver` を作らない場合は、このDVも生成しない。
  変換後の可動範囲はこのDVまたは `MaxSwing` の直接編集で調整する。
- 描画設定、揺れもの、読み込み表示が共有する設定ルートを `modular_avatar/AvatarSettingsRoot` として公開する。
- `AvatarExpressionDriver` は既定で作らず、`--face-tracking` 指定時だけ有効にする。
- `SimpleAvatarProtection` は既定でrootと各SkinnedMeshRendererへ付与し、
  `--no-protection` で無効にする。

元データの方向別・左右別の視線可動範囲と応答カーブの取り込みは未対応。

## 表情システムへの接続

瞬きの接続は表情システムの構築前に確定し、OpenCloseTargetをOutputs/Baseへ付け替える。
表情構築後の最終ウェイトへEyeLinearDriverを追加すると既存Driveと競合する。
合成・接続は[表情の出力変数](expression-variables.md#出力)を参照する。

メニュー生成は `NoExpressionMenu` オプションで制御する。CLI・GUIの設定と、
メニューを省略したときに生成される操作系は
[表情システムのコンテキストメニュー](expression-system.md#コンテキストメニュー)を参照する。
共通の操作・API・生成階層の詳細は同資料に集約する。

## 装着者判定とアバター識別

- ルートの `DynamicVariableSpace("Avatar")` で `OnlyDirectBinding=true` とし、装着状態を `DV/Avatar` から公開する。
- `AvatarSetup.EnsureAvatarRootIdentification` が標準コンポーネントと ProtoFlux を生成する。
  `AvatarUserReferenceAssigner` の装着者参照が非 null かつ `GetActiveUserSelf` と一致したときだけ
  `Avatar/AvatarWorn` を true にする。`AvatarWornLocal` はさらに `IsLocalUser` を要求する。
  `AvatarWorn` は `ValueField<bool>` → `ValueCopy<bool>` → 動的変数、`AvatarWornLocal` は
  `ValueFieldDrive<bool>` からの直接 Drive を維持する。単なる UserRoot 配下への移動では装着扱いにしない。
  `modular_avatar/AvatarRoot` はアバター自身への駆動参照として公開する。

## FirstPersonの描画制御

VRMでは共通モデルへ取り込んだannotation、VRChatでは入力種別に応じたAuto処理で対象を決める。
VRMのannotation解決は[VRM FirstPerson](vrm-conversion.md#vrm-firstperson)、VRChatでの対象とHeadの選択は
[VRChat FirstPerson](vrchat-conversion.md#vrchat-firstperson)を参照する。

- `Both` は変更しない。
- `ThirdPersonOnly` / `FirstPersonOnly` はrendererのEnabledではなく `RenderMaterialOverride` で切り替える。
- Invisible Materialは `Assets/Materials/Invisible Material` の透明な `PBS_RimSpecular` とする。
- `Auto` は一人称非表示の基準ボーン自身とその子孫にウェイトを持つ三角形を取り除く。
  全面が対象なら元のrendererを三人称専用にする。一部を残す場合は、残った面から一人称用の
  headless meshを生成し、そのblendshapeのウェイトを元rendererに追従させる。

## メッシュ読み込み中の表示

`MeshLoadingSetup` が対象 renderer の読み込みを監視し、
`LoadingStandInSetup.BuildAsync` が標準コンポーネントと ProtoFlux から代替表示を生成する。
入力用の埋め込み `.resonitepackage`、`LoadObject`、package import callback は不要。
変換結果の `.resonitepackage` 出力と検査は従来どおり。

- `Avatar/MeshNotLoaded=false` の公開中は対象 renderer を無効にし、代替表示を有効にする。
  全 mesh の読み込み後は変数名を空にし、各 renderer の変換時の有効・無効を復元する。
  一人称用の複製は元の renderer に表示を連動させたまま、読み込み状態だけを監視する。
  代替表示自身とシステムの音声範囲表示は監視対象に含めない。
- `VirtualParent` は `Avatar/AvatarPoseNode.Head` を参照し、位置と回転だけを Drive する。
  オフセットは頭から上に約 0.05236、表示は Y180 度の両面・透過 `UnlitMaterial` の Quad。
  大きさは公開済み `HumanBonePose.head` の原点の Y 座標 × 0.25 を各軸へ設定する。
- `GetActiveUserSelf` → `UserUserID` → `CloudUserInfo.UserId` からプロフィール画像を取得する。
  `IconURL` が null なら `Conversion/Avatar/LoadingFallback.png` を使う。通常の画像リソースとしてLocalDBへインポートする。
  LocalDB は `local:` または `resdb:` URI を返すため、生成時に `resdb:` 固定とは仮定しない。
  画像 URI は texture と fallback 定数の両方に設定し、出力パッケージへのアセット収集対象にする。
- `AvatarWorn` かつ `IsLocalUser` の場合だけ `RenderTransformOverride(UserView).ScaleOverride=0`。
  それ以外は null に戻し、本人以外やミラーでは通常の表示を維持する。
- `tests/ExpressionSmoke/GeneratedAvatarChecks.cs` で装着・解除・親階層の変更、頭追従、
  mesh 読み込み前後、パッケージ保存・inspect・再インポート後の動作を検証する。

読み込み表示が消えない場合、`Mesh loaded check` の文字列を選ぶドライバーの `State` と、
`LoadingStandin` の `IsActive` をワールドで確認する。Resonite 2026.11.30.1384 の
`MeshRenderer.IsLoaded` はメッシュと各材質の読み込み状態を調べ、材質側もアセット参照を調べる。
クライアントログに `Could not gather asset variant` があれば、その URI を同セッションの
`StaticTexture2D.URL` と照合し、材質のテクスチャ参照と監視対象 Renderer の `Materials` をたどる。
Plum (Sailor) では鞄の飾り `JK_Hanging` の金属マスクで圧縮バリアントの取得失敗を確認した。
保存パッケージから元画像を読み出せても、クライアントでのバリアント取得は別途確認が必要になる。

## 手のコライダーとレーザー原点

`VRIKAvatar.Setup` はインポートした `Rig` の末端ボーンから手の `BoxCollider` を生成する。
この範囲はヒューマノイドの中指先端だけから求めたツール位置より長くなる場合がある。
シピルカでは手の box が約22.6cmに達し、従来の通常レーザー原点が内部に入っていた。

`AvatarSetup.SetupHandColliderRaycasts` は `avatar.Setup` の後に、手直下の box の
`IgnoreRaycasts` を `DynamicValueVariableDriver<bool>` で
`Avatar/AvatarWornLocal` に連動させる。装着者本人のクライアントだけでtrueとなり、
非装着時・他ユーザー・変数未解決時はfalse。ツール位置、コライダー形状、物理衝突は変更しない。
揺れもの用 `DynamicBoneSphereCollider` は対象外。

`tests/ExpressionSmoke/GeneratedAvatarChecks.cs` で装着・解除・親階層の変更と保存・再読込後の
切り替えを確認する。実アバターでも再変換・inspect後に両手のドライバーと動作を検証する。

## 揺れものの共通出力

VRM SpringBoneとVRChat PhysBoneは共通モデルを介して `SpringBoneSetup` で
`DynamicBoneChain` へ変換し、テンプレート設定を `Avatar` の動的変数として公開する。
入力の参照解決・対応する形状・オフセット変換は各形式の資料を参照する。
実ボーンの直下にチェーンごとの `Dynamic Bone` スロットを生成する。インスペクターでは
テンプレート選択用の `ValueField<string>`、`DynamicBoneChain` の順に並ぶ。`Damping` などのバインディングは
このスロットの直下に並ぶ。骨の収集と分岐の判定では、生成したスロットを除外する。
`--inspect` は、コントローラーを改名しても選択中のテンプレートと実ボーン名を表示する。
旧形式では実ボーンの子にある `Template Name` と `Bindings` から読み取る。
名前空間は保存された `DynamicVariableSpace` の名前から判定する。
テンプレート数は `Avatar Settings / Dynamic Bone Settings` 直下で `DynamicBoneChain` を持つスロットの数を示す。
設定スロットを改名しても、`modular_avatar/AvatarSettingsRoot` の保存済み参照から特定する。
参照を解決できない場合は、アバター直下の標準名からテンプレートを探す。
VRChat では MA の階層変更後、リグ設定がピボットやアンカーを追加する前に対象骨・分岐・深さを記録する。
この深さを半径カーブに使用し、リグ設定後にチェーン、コライダー、バインディングを取り付ける。
VRChat PhysBone は揺れもののルートから子をたどり、`ignoreTransforms` にある Transform でその枝の探索を止める。
ルート自身を指定するとチェーン全体が除外される。ルートより上の親を指定しても、そのチェーンには影響しない。
PhysBone の `m_Enabled` は実チェーンの `Enabled` に引き継ぐ。有効な PhysBone の所有元が実ボーンの別の枝にある場合は、
その枝の有効状態に合わせてチェーンの `Enabled` を切り替える。複数チェーンの対象が重なった場合、
コンポーネント・所有元・実ボーンがすべて有効なチェーンから順に駆動できる骨を割り当てる。
全ての対象骨が割り当て済みのチェーンは生成しない。

除外後にルート骨だけが残り、PhysBone に末端位置と 0°～90° の一定の Angle 制限がある場合は、
対象骨の子に末端を作る。このチェーンの `Stiffness`、`Gravity`、`SimulateTerminalBones` は
個別に設定する。他の係数は引き続き部位別テンプレートで調整できる。
適用条件と角度の換算は [PhysBone の変換](vrchat-prefab-hierarchy.md#physbone) を参照する。

VRChat の部位別テンプレートと実チェーンには modular-avatar-resonite の揺れの係数を適用する。
`generic` は実行中の FrooxEngine の既定値を使う。変換後は
`Avatar Settings / Dynamic Bone Settings` にある各テンプレートで同じ部位を一括調整できる。
VRM は従来の係数を使う。

`DV/Avatar/dynamic_bone_template/<グループ名>` の下に21項目のスロットを作り、それぞれに `DynamicValueVariable` を1つ付ける。
テンプレートと実チェーンは `DynamicField` で設定を共有する。
DV 側のグループ名は変換時のテンプレート名を初期値とし、`ValueCopy` を使わずに独立して編集できる。
テンプレートの子の `(Internal) Bindings` がテンプレートのスロット名から
`Avatar/dynamic_bone_template.<スロット名>.<フィールド名>` を組み立てる。
`ValueTextFormatDriver<string>` の `Source` はテンプレートではスロット名、実チェーンでは
`Dynamic Bone` の `ValueField<string>` を直接参照する。名前を別のドライバーで中間フィールドにコピーすると、
初回更新で部位名が空の DV に複数部位が接続し、その値が保存されることがある。
回帰確認では DV の接続後とパッケージの再読み込み後に、テンプレートと実チェーンの両方で
部位別の値を確認する。VRChat のスカートは `Damping=50`、`Elasticity=600`、髪は `Damping=16.2`。
例えば `hair` を複製して `bangs` と名付け、前髪の `Dynamic Bone` にある `ValueField<string>` を
`bangs` にすると、前髪だけ新しいテンプレートで調整できる。
テンプレートの `Enabled` は個別の `Avatar/dynamic_bone_activator.DBGroup_<GUID>` に接続し、
既定値は false。物理設定の DV 名はテンプレートを改名すると更新される。

`generic` グループは袖などの揺れものが通常のGrabを妨げないよう `IsGrabbable=false` とする。
他グループはtrueを維持する。テンプレートと各チェーンの `IsGrabbable` は他の設定と同様に
`Avatar/dynamic_bone_template.<group>.IsGrabbable` で連動する。
シピルカの袖 `HandTops_L/R` は `generic` に分類されるため、この設定で通常のGrabとの干渉を防ぐ。
