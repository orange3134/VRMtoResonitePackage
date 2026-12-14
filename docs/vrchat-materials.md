# VRChatのマテリアル変換

単独変換では[Prefab の参照](vrchat-conversion.md)から材質と Material Variant の継承元を解決し、`MaterialProperties.FromYaml` で保存済みの値を取り込む。
Unity 拡張では [EditorMaterials.Parse](../src/VrmToResonitePackage/Conversion/EditorMaterials.cs) が `avatar.json` の値から直接 [MaterialProperties](../src/VrmToResonitePackage/Formats/Vrchat/Materials/MaterialProperties.cs) を作る。
両経路とも `VrchatMaterialBuilder.ParseMaterial` がシェーダーを判定し、色、キーワード、数値、テクスチャと UV 変換を解釈する。
単独変換の `VrchatMaterialBuilder.Project` と Unity 拡張の `EditorMaterials.Project` は、材質とレンダラーの割り当てを [MaterialInput](../src/VrmToResonitePackage/Formats/Vrchat/Materials/MaterialInput.cs) にまとめる。`VrchatMaterialBuilder.Apply` が材質を生成して各スロットに設定する。割り当てがないスロットでは既存の材質を保持し、明示的な空参照では材質を外す。
lilToon は `m_Floats` を読む。Toon Standard と汎用変換では `m_Ints` も読み、名前が同じなら `m_Floats` を優先する。

## 変換先と材質の選択

動的テクスチャと複数材質の制約:

Ekuの `Takt_Screen` とMilfyの `SmartPhone_Screen` の第2レイヤーは、それぞれの `ScreenRT.renderTexture` を参照する。
RenderTextureはカメラ等の実行時出力であり、通常画像のデコーダーへ渡さない。
ベイク計画で明示的に警告し、該当する追加レイヤー・マスクの処理だけを除外する。
メイン画像自体が動的ならメイン画像のベイクを省略し、材質の色とUV変換を保持してメインテクスチャを未割当にする。
発光でも動的画像を入力から外し、利用可能な静的な発光マップやマスクを使う。
参照先が存在しない場合はUnityのnull/白フォールバックを維持する。動的画面の再現を実装したものではない。
画像デコードがnullを返した場合も、後続のNullReferenceExceptionではなく対象パスとGUIDを報告する。

Ekuの `Hair_Front` はUnityでも1サブメッシュに2材質（髪とfake shadow）が割り当てられている。
輪郭除外で追加するサブメッシュが既存の追加材質を奪わないよう、この場合は処理を保留する。
警告には材質数・サブメッシュ数を含め、入力自体の構成か変換途中の不整合かを切り分けられるようにする。

material variantは `m_Parent` chainをbaseから継承し、子の差分を上書きする。
Prefab の材質スロット、FBX の明示的な材質リマップ、variant の親は GUID と fileID の組で解決する。
例えば同じ `.mat` に通常の材質（fileID 2100000）と別の材質が保存されていれば、
それぞれの設定を使う。同じファイル内の親やテクスチャは、参照元のファイルを基準に解決する。
Prefab やシーン内に保存した材質もこの規則に従う。FBX インスタンスの材質を上書きする
ローカル fileID は、その上書きを記述した Prefab 内で探す。内側と外側の Prefab が
同じ fileID を使っていても、それぞれの材質を選ぶ。
同じ YAML ファイルの全スロットで文書の fileID 索引を共有する。Prefab の出現ごとに
識別子を分けた場合も、埋め込み材質のキーには元アセットの GUID を使う。
FBX `externalObjects` がない場合は、埋め込みmaterial名と `.mat` filename、diffuse texture basenameから
一意な対応を推定する。prefab rendererの明示overrideが最優先である。
Prefab側で `m_Materials` 配列を持つRendererは、空配列を含めて保存時のスロット数をその配列に合わせる。
FBXインスタンスの部分上書きでは未指定の材質を継承し、`{fileID: 0}` は指定スロットを空にする。
`m_Materials.Array.size` で縮めた後に派生Prefabが再び配列を広げても、削除した材質は復活しない。

### メイン画像とマスクの色空間

XiexeToon に元画像を直接割り当てるときは、TextureImporter から sRGB / Linear、
U・V のラップ方式、フィルターを引き継ぐ。複数のスロットで同じ画像と読み込み設定を使えば
テクスチャを共有する。法線は専用の Linear テクスチャを使い、影ランプは両軸を Clamp にする。

Toon Standard の金属度・光沢・遮蔽・輪郭幅や Standard の光沢をマスクへ焼き込む場合、
入力画像ごとに RGB をその色空間から線形値へ変換する。アルファは TextureImporter の
`Alpha Source` に従う。`Input Texture Alpha` は元画像の A、`None` は 1、
`From Gray Scale` は sRGB 変換前の RGB の算術平均を使う。8 ビット入力では端数を切り捨てる。
例えば RGB が (128, 64, 32) なら A は 74/255 になる。元画像を直接使う材質とベイクで同じ値を使う。
生成画像と出力の `StaticTexture2D.PreferredProfile` にはともに Linear を指定する。
たとえば同じ 8 ビット値 128 でも、sRGB の赤から取った金属度は約 0.216、
アルファから取った光沢は約 0.502 になる。

金属度・光沢の合成では、Unity の左下原点の UV で各マスクを読み、保存画像では上下の行順を戻す。
lilToon はメイン画像のサンプラー、Toon Standard は各マスクのサンプラーで入力を読む。
合成後の XiexeToon はメイン画像のサンプラーを使う。例えば上下に濃淡のあるマスクの
金属度だけを V 方向に +0.25 移動した場合、光沢は元の位置に残り、Clamp の端では端の値を保つ。
元画像のラップ方式とメイン画像の方式が異なる軸は、メッシュ UV 0〜1 の範囲で両入力を近似する。

