# VRM変換の実装資料

この資料は `Formats/Vrm/`、`MaterialTuner.cs` と、アバター設定・揺れもののVRM固有処理を変更するときに読む。
リグ・追跡設定、装着者判定、FirstPersonの描画制御、読み込み中の表示、揺れものの共通出力は
[アバター変換の共通実装](avatar-conversion.md)を参照する。

## 変換パイプライン

1. `VrmParser` がVRM 0.x / 1.0を共通の `AvatarModel` へ読み込む。
2. `GlbPreprocessor` がResonite `ModelImporter` 向けの互換修正をGLBへ適用する。
3. 一時的に `.glb` としてResoniteへインポートする。
4. `AvatarSetup` がBipedRig、VRIK、視点、口パク・瞬き・視線の追跡、FirstPersonを構築する。
5. `MaterialTuner` と `SpringBoneSetup` がマテリアルと揺れものを設定する。

VRM 0.xと1.0は同じ規則でHead Proxyを配置する。左右の目ボーンが揃う場合は、その中点から
人体の前方へ3 cm、上方へ0.66 cm移動する。両目が揃わない場合は頭ボーンの位置から
前方へ6 cm、上方へ7 cmを頭のYスケールに応じて適用する。
GUIとCLIの上下・前方オフセットはメートル単位。目を基準にするときは指定した軸の既定値を置き換え、
頭を基準にするときは上方6 cmを基準位置に含め、そこからの前後・上下の補正を上書きする。