同じ画像から複数のチャンネルを使う場合は一度だけデコードし、選んだチャンネルの変化から
ベイク範囲・解像度を決める。片方の画像を読めない場合は、そのチャンネルを既定の白（1）にして
もう一方のマスクと UV 変換を保持する。

### Unity 組み込み Standard

Unity 2022.3 の組み込みシェーダーでは、Standard（金属度）の fileID は 46、
Standard (Specular setup) の fileID は 45。親からシェーダーを継承した材質にも同じ規則を適用する。
法線・遮蔽・発光・反射マップは、すべてメッシュの UV0 に `_MainTex` のタイリングとオフセットを一度適用して読む。

- シェーダーを切り替えた後も、以前の `_Surface`、`_Cull`、`_ColorMask` などが材質に残る。
  Standard の変換では宣言された入力だけを読み、背面カリングと RGBA の書き込みを使う。
  遮蔽は `_OcclusionMap` の G を読む。独自シェーダーのチャンネル指定は Standard に引き継がない。
- `_SPECULARHIGHLIGHTS_OFF` と `_GLOSSYREFLECTIONS_OFF` は、それぞれ直接光のハイライトと環境反射の切り替えに使う。
  保存されたキーワード一覧がある場合はその状態を優先する。XiexeToon では前者を `SpecularIntensity`、後者を `Glossiness` で近似する。
- 金属マップ有効時は R がそのまま金属度になる。XiexeToon では `Metallic=1` とし、無効にしたバリアントでは保存された `_Metallic` に戻す。
- 金属度と光沢に同じマップの R・A を使う場合、Unity はそのマップ自身のサンプラーで読む。
  メイン画像と U・V のラップ方式および基本解像度での補間方式が一致すれば元画像を共有する。
  異なる場合は R・A を元のサンプラーで読み直し、XiexeToon のメインサンプラー向けに焼き込む。
- 光沢は有効なマップの A × `_GlossMapScale`。光沢源がアルベドの A の場合は元の A を読み、色のアルファは掛けない。
  このとき Cutout・透明材質のメイン画像の A は 1 にして、表面の不透明度を `_Color.a` で制御する。
  反射マップとアルベド A のキーワードが両方無効の場合は `_Glossiness` を使う。
- Specular setup の RGB は既存の XiexeToon 向け近似に従い、反射率ひとつに集約する。

### VRChat/Mobile/Toon Standard

- 通常版と Outline 版は `USE_NORMAL_MAPS` で法線を切り替える。発光はベースパスで常に評価され、
  発光色の RGB と `_EmissionStrength` で明るさが決まる。色は線形化してから強度を掛ける。
  画像があるときは `_EmissionUV` の UV0 / UV1 を引き継ぎ、色だけの発光には白画像を使う。
- 加算 MatCap は元画像の RGB と `_MatcapStrength` を使う。画像をクリアした場合の既定値は白。
  乗算モードやマスクが付いた親材質からも有効フラグを継承し、子でマスクなしの加算に戻すと変換できる。
- 遮蔽と輪郭幅のチャンネル抽出後も元画像のラップ方式とフィルターを保持する。
  Toon Standard は法線と発光に個別のサンプラーを使うが、XiexeToon の描画では両スロットに
  メイン画像のサンプラーが適用される。元画像ごとの設定が異なると、補間や端の描画に差が出る。

### 半透明材質のAlpha / Cutout選択

GUIの「半透明マテリアルの変換先を手動で選ぶ」はUnityPackage / Prefabにも適用する。
アバター選択後、そのアバターのrenderer、主FBX、追加FBXのマテリアル参照から対象を列挙する。
材質variantの親を解決した後の `LilToonInfo.AlphaMode="transparent"` が対象で、
通常変換で `XiexeToonMaterial.BlendMode=Alpha` になる材質を選べる。lilToon以外も同じ判定を使う。
FakeShadow、Opaque、既存のCutout、premultiply（ResoniteのTransparent）、Additive、Multiplyは対象外。

同名材質を区別するため、スタンドアロン版の GUI は `Assets/.../Name.mat` などの論理アセットパスを表示する。
Unity 拡張では `avatar.json` の材質を同じ基準で判定し、番号と材質名に、存在すればパスを添える。
番号は材質配列のインデックスに 1 を足した値で、Bake 後にパスのない材質も個別に選べる。
初期選択はすべてAlpha。設定のON / OFFは保存するが、材質の選択は変換ごとに行う。
既存の設定JSONの `PromptMtoonTransparentBlendMode` 名は互換性のため維持する。

CLIは `--transparent-cutout <name|path|guid>` を繰り返して指定する。
論理パス・GUIDは個別の材質を指定し、材質名では一致するすべての対象材質を指定する。
いずれも大文字・小文字を区別する完全一致。従来の `--mtoon-transparent-cutout` は同じ処理の別名。
未指定材質や対象外の材質は通常の変換結果を維持し、`--no-avatar` でも選択を適用する。

Cutoutを選んだ材質は、元の材質・テクスチャの解析とベイクを終えた後に、
`BlendMode.Cutout`、`AlphaClip=0.5`、`ZWrite.On`、`RenderQueue=2450` に設定する。
このオプションでAlphaからCutoutへ変更する場合のしきい値は、元の `_Cutoff` や材質variantの継承値によらず0.5に固定する。
元からCutoutの材質は、継承を含む元のしきい値（未指定時0.5）を引き続き使う。
これはlilToon Inspectorの描画モード切替に合わせた値である。
`Assets/lilToon/Editor/lilInspector/lilPropertyGroupDrawerBaseSetting.cs` の
`DrawRenderingModeSettings` はCutout / FurCutoutへの変更時に `_Cutoff=0.5`、
Transparent / Fur / FurTwoPassへの変更時に0.001を設定する。MultiもCutout系のモード1/5で0.5になる。
毎描画時の固定ではなくモード変更時の代入なので、変更後に手動調整した材質は別の値を持ち得る。
`lilMaterialUtils.SetupMaterialWithRenderingMode` 自体ではこのしきい値の再設定は行わない。
元のテクスチャやEmissionは変更しない。半透明の濃淡は透明 / 不透明の二値になる。

`PrefabSceneSmoke/TransparentMaterialChecks` は両入力形式で対象一覧、同名材質の個別選択、
variantの継承値より優先する0.5固定、未選択・対象外材質の保持、CLI互換・GUI引数の受け渡し、
生成パッケージのinspectと再読込後の材質設定を確認する。

### Unity-Chan Toon Shader 2

UTS2 はメインテクスチャとその UV 変換を `_MainTex` から読む。Lyphos 1.10 のように
同じマテリアルに非表示の `_BaseMap` が保存される場合もある。シェーダーがパッケージ外に
あるときは保存済みの `_utsVersion` (2.x) で識別する。マテリアルバリアントでは省略された
`_MainTex` を親から継承し、明示された null は未設定として扱う。

Lyphos の頬が使う UTS2 の `NoOutline/ToonColor_DoubleShadeWithFeather_Transparent`
は色描画パスでアルファブレンドと ZWrite Off を固定する。保存された Standard 用の
`_Mode` や `_SrcBlend` はこのパスの描画設定に影響しない。シェーダー同梱時は
色描画パスを読み、外部参照の場合は同シェーダーの GUID から Alpha と既定キュー 3000 を復元する。

### lilToon

- headless変換ではUnity editor bakerを実行できない。直接表現できるpropertyとtexture transformを保持し、
  必要なmaskやchannel合成だけを画像処理する。
- lilToon の第1法線マップ `_BumpMap` は、メイン画像の UV 変換を適用した座標に、自身のタイリングと
  オフセットを適用する。XiexeToon の法線マップはメッシュ UV から直接読むため、出力の倍率は
  `mainScale * bumpScale`、移動量は `mainOffset * bumpScale + bumpOffset` とする（各軸別）。
  メイン画像をベイクした場合も、材質バリアントの継承・上書きを解決した元のメイン設定を使う。
  法線の強度 `_BumpScale` は別に `NormalScale` へ渡す。
- `_Main2ndTex` / `_Main3rdTex` はXiexeToonに対応slotがないため、静的UV0レイヤーを
  `VrchatMaterialBuilder.MainTexture.cs` でmain → 2nd → 3rdの順に焼き込む。lilToonの `lilBlendColor` と
  Resonite.UnitySDKのmain texture bakeを参考に、Normal/Add/Screen/Multiply、color、texture alpha、
  blend mask、scale/offset/angle、cutout/transparentのlayer alpha modeを反映する。
  RGBはlinear空間で合成してsRGBへ戻し、alphaはgamma変換しない。
  maskはshaderと同じmain UVを使う。TextureImporterのsRGB・wrap・point/bilinear設定を読む。
  Alpha, blend and color-adjust masks share the main texture's wrap U/V and point/bilinear
  sampler settings (`sampler_MainTex`), while retaining each mask's own sRGB decode.
  Layer textures retain their own samplers; the gradation lookup uses linear clamp.
  出力はUV0の1タイルを表す。MainTexture の倍率を等倍にし、サンプリング位置を合わせるための
  オフセットをベイク画像と一緒に保持する。
  メイン画像、レイヤー、マスク、発光のCPU合成では、Unityと同じ左下原点でUV変換とサンプリングを行う。
  保存画像は上から行が並ぶため、読み書きの際に行順を反転する。例えば高さ4画素のRepeat画像に
  Vオフセット +0.25 を設定すると、出力の先頭行には入力の最下行が来る。
  Bake resolution follows transformed texel density, including negative tiling and layer rotation.
  For a W×H layer scaled by (sx, sy) then rotated by angle a, the UV0-axis densities are
  |sx| (W |cos a| + H |sin a|) and |sy| (W |sin a| + H |cos a|).
  各軸で変化する入力の最大密度を切り上げた値を、共通グリッド探索の最小幅とする（最低1画素）。
  色補正・レイヤー合成・アルファ用の各マスクでは赤のみ、SDF の影強度ではアルファのみを調べる。
  例えば赤が一定のアルファマスクは、高倍率でタイリングしてもメイン画像の必要解像度を増やさない。
  Point の境界と Bilinear の画素中心を照合する。整数周期の Repeat では出力側の原点も移動できる。
  90度単位の回転では入力軸と向きを入れ替え、斜めの回転は固定原点と投影密度で近似する。
  Point 入力を Bilinear 出力に焼くときは、Point 入力の密度の4倍を目安に格子を探す（各軸8192画素まで）。
  例えば Point の白黒2画素を一定色の Bilinear メインに重ねると、横8画素に焼くことで、
  黒から白への補間区間が UV 幅 1/2 から 1/8 に縮まる。同じ判定を発光画像の合成にも使う。
  Point 出力に両方式の入力がある場合は、Point の境界位置を保ち、Bilinear の濃淡に必要な画素数を確保する。
  横256画素分の Point 模様に2画素の Bilinear レイヤーを重ねる例では、横256画素で両方を保持できる。
  Blend/color-adjust masks use main ST; alpha masks use main ST composed with mask ST.
  Gradation lookup dimensions do not describe spatial UV density. If required density is
  nonfinite or exceeds 8192 texels on either axis, reject the bake with a warning and retain
  the original main texture, tint and ST via the existing failure path, rather than downsampling.
  元の画像と共有マテリアルを変更しない。無効レイヤーは無視し、variantの差分・明示nullを保持する。
  別UV、decal、view/time依存や個別lightingなど静的画像で再現できないレイヤーは警告して除外する。
  UDIMやUV0の1タイル外へ異なる絵柄を配置する用途は、この画像合成では再現しない。