共通処理の責務と呼び出し順の制約は[共通モデルと処理の責務](avatar-conversion.md#共通モデルと処理の責務)を参照する。

## GLB前処理

VRMのメタデータ解析、インポート用の書き換え、サムネイルとMToon用画像の抽出は、同じGLBチャンク表を使う。
メタデータだけを読む場合はBIN本体を読み込まず、チャンク境界をシークして確認する。
画像、頂点、逆バインド行列、三角形インデックスの読み取りは、URIを持たないバッファ0の
`byteLength` を上限とする。BIN末尾に整列用バイトがある場合も、補正したデータやモーフ用のUVを追記する位置は
整列済みのBINチャンクの末尾から計算する。バッファ0が外部URIを持つ場合、そのバッファへの追記は行わない。
インポート用GLBの書き換えでは未知のチャンクも順序と内容を保持する。

### ブレンドシェイプ名と属性

- モーフ名は添字ごとにmesh側の `targetNames` を優先し、欠けている名前はprimitive順で最初に見つかる
  同じ添字の名前で補う。どこにも名前がない場合は `morph_0` など元の添字から名前を付け、
  重複名には順に `_` を足す。
  パーサー、インポート用GLB、表情の参照解決でこの名前表を共有する。
  例えば先頭のモーフが空でも、復元後の添字1は引き続き `morph_1` を指す。
- 同一mesh内のprimitiveでターゲット数が異なるときは、全primitiveで参照できる個数に名前とターゲットを揃える。
- Resoniteは先頭primitiveのモーフ属性を基に全primitiveをマージする。NORMALまたはTANGENTの差分が
  一部で省略されているときは、元の差分を保持し、省略したprimitiveに頂点数分のゼロ差分を補う。
  座標補正の後に追記し、同じ頂点数ではゼロのVEC3アクセサを共用する。
  省略側に対応するベース属性がない場合や埋め込みBINがない場合は、そのターゲットの該当属性を全primitiveから外す。

### JoinIdenticalVertices対策

[ModelImporterの共通制約](avatar-conversion.md#modelimporterの共通制約)に対し、GLBでは追加UVで頂点を区別する。

`GlbMorphTargets.AddVertexGuardChannel` はモーフを持つprimitiveにVEC2 floatのTEXCOORDを追加する。
第1成分に頂点index、第2成分にprimitiveごとの番号を入れる。これにより、同一primitive内での
頂点結合に加え、基底形状が同じでモーフ差分だけが異なるprimitiveの `FindInstances` による統合を防ぐ。
診断には `--assimp-dump` の `movedVerts` を使う。VRM診断用に生成した一時GLBは前処理の失敗時も削除する。

## 座標系

- VRM0はUniVRMのReverseZ、一般的なVRM1はReverseXを前提とする。
- VRM0は条件を満たす階層へY180をベイクし、CenteredRootの不要なY180を防ぐ。
- VRM0のY180とVRM1のX反射では、補正後の逆バインド行列を専用のアクセサに保存する。
  同じ行列を使うスキンは補正結果を共有し、元のバッファ領域と重なる頂点カラーなどは元の値を保つ。
  VRM0で行列が外部バッファにある場合は、骨と行列の向きを揃えるためY180のベイクをスキップする。
- Blender VRMアドオン製VRM1は通常のglTF配置になる場合がある。
  親階層の行列または移動・回転・スケールを合成した脚の位置で
  `rightUpperLeg.x > leftUpperLeg.x` を判定する。上脚で左右を区別できない場合は足を使い、
  `MirrorXForProperHandedVrm1` でUniVRM規約へ合わせる。
- X反射ではtranslation、quaternion、IBM、POSITION、NORMAL、TANGENT、三角windingを一貫して変換する。
  VRM0のY180回転と反射を混同しない。
- 面は頂点番号の省略時も元の頂点順から復元し、stripの偶奇、fanの中心、疎アクセサの差し替えを
  反映して表側を保つ。反転した三角形リストには専用のアクセサを割り当てるため、同じ元データを
  参照する線や点は接続順を保持する。
- 疎形式の頂点・モーフでは、ベースと `sparse.values` の両方を反射する。
  ベースが省略された場合の暗黙のゼロはそのまま扱い、差し替え値のオフセットは専用のbufferViewから求める。
  反射した属性には専用のアクセサを割り当てる。同じ範囲を同じストライド・要素型で読む場合は
  反射結果を再利用する。これにより別々のモーフが差し替え値を共有しても二重反転せず、
  同じアクセサを参照する頂点カラーは元の値と範囲を保つ。
- バイナリを追記する前に、元の埋め込みバッファの宣言長で埋め込みbufferViewの範囲を検証する。
  コピーして引き継ぐ `sparse.indices` も、元のビュー内に指定個数のインデックスが収まることを確認する。
- コライダーオフセットは `AvatarModel.OrientationMirroredX` とVRM世代を考慮して変換する。

## VRMのアバター設定と表情取り込み

glTFメッシュのターゲット名と順序は、表情・口形を接続する前に復元する。
VRM 1.0 の `morphTargetBinds[].node` は同じメッシュを共有する各インスタンスを区別する。
インポート用GLBではメッシュ、humanoidボーン、VRM 0.xの一人称非表示の基準ボーンに一時的な子を加え、
読み込み直後に親Slotとノード番号を対応付けて子を取り除く。同名の装飾が骨より先に並んでいても、
リグとHead Proxyはhumanoidに指定されたノードを使う。スキンのjointと同名のノードはインポート用GLBで
別名にし、骨参照が確定してから各Slotの元の名前を復元する。複数のjointが同名なら、メッシュの
骨名表ではノード番号を含む別名で区別する。
モーフは各Slot上のRendererで復元する。同じメッシュの複数インスタンスは、表情から参照されていないものも
同じチャンネル順になる。口形・瞬き・感情表情は、名前が重複・省略されていても指定先のウェイトを駆動する。
欠落したチャンネルには空frameを割り当てる。特定したRendererで元の名前を解決できない場合は、
添字の繰り上がりによる誤接続を防ぐため、そのバインドを未解決とする。
シーンにインスタンスがないメッシュや対象Rendererを特定できないメッシュへのバインドも未解決として扱う。
メッシュの添字を照合するときは、口形の接続先の名前と添字も保存パッケージから確認する。

- リグの対応表はVRM humanoid mapから取得する。
- 視線の可動範囲は共通の `modular_avatar/EyeSwing`（VRM 0.x / 1.0ともに初期値4）から設定する。
  詳細は[共通アバター設定](avatar-conversion.md#アバターセットアップ)を参照する。
- ビセームと瞬きはVRM Expressionから構築する。

感情表情は `VrmExpressionAdapter` から共通の[表情システム](expression-system.md)へ渡す。
左右各0〜7の64通りの対応表に標準プリセットを固定番号で割り当て、ハンドジェスチャー・キーボード・
メニュー・外部APIから選択できる。番号と両手の優先順位は
[VRMの標準割り当て](expression-system.md#vrmの標準割り当て)を参照。
`ExpressionModel.GestureTable` はAnimatorを介さない固定Clip IDの表で、
`GesturePairCompiler` は解決済みClipだけを採用し、表の幅をシーン生成とメニュー分類へ渡す。
VRM 0.xの別名はパーサーでVRM 1.0名へ正規化する。`VrmExpression.IsCustom` を保持し、
標準プリセットと同名のカスタム表情が欠落プリセットの代わりに割り当たらないようにする。
瞬きや口形も標準プリセットから取得し、`blinkLeft` などの追跡プリセットと同名のカスタム表情はメニューから選択できる。
VRM0のカスタム表情 `Surprised` は例外として、名前の大文字小文字を区別せず番号6と驚きアイコンに対応させる。

標準番号の根拠はXWear Packager 0.3.4の
`IO/Runtime/Extension/ForVrc/VrcAssetTemplate/Resources/VrcAssetTemplate.asset` と
`VRC_FaceLayer_Template.asset`。前者は各感情をPoint・Peace・RockNRoll・Gun・Thumbs upへ対応させ、
後者は左右とも3〜7に遷移する。0〜2はEmptyクリップのIdleで、Left Handの後にRight Handを
weight=1のOverrideで適用する。生成済みFXの感情クリップは他の顔シェイプのリセット値も持つ。
ResoPonでは同じ優先順位を固定Clip参照として表し、空の右手は左手へフォールバックする。
欠落プリセットには空モーション相当の挙動を採用し、Animatorの履歴依存の状態保持は持ち込まない。

## VRM FirstPerson

- VRM 0.xのannotationは同じmesh indexを持つ全ノード、VRM 1.0のannotationは指定された1ノードが対象。
  明示指定と `Auto` のどちらも、モーフ復元と同じ対応表から対象Slot直下のRendererを取得する。
- annotationがないrendererは `Both` ではなくUniVRM準拠の `Auto` として補完する。
- VRM 0.xの `Auto` は `firstPersonBone` 自身とその子孫を非表示の対象にする。省略・負値の場合と
  VRM 1.0ではhumanoidの頭を使う。明示されたノードを特定できない場合は警告して非表示処理を省略する。

各flagの描画制御とheadless mesh生成は[共通のFirstPerson処理](avatar-conversion.md#firstpersonの描画制御)を参照する。

## SpringBone

コライダーはnodeと形状から共有し、VRM世代とorientationに応じてoffsetを変換する。
チェーンの根・ジョイント・コライダーはglTFのノード番号からインポート先を特定する。
同名の骨が左右にある場合も、指定した側に接続する。
VRM 0.xは指定された根の子孫をたどる。VRM 1.0は `spring.joints` に列挙された骨を対象とし、
指定ジョイントの間にある固定ノード、横枝、末尾より先の子は親の動きに追従する。
チェーン生成・テンプレート・Grabの設定は[揺れものの共通出力](avatar-conversion.md#揺れものの共通出力)を参照する。

## MToonからXiexeToon

- 基本マッピングは `Resonite.UnitySDK` のMToonコンバーターに合わせる。
- alpha mode、ZWrite、render queueはVRMの値を反映する。ただし、後述の半透明材質のCutout指定では上書きする。
- shade color、shading shift、shading toonyから256x256のShadowRampを生成する。
- MToonリムはXiexeToonの式に合わせて半値点と傾きを近似する。
- XiexeToonのoutline幅はオブジェクト空間で `値 * 0.01` のため、メートル値を100倍して設定する。
- OutlineMaskはGLB内画像を直接抽出し、VRM1の共有パラメータテクスチャでは緑チャネルを使う。

### 半透明MToon材質のAlpha / Cutout選択

VRM 0.x / 1.0のうち、解析後の `IsMToon=true` かつ `AlphaMode="blend"` の材質が対象。
元からOpaque / Cutoutの材質と、MToon以外の材質は対象外。
UnityPackage / Prefabにも同じ選択機能があり、対象の判定は[VRChatのマテリアル変換](vrchat-materials.md#半透明材質のalpha--cutout選択)を参照する。

GUI設定「半透明マテリアルの変換先を手動で選ぶ」は既定OFF。
ONの場合、VRMごとに対象材質があれば変換前に選択画面を表示する。
名前が空でない対象材質を名前順に並べ、各材質の初期選択はAlphaとする。
設定のON / OFFは保存するが、材質ごとの選択結果は保存せず、変換ごとに指定する。
対象がなければ選択画面を省略し、キャンセルするとその変換ジョブの準備を中止する。

| 選択 | 生成するXiexeToonの設定 | 表示上の意味 |
|---|---|---|
| Alpha（既定） | `BlendMode.Alpha`。ZWriteは元の `TransparentWithZWrite` に従う。RenderQueueは元の指定または通常の算出値 | 半透明の濃淡を維持。UIでは特定のライティングで光って見える場合があると案内 |
| Cutout | `BlendMode.Cutout`、`AlphaClip=0.5`、`ZWrite.On`、`RenderQueue=2450` | 透明 / 不透明の二値になり、半透明の濃淡や柔らかい境界は維持しない |

この選択でAlphaからCutoutへ変更する場合のしきい値は0.5に固定する。選択画面にしきい値の調整欄はない。
元からCutoutの材質には、VRMの `alphaCutoff`（VRM 0.xでは `_Cutoff` の値があれば上書き）を使い、未指定時は0.5。
この選択によって元の画像ファイルを書き換えたり、Emissionを無効化したりはしない。

CLIでは `--transparent-cutout <name>` を材質ごとに繰り返し指定できる。
従来の `--mtoon-transparent-cutout <name>` も互換エイリアスとして利用できる。
材質名は大文字・小文字を区別する完全一致で、未指定の対象材質はAlphaになる。
存在しない名前や対象外の材質名を指定しても、このオプションでは変更されない。
`--no-avatar` と併用してもマテリアル変換には適用する。

## 回帰確認

- VRM 0.xと1.0の両方を実変換する。
- Blender製VRM1ではCenteredRootの向きと左右を確認する。
- `--assimp-dump` でモーフの `movedVerts` が生データより大幅に減っていないことを確認する。
- `--inspect-verbose` でBipedRig、VRIK、FirstPerson renderer、DynamicBone、blendshapeを確認する。