- ベイクの要否は `LilToonMainTextureBakePlan` で判定する。参照は
  `Resonite.UnitySDK/Assets/ResoniteSDK/MaterialConverters/Custom/lilToon/LilToonXiexeConverter.cs`
  の `GetMainTexture`。処理単位を独立して選び、対象外のレイヤーがあっても他の処理を妨げない。

  | 設定 | ベイク判定とColorの扱い |
  |---|---|
  | 1stの `_Color` のみ | ベイクせずXiexeToon.Colorに保持する |
  | HSVGが既定値以外／gradation強度が非0 | 1stの色補正をベイクする。color-adjust maskも適用する |
  | 2nd／3rd無効 | そのレイヤーの画像・カラーをベイクしない |
  | 2nd／3rd有効、画像あり | UV0のみベイクする。別UVは警告して除外する |
  | 2nd／3rd有効、画像なし | UV指定によらず白画像×レイヤーカラーとしてベイクする |
  | AlphaMaskのmodeが非0、画像あり | 色のベイクとは独立してアルファをベイクする |
  | AlphaMaskのmodeが0／画像なし | アルファマスク処理を行わない |
  | 色ベイクあり | 1st／対象2nd／対象3rdのカラーを一度だけ合成し、XiexeToon.Colorは白へ戻す |
  | アルファのみベイク | Color.aをマスク前に焼き込み、XiexeToon.ColorのRGBを保持してalphaだけ1へ戻す |

  アルファマスクは色処理後の独立した処理として適用する。Replace/Multiply/Add/Subtract、
  `_AlphaMaskScale` / `_AlphaMaskValue`、main UVに対するmask STを反映する。
  Tint alpha must precede the mask even without a color bake: texture alpha 0.8,
  tint alpha 0.5 and an Add mask of 0.3 produce 0.7. Applying tint after the mask
  instead produces 0.5; Replace/Add/Subtract do not commute with tint multiplication.
  Alpha-onlyのときは空の2nd/3rd配列でも処理でき、mask解像度も出力解像度の選択に使う。
  HSVG・gradation・mask・UVModeはmaterial variantで継承し、明示0/nullで無効化できる。
  GUIDが残っていても実ファイルがない参照は、SDKの `Material.GetTexture` が返すnullと同じ扱いにする。
  アルファマスクが欠落している場合や画像をデコードできない場合は、警告してマスクの適用を省く。
  有効な色レイヤーがあれば、その色とアルファを合成する。アルファマスクだけを焼く予定だった場合は、
  元のメインテクスチャ、材質の RGBA、UV の倍率・オフセットを保持する。
  欠落したmain/layer画像は警告してshader既定の白として扱う。
  色補正マスク、グラデーション画像、第2・第3色レイヤーの画像とブレンドマスクは、
  デコードできない場合も個別に lilToon の既定値（白）を使う。レイヤー色、ほかの画像、
  アルファマスクの合成は続行する。
  ベイク失敗時は元のtexture・Color・STへ戻し、白への変更だけが残らないようにする。
- legacy `VRChat/Mobile/Toon Lit` はvertex colorを使わないため、XiexeToonでも無効にする。
- lilToon の通常モード（`_ShadowMaskType=0`）では `_ShadowStrengthMask.r` が影の強さに掛かる。
  XiexeToon の `ShadowRampMask.r` はランプの縦座標 V を選ぶ。UnitySDK の lilToon 変換と同様に、
  強度マスク未指定時は白（V=1）を割り当てる。横方向のランプには既に `_ShadowStrength` を含む。
  `Bitmap2D` で生成する場合は保存画像の上端（y=0、V=1）に本来の影色を、
  下端（y=height−1、V=0）に白を置く。中間行は線形 RGB で影色と白を補間してから sRGB に符号化する。
  強度マスク自体の sRGB/Linear は入力の TextureImporter から引き継ぐ。黒い影・強度1なら、
  線形マスクの R=128/255 で選ばれる行は sRGB で約187/255 になる。
  マスクのない XiexeToon の V=0 とは区別する。
  lilToon は強度マスクをメイン UV で線形補間・Repeat サンプリングする。XiexeToon は
  元の UV0 とメインテクスチャのサンプラーを使うため、静的なメイン UV のタイリングと
  オフセットを強度マスクへ焼き込み、出力のマスク変換は等倍・移動なしにする。
  メインが Point の場合や入力と出力の画素中心がずれる場合は、細かい格子で線形補間を近似する。
  半画素移動した白黒の縞が全体で平均化されるのを防ぐため、追加サンプルが必要な軸には
  原則として元の密度の3倍以上を使う。上限は1軸8192画素で、上限付近では細部の再現精度が落ちる。
  再現範囲は UV0 の1タイルで、
  タイル外の表示はメインのラップ設定と焼き込んだ模様の周期に依存する。
- `_ShadowBorderMask` は各段の影境界に効くため、UnitySDK と同様に `OcclusionMap` で近似する。
  lilToon は境界マスクもメイン UV で読む。XiexeToon の OcclusionMap には独立したサンプラーと
  UV 変換があるため、元画像の色空間を保ち、Bilinear・Repeat とメインのタイリング・オフセットを設定する。
  同じ画像がメインにも割り当てられていても、それぞれのフィルターとラップを保持する。
  `_ShadowBlurMask` は RGB で各段のぼかしを変える。XiexeToon の単一ランプにはこの個別指定や
  `_ShadowMaskType` の Flat / SDF モードの照明方向を直接表す入力がない。
  Flat（1）では赤が通常の法線と顔向けの照明の混合比を表す。変換後は通常の法線で近似し、
  白のランプマスクで `_ShadowStrength` を保つ。SDF（2）では左右の距離情報とは独立に
  アルファが影の強度を表すため、メイン UV で読んだアルファを線形値のままランプマスクの赤に保存する。
- 通常版 lilToon の第1影と第2影は同じランプで線形色空間で合成する。
  第2影の境界とぼかしには `_Shadow2ndBorder` と `_Shadow2ndBlur` を使い、
  境界色・境界幅と全体の影強度も適用する。MA と同じ横128画素の中心でサンプリングし、
  XiexeToon の sRGB ランプへ保存する。材質バリアントの省略値は親から継承する。
  親にも色指定がなければ lilToon 2.4.1 の既定色（第1影 RGB 0.82/0.76/0.85、
  第2影 RGBA 0.68/0.66/0.79/1）を使う。第2影の alpha を 0 にするとその寄与だけが消える。
  lilToonLite は影色をテクスチャで指定するため、この既定色の対象外。
  この変換の対象は照明に応じた影色で、UV位置で変わる `_Shadow2ndColorTex` の模様は含まない。
- MatCapはAdd modeかつblend maskなしの場合だけ変換し、color alphaとtexture alphaをRGBへ焼き込む。
- lilToon emissionは `_EmissionBlendMask` がある、または `_EmissionMainStrength>0` で
  main画像がある場合に `VrchatMaterialBuilder.EmissionTexture.cs` でCPU合成する。
  `_EmissionMap` 単独なら既存画像・ST・UVを保持し、不要な再ベイクをしない。
  main画像は成功したmainベイクの画素を再利用し、HSVG・2nd/3rd・alpha maskの結果を含める。
  その場合はベイク済み MainTexture のオフセット、補間とラップを使う。
  mainベイクなし／失敗時は元のmain画像とSTを使う。
  SDK同様、mainの `_Color` はmainベイクに含まれた場合だけ画像側へ反映される。
- 合成はUnitySDKのmultiply layer方式を使う。linear RGBで、発光画像（欠落時は白）へ
  `lerp(1, mask.rgb, mask.a)` と `lerp(1, main.rgb, clamp01(_EmissionMainStrength) * main.a)`
  を乗算する。mask/mainがない場合はその因子を1とし、出力alphaは発光画像のalphaを保持する。
  マスクと main の乗算後、発光画像の元の色空間（画像なしなら sRGB）で RGB に alpha を一度だけ掛け、
  その色空間を出力テクスチャにも設定する。Linear の赤 0.5、alpha 0.5 は、単独でも白マスク付きでも
  赤 0.25、alpha 0.5 になる。UnitySDK の合成先は既定の sRGB テクスチャだが、ResoPon は
  Linear 入力に白マスクを追加しただけで明るさが変わらないよう、合成後も Linear を保つ。
  `_EmissionColor`・blend・fluorescenceの補正は引き続きmaterial側で行い、画像には重ねて適用しない。
  これはSDKの静的近似であり、lilToon実描画の全発光モードを再現するものではない。
- 発光画像・発光マスク・メイン画像はそれぞれの ST と色空間を使う。発光画像は自身の Wrap と Filter を使い、
  `_EmissionBlendMask` は lilToon と同じくメイン画像の Wrap U/V と Filter を使う。
  メインが Clamp、マスクが Repeat の材質でも、合成後の発光画像にマスク両端の色が残る。
  マスクの ST は material variant から継承できる。
  出力解像度は各入力の変換後のtexel密度を満たす大きさにし、8192を超える軸や不正なSTは
  警告してベイクを中止する。XiexeToon の発光はメイン画像のサンプラーを使うため、
  U・V 各軸の出力ラップ方式に合わせて、合成範囲と材質に設定する倍率・オフセットを決める。
  出力が Clamp なら、各 Clamp 入力の UV が 0〜1 を通る区間（MirrorOnce 入力なら −1〜1）の
  和集合を覆う範囲に焼く。その外側は端の色を保持する。例えば倍率 0.5、オフセット −0.25 の
  Clamp マスクは、メッシュ UV の 0.5〜2.5 の間で変化する。
  出力が Repeat なら、発光画像・マスク・メイン画像が同時に繰り返す範囲をベイクし、その逆数を出力の倍率に使う。
  例えばマスクの X 倍率が 0.5、発光画像の X 倍率が 1 なら、メッシュ UV の 2 単位分を焼き、出力を 0.5 にする。
  Mirror 入力は往復で 1 周期と数える。異なる周期を合わせるために広げる軸は、金属度・光沢と同じく
  元の1タイルの4倍（小画像では64画素）かつ8192画素までとする。
  Mirror 出力は Mirror 入力の折り返し位置、MirrorOnce 出力は原点と端での停止を確認する。
  倍率 0 または軸に沿って一定の入力は範囲を制限しない。出力ラップで再現できない場合は警告し、
  下記fallbackに戻す。発光画像があれば元画像・ST・UVを保持する。
  成功済みmainベイクは既存の1タイル画像とグリッドのオフセットを引き継ぎ、
  mainベイク自体のタイル外の制約は上記main処理の説明に従う。
  実在する発光画像が非UV0の場合は、UV0のmask/mainとの合成を警告して省略し、元の発光画像・STを保持する。
  合成不要／失敗時のfallbackは `_EmissionMap`、`_EmissionBlendMask`、
  `_EmissionMainStrength>0` のmain texture、白の順で、実際に取り込めた画像を使う。
  破損した発光画像の UV 指定は使わず、読めた mask/main は UV0 で合成する。
  読める mask/main がなく発光画像だけが残る場合は、その画像の ST と UV を保つ。
  単一の mask/main に戻す場合は元画像の ST を設定し、発光画像がないときの白を基準に
  上記の乗算係数を画像化する。出力 alpha は 1。ワールドでの補間とラップは XiexeToon の
  発光スロットが共有するメインサンプラーに依存する。
  `EmissionBakeChecks` で画素値・独立ST・alpha・色空間・強度・欠落参照・variant・
  ベイク失敗時のfallback、正負のタイル外UVにおける発光画像の周期、
  パッケージ保存画像・inspect・再読込を確認する。
- `_EmissionMap_UVMode` はmaterial variantから継承し、明示0でUV0へ戻せる。
  発光mapを使う場合はUV0/UV1を `XiexeToonMaterial.EmissionUV` へ渡し、mapのSTを保持する。
  mask/main/白へのfallbackでは発光mapのUV設定を引き継がずUV0を使う。
  実DLLの `EmissionUV` は範囲0〜1で、参照shaderの `XSHelperFunctions.cginc` も
  0ならUV0、それ以外ならUV1を選ぶ。lilToonのUV2/UV3/Rim（2/3/4）や不正値を
  そのまま渡さず、実際に発光mapがある場合に警告してUV0へ戻す。
  UnitySDKの値の単純転送とはここを意図的に変えている。UV2/UV3/Rimの再現は未対応。
  `EmissionUvChecks` でvariant継承、明示0、共有画像、ST、無効化、画像解除時のfallback、
  未対応値、パッケージ保存・inspect・再読込後のUV設定を確認する。
- 既知の lilToon は Outline シェーダー名または `_UseOutline` で輪郭の有効状態を決める。
  非 Outline 版にも輪郭幅や色の宣言があるため、それらの保存値だけから有効と推定するのは
  シェーダーを特定できない場合に限る。省略した値は親材質から継承する。
  親にも指定がなければ、通常版の輪郭幅は 0.08、色は sRGB (0.6, 0.56, 0.73)、
  Lite 版は 0.05 と (0.8, 0.85, 0.9) を使う。UnitySDK と同じく
  `_OutlineEnableLighting` が正なら XiexeToon の Lit、0 なら Emissive にする。
  通常版と Lite 版が頂点法線で輪郭を押し出す場合、lilToon はスキニング後の法線をその長さのまま使い、XiexeToon は正規化する。
  ResoPon は初期ブレンドシェイプの法線差分を適用し、骨姿勢・ウェイト・bind pose から Unity 単位の法線長を求める。
  各サブメッシュで長さが正の頂点法線を平均し、輪郭幅に掛ける。例えば幅 1 の衣装で平均が 0.183 なら、保存幅は 0.183 になる。
  同じ材質を複数箇所が使っていても、必要な幅が違う箇所には材質を分ける。
  サブメッシュ数を超える材質スロットには、Unity が重ね描きする最後のサブメッシュの倍率を使う。
  頂点間の幅の違いと装着後のポーズ・表情の変化は、保存時の平均幅で近似する。
  テッセレーション版は輪郭の押し出し前に法線を正規化するため、この補正を省く。
  頂点色で輪郭方向を指定した場合と、通常版で輪郭方向テクスチャを指定した場合も対象外。Lite 版はこのテクスチャを使わない。
  近距離では両シェーダーの距離補正が異なるため、同じ視線距離でも幅に差が残る。
  lilToon は `_OutlineWidthMask` の赤を、メイン画像のタイリング・オフセットと Bilinear・Repeat で読む。
  XiexeToon の `OutlineMask` は独自のサンプラーで UV0 を直接読み、UV変換のフィールドを持たない。
  メインのUV変換が恒等なら元画像とその色空間を保持し、変換がある場合はUV0の1タイルに
  赤の線形値をベイクする。輪郭幅マスク自身のタイリング・オフセットは使わない。
  小数タイリングでは、タイル外の繰り返しは元の周期と異なる場合がある。
- lilToon Rimは表現差が大きいため変換せず、`RimIntensity=0` とする。

### 幅0の輪郭線と目の裏面

lilToonの `_OutlineDeleteMesh=1` は、マスク適用後の幅がほぼ0の頂点を含む輪郭線の面を
描画しない。XiexeToonは幅0でも反転した面を描画するため、目の裏面などが暗い面として
表に出ることがある。幅を0にするだけでは防げない。

`VrchatMaterialBuilder.OutlineExclusions.cs` は明示されたこの設定をmaterial variantから継承し、
main UVのscale/offsetと、lilToonのlinear-repeat・LOD 0サンプリングで判定する。
メッシュのUVは左下原点なので、上から並ぶデコード画像の行を読む際にVを反転する。
`abs(_OutlineWidth * 0.01 * mask.r) < 0.000001` となる頂点を含む三角形を、
同じ表面設定で輪郭線だけを無効にした材質のsubmeshへ移す。面自体は削除しない。
元の頂点、UV、法線、skin、blendshape、既存material indexは保持し、共有mesh/providerや
元材質を変更しない。全三角形が対象なら材質だけを差し替える。
FirstPersonメッシュ生成前に実行し、追加submeshもFirstPersonの材質設定へ引き継ぐ。

設定なし・明示0は対象外。VRChat経路では頂点カラーを取り込まないため、
`_OutlineVertexR2Width` が非0の場合は警告してこの補正を省略する。
材質数とsubmesh数が異なるrendererも、追加submeshへの誤割り当てを避けて省略する。

回帰事例: NoraMiaree 1.0.0の `EyesBackSideSurface_off` が動かす目の裏側の66三角形は
すべてマスク0だった。修正前の保存パッケージでは輪郭線付き材質で描画されていた。
検証では保存後の材質割り当てだけでなく、全頂点と表情差分、面の集合が維持されることも確認する。

### 制服の金属マスクとMatCapを照合する例

Plum (Sailor) Variant の `JK_Uniform` と `JK_Skirt` では、Unity、MA、ResoPon の
metallic はいずれも 0.8。lilToon は `_MetallicGlossMap` の R をこの係数に掛ける。
元 PNG の R はスカートで全画素が 0、上着で約 89.4% が 0 だった。ワールドの
Renderer が参照する XiexeToon を ResoLoop で調べると、MA には合成済みの
`MetallicGlossMap` があり、修正前の ResoPon 版では未割当だった。布の反射を調べる際は
係数に加えてマスクの割当とチャンネルを確認する。画像全体の画素比率はメッシュの表面積とは異なる。

ResoPon は反射が有効な lilToon 材質で、金属マスク `_MetallicGlossMap` と滑らかさマスク
`_SmoothnessTex` の R を、それぞれ XiexeToon の R と A に格納する。各入力の
TextureImporter の sRGB 指定で線形化し、出力は Linear。片方だけがある場合、他方の
チャンネルは 1。金属度と滑らかさの係数は材質側で掛ける。材質バリアントは親のマスクと
UV 設定を継承でき、明示的な空参照でマスクを解除できる。
シェーダー本体がある場合は宣言名を使い、本体を含まないパッケージでは参照 GUID を
lilToon 2.4.1 の材質用シェーダー52種と照合する。Lite と通常版、Outline、FakeShadow も区別する。
宣言の手前のコメントや空白・改行は読み飛ばす。既知の lilToon では、ファイル名に
`Outline` が含まれていても、輪郭線の判定には宣言名と材質設定を使う。
シェーダー変更後も Unity は古いプロパティを材質に残すことがある。VRChat Mobile の
Toon Lit / Toon Standard、既知の UnityChanToonShader、Unity 組み込みシェーダーは
その参照を優先する。バリアントで参照を省略した場合や親と同じ参照を書き出した場合は
親の変換方式を継承する。回帰テスト用のシェーダー宣言と材質は自作で、外部素材の追加はない。
既知のシェーダーでは、省略したブレンド係数、AlphaToMask、カリング、ZWrite、描画キューに
宣言時の値を使う。例えば Lite Cutout は背面カリング・キュー2450、通常版 Transparent は
両面・キュー2460になる。親材質のブレンド係数と AlphaToMask は個別に継承し、
子材質でキューだけ変更してもブレンドモードを維持する。
通常の上書きブレンド（One / Zero）では、lilToon の描画パスに従う。Cutout は
`_AlphaToMask=0` でも `_Cutoff` 未満の画素を破棄し、Opaque は `_AlphaToMask=1` でも不透明になる。
Transparent パスを上書きブレンドに変更した場合も元のカットオフを使う。
Multi / MultiOutline は保存されたキーワードでアルファ判定を選ぶ。キーワード情報が省略された場合は
`_TransparentMode` または親材質の設定を使う。Refraction は UnitySDK と同じ Alpha で近似する。
DstColor / Zero は、描画先の色に入力色を掛ける XiexeToon の Multiply に変換する。
通常版で反射設定が省略された場合は、滑らかさ 1、反射率 0.04、スペキュラーとそのトゥーン化は有効。
材質バリアントは親の値を継承し、明示的な 0 で上書きできる。
ネイティブ Texture2D の展開や画像のデコードが失敗した場合も、失敗したチャンネルだけを 1 にする。
未対応形式や不正な画素データのネイティブ Texture2D は、取り出せなかった参照として記録する。
メイン画像に指定されていた場合も、同じ材質の有効なマスクは変換を続ける。
材質のテクスチャ参照は、`.asset`、`.mat`、`.anim`、`.controller` に埋め込まれた画像も
格納先の GUID・fileID・型で解決する。同じ画像を複数の材質が使う場合は展開した PNG を共有する。
`.unitypackage` に参照先のメタデータしか含まれない場合も、ほかのマスクの読み込みを続ける。削除済みの fileID や
対応外の型は空参照として扱い、RenderTexture は動的入力としてメイン画像のベイク判定に渡す。
XiexeToon が参照するメインテクスチャには、元画像・ベイク画像ともに Unity の U/V ラップと
フィルターを設定する。埋め込み Texture2D の `m_TextureSettings` が単一の
`m_WrapMode` を持つ場合は両軸に使い、軸別の指定がある場合はその値を優先する。
ベイクしないメイン画像が Unity で Linear 指定なら、XiexeToon の画像にも Linear を指定する。
Unity のテキスト形式の Texture2D では `image data` がバイト数、`_typelessdata` が画素列である。
バイナリ形式では `image data` フィールドから画素列を取得する。

単一マスクまたは両マスクの UV 変換が同じときは、その変換をメイン UV の変換と合成して
出力材質に設定する。U/V 軸ごとに共通変換を判定し、Repeat 軸は位相が異なっても共通の
タイリングを材質に残せる。例えば4096画素の2枚が縦4倍でオフセットだけ異なる場合、
縦4096画素にオフセットを焼き、材質の縦タイリングを4倍にする。片方のマスクの赤がその軸に沿って一定、
またはタイリングが0なら、そのチャンネルは元のオフセットでサンプリングし、
もう片方のタイリングとオフセットを材質に残す。Clamp の境界も元の位置に保たれる。
Repeat で倍率が異なる場合は両方が一巡する周期を使う。例えば 0.5 倍と -0.75 倍は、
出力のタイリングを 0.25 倍とし、1枚に正方向2周期と逆方向3周期を収める。
Clamp で両チャンネルの変換が異なる場合は、それぞれの入力 UV が 0〜1 を通る区間を
両方含む範囲に焼く。例えば金属度が UV −1.5、光沢が UV 2 で切り替わる場合も、
二つの境界とその外側の端の色を保持できる。
Repeat の周期や Clamp の焼き込み範囲を広げる場合、必要な画素数は元の1タイルの4倍（小画像では64画素）かつ
8192画素までとし、超過時は警告して1タイルに近似する。その他の異なる変換は
メイン UV の1タイル内で個別にサンプリングする。UV の V=0 は保存画像の下端に対応する。
分離できない変換で必要解像度が1軸8192画素を超えた場合、その軸を8192画素に抑えて警告し、
両チャンネルを保持する。この場合は細かい模様の解像度が下がる。
Point の場合は両入力の画素境界がそろう最小の格子を軸ごとに探す。例えば2画素の
マスクの片方を 0.25 タイルずらすと、合成画像には4画素が必要になる。Repeat の両入力に
共通する端数オフセットは材質側で保持できるため、Point の境界位置もその分だけ移動できる。
Bilinear では線形補間の傾きが変わる画素中心を合わせる。Repeat 軸で両入力の周期が
1タイルに収まるときは、焼き込み位置と出力材質のオフセットを一緒にずらせる。これにより、
2画素の白黒マスクを 0.25 タイルずらした場合も、両チャンネルの濃淡をタイル境界まで保持する。
画素位置を合わせるための探索は、軸ごとに必要密度の4倍まで（小画像では64画素まで、全体の上限は
8192画素）とする。その範囲でそろわなければ警告を出す。原点を移動できる軸では必要密度の4倍まで、
固定原点では密度に応じて3～17倍の奇数倍を使って近似する。いずれも1軸8192画素までとする。
両入力が整数周期の Repeat 軸では、上限内で格子がそろわなくても、UV 1単位あたりの画素数が
多い入力に格子の間隔と位置を合わせる。例えば2画素の金属度と8192画素の光沢を組み合わせたとき、
光沢の白黒の縞が半画素ずれの補間で一様な灰色になるのを防げる。
例えば2画素の Point マスクの片方に 1/1024 タイルのずれがあるとき、合成幅は8画素になる。
繰り返す入力でタイル外まで同じ見た目になるのは、入力の周期が出力と一致するときに限る。
Plum の上着、スカート、鞄、飾りは金属マスクだけを使う。再変換後のパッケージでは
4 Renderer から保存画像までの参照をたどり、全画素で R が元のマスクの線形値と
8ビットの量子化誤差内で一致し、A が常に 1 であることを確認した。
スカートの元画像は4096×4096で、赤は全画素で一定のため、合成後の1×1画素で同じ値を表せる。

この上下には乗算の MatCap（blend 0.659、色の alpha 0.5）と加算の第2 MatCap
（blend 1、色の alpha 0.3）がある。ワールドの MA 版は第1テクスチャを参照し、
ResoPon 版の Matcap は空だった。XiexeToon の単一スロットではこの2層の合成を直接指定できない。
法線強度は Unity と ResoPon が 1.8、MA が 1 だった。比較では各 Renderer の
`Materials` がその時点で指すコンポーネントを採取する。MA の共通設定用マテリアルも
同じ型なので、型だけで選ぶと描画に使う値を取り違える。

参照範囲はユーザーの prefab・材質・マスクのローカル照合、lilToon 2.4.1 の
金属度・MatCap の計算、Resonite.UnityShaders（aa22eff）の XSToon のチャンネル定義。
この調査から配布物に加えた外部コードや素材はない。

### Plum の髪の影を比較する例

`Hair` の第1材質と `Hair_Base` は同じ `Plum_Hair` を参照する。
lilToon 2.4.1 の第1影は境界 0.60・ぼかし 0.08、第2影は境界 0.35・ぼかし 0.40。
影の強さは 0.5、第3影の色の alpha は 0。MA 0.0.49 は `lilToon2Ramp.Convert` を使い、
両方の影色を含むランプを生成する。修正前の ResoPon では第1影だけを使っていたため、
この設定ではランプの横座標 0.56 まで同じ影色だった。

ワールドの Renderer から `ShadowRamp` を特定し、対応する両パッケージから画素を読み出した。
暗端・中央・明端の RGB（8ビット）は MA が `E4D2E9 / F0C3D5 / FFFFFF`、
修正前の ResoPon が `F1A3C8 / F1A3C8 / FFFFFF`。ここでは MA の強度マスクは未割当で
上下端のランプは同色。Plum_Hair の強度・境界・ぼかしマスクはいずれも未割当。
第2影対応直後の ResoPon の保存画像を上端原点でデコードすると、上端は全画素白で、
下端に影色が入っていた。白マスクを割り当てた状態ではこの影色を参照できなかった。
ランプの行順修正後は白マスクで選ぶ上端の暗端・中央・明端が MA と一致する。
横128画素のうち118画素で RGB が完全一致し、残りのチャンネル差は最大 1/255。
この RGB は髪のベース色やワールド照明を合成する前の色である。
毛先を比較するときは描画モード（MA は Opaque、ResoPon は Alpha）と
`OutlineAlbedoTint`（MA は false、ResoPon は true）も別々に確認する。

### 変換経路をまたぐ回帰の確認

- 材質バリアントの検証では、機能の有効状態と画像参照を別々に継承させる。
  発光なら「親で画像を設定して発光を無効、子では有効化だけ」と「親で発光を有効にして画像なし、
  子では画像を指定」の両方が、同じ発光画像を直接設定した材質と一致するのが期待値。
  子が画像を明示的に解除する場合は、画像のプロパティ自体を省略した場合と区別する。
- 画像を直接使う経路と焼き込む経路は、同じ UV でサンプルして比較する。例えば横2画素の
  白黒画像を Bilinear・Repeat、U オフセット 0.25 で使うと、U=0 と 0.5 で黒と白になる。
  白の乗算マスクを追加してメインや発光のベイクを通してもこの差は残るのが期待値。
  `MaterialEquivalenceChecks` は元画像とベイク画像を同じメッシュ UV で読み、RGB は線形色に戻して比較する。
  発光・MatCap・法線の親子材質も実際の参照解決を通す。`EmissionBakeChecks` では出力パッケージ内の
  白黒画素と、再読込したメイン・発光のオフセット 0.25 をそれぞれ検証する。
