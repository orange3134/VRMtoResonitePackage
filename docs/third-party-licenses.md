# 外部ソース・素材のライセンス管理

配布の著作権表示と許諾文は [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md) に集約する。
ソースの移植、画像、生成物へ再構成したグラフも確認する。
通知のコミットは照合した参照元の版であり、最初に参照した版を断定するものではない。

## 開発用の pstack

Codex 用に [mdsmithaustin/pstack の固定版](https://github.com/mdsmithaustin/pstack/tree/8e48105aba17c2c878fbbbb48e6135fc46d5e1fe/skills) の `skills/` を `.agents/skills/` に配置する。
原版は [cursor/plugins の pstack](https://github.com/cursor/plugins/tree/main/pstack)。移植版のルートの MIT 許諾文は
[`PSTACK-LICENSE.txt`](../.agents/skills/PSTACK-LICENSE.txt) に保存した。
派生元の表示は [deslop](../.agents/skills/deslop/CREDITS.md) と [pr-recap](../.agents/skills/pr-recap/CREDITS.md)、
同梱フォントの許諾文は [Excalifont の OFL 1.1](../.agents/skills/pr-recap/scripts/sketch/vendor/OFL-Excalifont.txt) にある。
更新時は固定版、これらの通知、追加された第三者素材を照合する。配布範囲は開発用リポジトリで、ResoPon のビルド・実行には使用しない。
同じディレクトリの [resopon-avatar-regression](../.agents/skills/resopon-avatar-regression/SKILL.md) は、このリポジトリの検証手順を基に作成した ResoPon 独自のスキル。pstack の更新対象から除く。

## 使用範囲

Unity の右クリック変換は Unity Editor 2022.3 の公開 API で Prefab のインスタンス化、GameObject の読み取りとメッシュ・マテリアル・アニメーションの取得を行う独立実装。拡張の配布対象はメニューと情報取得の C# スクリプト、共通型（`src/ResoPon.Contracts/` の `Avatar*.cs` と `ConversionMessage.cs` の計 5 本または `ResoPon.Contracts.dll`）、`ResoPonLogo.png`。Unity のサンプルコード、Editor DLL、検証用アバターは含めない。

ロゴは YOUR さん制作。デスクトップ版の `Application/Desktop/Images/logo.svg`（導入コミット `9b9c155`）を白色・背景透過の PNG に加工し、Unity 拡張の `tools/unity/Editor/ResoPonLogo.png` として配布する。2026-12-14 にプロジェクト管理者が、作者表記を残して Unity 拡張向けに加工・公開再配布できることを確認した。作者表記は導入手順と [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md) に残す。EXE に含める画像は従来の SVG で、PNG はソース配布と VPM ZIP に含める。ZIP には LICENSE.md と THIRD-PARTY-NOTICES.md を同梱する。[VPM のカタログ仕様](https://vcc.docs.vrchat.com/vpm/repos/)は形式のみを参照し、ZIP 生成処理は独自に実装した。

`ResoPon.Core` と `ResoPon.Contracts` は既存の変換処理と入力型を分割して単一 EXE に含める。AssetsTools.NET の参照先は Core に移した。共通入力型に外部依存はなく、分割による第三者コードの追加や通知対象の変更はない。

VPM ZIP の `Tools~/ResoPon.exe` には同じリリースの単一 EXE をそのまま同梱する。配布経路が増えるため、EXE 内の埋め込み通知と ZIP 直下の `THIRD-PARTY-NOTICES.md` の両方を確認する。新たに取り込む外部コードや依存関係はない。

同梱前の `ProductVersion` 検査とテスト用データの生成では、Microsoft の [PE 形式](https://learn.microsoft.com/windows/win32/debug/pe-format) と [VS_VERSIONINFO](https://learn.microsoft.com/windows/win32/menurc/vs-versioninfo)、[String](https://learn.microsoft.com/windows/win32/menurc/string-str) の構造を参照した。Python 標準ライブラリで独自に実装し、外部のコードや実行ファイルをテストに取り込んでいないため、追加の配布通知はない。

変換ウィンドウの配置では、Unity がユーティリティウィンドウの位置を保存・復元する条件を UnityCsReference 2022.3 で確認した。参照範囲は [EditorWindow.cs](https://github.com/Unity-Technologies/UnityCsReference/blob/2022.3/Editor/Mono/EditorWindow.cs) と [ContainerWindow.cs](https://github.com/Unity-Technologies/UnityCsReference/blob/2022.3/Editor/Mono/ContainerWindow.cs)。コードの取り込みはなく、追加の配布通知はない。

FBX・VRMの表情順と独立したPrefab Rendererの初期ウェイトの復元は、本リポジトリの解析結果と
インストール済みResoniteのMeshX APIによる独立実装。登録アバターのUnity採取値はローカルで照合し、
回帰試験には自作のメッシュとウェイトを使う。追加の外部コード・アバターデータは配布しない。
名前のないVRMモーフの復元、描画ノードと保管Slotが同名の場合の口形接続、
退化面・分割辺・折れ目・未使用頂点の表面照合も、自作のVRM・三角形で検証した。
共有メッシュの表情接続はVRM 1.0仕様（3942748）の `morphTargetBinds[].node` と `index` の意味に基づく独立実装。
揺れもののジョイント選択は同版の `VRMC_springBone-1.0` の `springs[].joints` の定義を参照し、
自作の階層と実行対象のFrooxEngineで検証した。仕様の文章・コード・モデルの追加同梱はない。
FBXの単位換算には既存のAssimp依存を使用し、自作メッシュをUnity Editor 2022.3.22f1で
インポートして寸法を比較した。追加の外部ソース・テスト素材は取り込んでいない。
一人称表示も同版のVRM 0.xと1.0のmesh annotation定義に基づき、ノードの対応付けには既存のGLB前処理を用いる。
空のRendererの照合はインストール済みのMeshX APIと自作の採取データで検証し、第三者のコードや素材の同梱は増えない。
同名Rendererの照合、親FBXの単位補正、描画面ゼロの判定を含む回帰試験には、自作のノード・メッシュ・採取値を用いる。
主FBXが別モデルの子になる配置も自作のPrefab階層で検証する。外部コード・素材の追加はない。
使用骨の比較器はUnity 2022.3 Editorと既存のMeshX APIで採取した骨参照・頂点ウェイトを照合する独立実装。
登録アバターのFBX、インポート設定、骨配列、検証出力はローカル検証だけに使用する。
FBXの頂点ウェイト処理は、自作スキンをUnity 2022.3.22f1に取り込んだ実測値を基に独立実装した。
テスト用FBXの生成には既存参照のAssimpを使用する。追加の配布依存・第三者通知はない。
短い骨配列の判定は同じウェイト処理と既存のFBX接続解析を再利用する。同名の骨の回帰試験は
自作モデルにテスト内で枝を追加し、既存のAssimpで出力する。一括変換と口形照合の回帰試験にも自作の入力を使用した。
途中の未使用骨の復元、兄弟位置と統合先の照合、保存姿勢の単位換算には既存の解析値と自作の配列・階層を使う。
登録アバターと Unity の採取値はローカルでの照合に限り、外部コード・素材の取り込みや配布依存の追加はない。
Merge Armature の追跡は既存の変換計画と保存階層を使い、連続統合・親変更を自作の階層で検証する。
兄弟順の復元、骨格テンプレートの整理、コライダーの照合は既存の解析処理と
インストール済み FrooxEngine の型・公開 API を使う。寸法の再計算には既存の Assimp 依存を使う。
回帰テストは自作の入力を使い、登録モデルの頂点や配置の採取結果はローカル検証に限る。
外部の実装やテスト素材は取り込まず、追加の第三者通知はない。
カスタム表情の名前衝突と未配置メッシュの接続は自作VRMで、LocalDBの鍵回復は一時フォルダの模擬鍵で検証する。
FBXの単精度配列・初期ウェイトと視点比較の部分的な採取欠落は、既存の自作FBX・視点データの値を変えて検証する。
VRMのmeshとprimitiveに分かれたモーフ名の補完は既存の名前解決処理を拡張し、自作のGLBで検証する。
逆バインド行列と頂点カラーの保存領域が重なる場合の向き補正も、自作のGLBで検証する。追加の第三者通知はない。
GLBチャンクの読み書きは既存のVRM処理を共通化し、埋め込み画像・外部バッファ・未知のチャンクの区別を自作のバイト列で検証する。
頂点・行列・三角形と画像の参照範囲も既存の実装を共通化し、宣言長と末尾の整列を自作のGLBで検証する。追加の第三者通知はない。
バイナリFBXの読み書きはリポジトリ内の既存実装を統合した。シーン外の同名レコードと整数IDの格納幅を検証するFBXは自作の合成データで、追加の第三者通知はない。
名前と番号による口形・まぶたの解決、および再採取時の構造比較の検証は、既存のテストシーンと自作JSONで行う。追加の外部コード・素材は取り込まない。
Prefabの材質スロット数・空参照・FBXからの継承の回帰試験には、自作のPrefabと材質を使う。追加の第三者通知はない。
FBX配置の表示状態とウェイト配列の縮小・再拡張も、同じリポジトリの自作Prefab・FBXを使って確認する。
モデルルートと同名の子を区別する fileID の回帰試験は、この自作 FBX とメタデータにノードと ID を追加している。

VRMのリグと一人称表示の実変換確認には、Polygonal Mind制作の
[100Avatars](https://github.com/PolygonalMind/100Avatars/tree/ff07c2ad0017819c4e5366656ee1e5bcc4029bd4)
のCrimsom、WireFriend、CactusBoy（Voxel版）をローカルで使用した。各VRMの作者欄はPolygonal Mind、
ライセンス欄はCC0。配布元の `CCLicense.md` はCC BY 4.0で、READMEには原形での販売に関する記載がある。
元データ、変換パッケージ、Unity採取物はローカル検証にだけ使用する。変換処理と回帰テストは独立実装。
同時起動とGUIの一部失敗時の検証にも、同じCrimsomとCactusBoyを使用した。
インポート待機と数値設定は既存の変換処理と.NET標準APIを使った独立実装で、追加の第三者通知はない。

VRM 1.0の左右判定と面の表裏の処理は、自作の骨・メッシュで検証した独立実装。
モーフと頂点カラーの記憶領域共有、コンポーネントの同名フィールド、未解決のリグ参照も自作データで検証した。
ノード変換、疎アクセサ、プリミティブの頂点順、省略したモーフ属性の扱いはKhronosの仕様の定義を参照した。
モーフ属性の補完テストには自作の三角形と差分データを使用した。
仕様本文・サンプルコードの同梱はない。[glTF 2.0.1（8e798b0）](https://registry.khronos.org/glTF/specs/2.0/glTF-2.0.html)

| 参照元 | 対象と確認範囲 |
|---|---|
| Avatar Expression Editor | コントローラー判定。著作権表示と許諾文をソース・配布物に保持。[入力資料](controller-gestures.md)参照 |
| FaceEmo | VRChat表情の検出と選択処理の移植、標準 Prefab 3点の同梱。[取り込み資料](vrchat-expression-import.md)参照 |
| Resonite.UnitySDK | MaterialTuner、LilToonConverter、VrchatMaterialBuilder、ShaderPropertyFallbackConverter、ベイク計画。MToon・lilToon変換を照合 |
| Unity Editor 2022.3.22f1（887be4894c44）/ Resonite.UnityShaders（aa22eff、MIT） | ローカルの `UnityStandardInput.cginc`・`UnityStandardCore.cginc` と Editor で作成した材質から、組み込み Standard の参照 ID・既定値・UV・反射と不透明度に使うチャンネルを確認。`XSFrag.cginc` と `XSLightingFunctions.cginc` で金属マップのサンプラーと出力側の係数を照合。同じファイル内の材質とテクスチャの参照 ID は、Editor で自作・保存した Prefab から採取した。変換処理とテスト材質は独立実装し、両シェーダーのソースや素材は配布しない。追加の第三者通知はない |
| Unity Editor 2022.3.22f1（887be4894c44） | 自作材質のシェーダーを切り替え、保存された旧プロパティと `Material.HasProperty` の結果を比較。`UnityStandardInput.cginc` で遮蔽チャンネル、`UnityStandardBRDF.cginc` と `UnityGlobalIllumination.cginc` で反射のキーワードを確認。テスト材質は自作で、Unity のソース・素材や追加の配布依存は取り込んでいない |
| Unity Editor 2022.3.22f1（887be4894c44）/ Resonite.UnityShaders（aa22eff、MIT） | 自作 Prefab の材質 fileID、TextureImporter の None・FromGrayScale の画素値、Clamp 画像の両端を Editor で実測。`XSFrag.cginc` で発光がメインサンプラーを使うことを確認。参照解決・アルファ処理・発光の座標計算とテストは独立実装で、外部コード・素材の追加はない |
| VRChat SDK Base 3.10.6 / Resonite.UnityShaders（aa22eff、MIT） | ローカルの Toon Standard 通常版・Outline 版、`VertexFragment.cginc` と `Helpers.cginc` で法線キーワード、発光・MatCap の入力と既定値を確認。Xiexe の `XSFrag.cginc` と `XSLightingFunctions.cginc` でサンプラーと MatCap の RGB 参照を照合。変換処理と回帰テストの材質・画像は自作し、SDK のコードや素材は同梱しない |
| VRChat SDK Base 3.10.6 / Resonite.UnityShaders（aa22eff） | Toon Standard の `SAMPLE_MASK` と `VRCAtlasingShim.cginc` で金属度・光沢のチャンネルと UV 変換を確認。合成は既存の ResoPon のベイク処理を共用。上下の濃淡を持つ回帰画像は自作し、両 SDK のコード・画像の追加はない |
| Resonite.UnitySDK（fa7ff92d4） | `Texture2DConverter` の入力色空間・ラップ方式・Point フィルターの設定先、`LilToonXiexeConverter` の発光・MatCap の RGB×alpha 処理と合成先を仕様参照。白マスクの有無で色空間を保つ処理、メイン画像の共有、マスクの色空間変換と回帰画像は自作。外部コード・素材の追加はない |
| Resonite.UnityShaders（aa22eff、MIT）、lilToon 2.4.1（e698a2f、MIT） | `XSHelperFunctions.cginc` でメイン・法線・発光・反射・遮蔽の UV 変換が個別であることを照合。第1法線の参照座標は lilToon の `lil_common_frag.hlsl` と照合した。UV 変換の合成と共通のベイク格子には既存の ResoPon の計算を使用。比較用の画像と材質も自作し、外部コード・素材の追加はない |
| Resonite.UnitySDK（fa7ff92d4）、Resonite.UnityShaders（aa22eff）、lilToon 2.4.1（e698a2f） | lilToon 変換のマスク既定値、Xiexe のランプ座標、lilToon の強度・境界・ぼかしマスクを仕様参照。`lil_common_frag.hlsl` で通常・Flat・SDF の強度チャンネルを照合し、変換とテスト材質は独立実装した。保存画像の行順はローカルで測定した。追加の外部コード・素材の同梱はない |
| lilToon 2.4.1（e698a2f、MIT、lilxyzw） | メインレイヤーを90度回転させたときのサンプリング方向を `lil_common_functions.hlsl` の `lilRotateUV` と照合。UVと画像の行順の変換は独立実装し、テスト画像は色帯から生成した。外部コード・画像の追加はない |
| lilToon 2.4.1（e698a2f）/ Resonite.UnityShaders（aa22eff） | 通常版・Lite 版の輪郭処理、`lil_tessellation.hlsl` と `XSGeom.cginc` の法線正規化を参照。初期モーフでの法線補間は自作メッシュを Unity 2022.3.22f1 で描画して確認し、輪郭幅の計算とテストを独立実装。シェーダーや検証用アバターは同梱しない |
| lilToon 2.4.1（e698a2f）/ Resonite.UnityShaders（aa22eff） | 輪郭幅マスクについて `lil_common_vert.hlsl`・`lilGetOutlineWidth` と XSToon の `XSVert.cginc`・`XSGeom.cginc` の UV、赤チャンネル、サンプラーを照合。変換は既存のマスク合成処理を共用し、回帰材質は自作。外部コード・画像の追加はない |
| lilToon 2.4.1（e698a2f）/ Resonite.UnitySDK（fa7ff92d4） | 通常版・Lite 版の輪郭幅と色の既定値をシェーダー宣言で、輪郭の有効条件と照明の判定を `LilToonXiexeConverter.UpdateOutline` で照合。変換とテスト材質は自作し、外部コード・素材の追加はない |
| lilToon 2.4.1（e698a2f）/ Resonite.UnitySDK（fa7ff92d4） | 通常版・Lite のフラグメント処理、`lil_replace_keywords.hlsl` の Multi キーワード、SDK の `LilToonXiexeConverter.GetBlendMode` の屈折近似を仕様参照。描画モードの判定とテスト材質は独立実装で、外部コードや素材の同梱はない |
| lilToon 2.4.1（e698a2f）/ Resonite.UnityShaders（aa22eff） | シェーダー宣言名・反射プロパティの既定値、金属度・滑らかさ・影強度・影境界のチャンネル、UV とサンプラーの選択を仕様参照。発光マスクがメインサンプラーを使うことを `lil_common_frag.hlsl`・`lil_common_macro.hlsl`、Xiexe の発光スロットでの共有を `XSFrag.cginc` で照合。マスク合成・UV とサンプリング位置の計算は独立実装。Unity YAML の Texture2D は face-emo（829f9dd）のテスト用アセットのフィールド構造を照合し、自作の画素データで検証。Plum の素材もローカル照合のみで、追加のコード・素材・許諾文の同梱はない |
| Unity 5.6.7f1 の型情報 | 埋め込み Texture2D の共通ラップ設定のフィールド名を照合。型情報の転載・同梱はなく、Clamp の区間計算とテスト材質は自作。[TypeTreeDumps の参照版](https://github.com/AssetRipper/TypeTreeDumps/blob/739b3f97077502d2a004ee55a7c87ca28428f18a/StructsDump/editor/5.6.7f1.dump) |
| lilToon 2.4.1（e698a2f） | VrchatMaterialBuilder.MainTexture.cs とレイヤー処理。lil_common_functions.hlsl 等の色補正・グラデーション・アルファマスク・合成。`lts.shader` で色補正・第2／第3レイヤーの画像とマスクの既定値、`lil_common_macro.hlsl` で各レイヤーのサンプラー選択を照合。ベイク解像度の計算、デコード失敗時の処理と回帰テストは自作で、追加のコード・素材の同梱はない |
| lilToon 2.4.1（e698a2f、MIT、lilxyzw） | `LilToonShaders.cs` に `Assets/lilToon/Shader` の材質用シェーダー52種の宣言名、メタファイルの GUID、描画設定の既定値を記録。ソースに出典、配布通知に対象範囲を記載。回帰テストの材質は自作 |
| lilToon 2.4.1（MIT, lilxyzw） | `Shader/ltspass_bakeramp.shader` の第1・第2影と境界色の補間を `VrchatMaterialBuilder.SampleLilToonShadow` に移植。`lts.shader` の既定色と Lite のプロパティ宣言を仕様参照。ソースに出典、配布通知に対象ファイルを記録。回帰画像は自作で、シェーダーとアバター素材は同梱しない |
| Unity-Chan Toon Shader 2.0.9 | Unity Technologies Japan、Unity-Chan License 2.0。シェーダー宣言、メインテクスチャの参照先、NoOutline 透明シェーダーの GUID と色描画パスの状態を確認し、変換を独立実装。シェーダーのソースは同梱しない |
| Lyphos 1.10（Kocha_no_omise） | 作者規約 Ver1.00 に基づき、ユーザー提供の Ex・Fa のマテリアル、口の初期値、音素の共有先、BodyのFBXチャンネル名、保存メッシュの名前・頂点変位をローカルで照合。チャンネル名の復元は既存のFBX読み書きを用いた独立実装で、回帰試験のFBXは合成データ。無音時の接続処理と信号試験も独立実装。アバター、画像、変換パッケージは配布物・テストコードに含めない |
| UniVRM / MToon | VrmParser の MToon 0.x → 1.0 変換。MToon10Migrator のシェーディング範囲・中心変換 |
| Modular Avatar | VrchatSkinRetargeter の bind pose 補正。数式の互換実装と大規模なコード移植は区別し、参照元 MeshRetargeter のMIT通知を保持 |
| Modular Avatar for Resonite | AvatarSetup の識別グラフ、SpringBoneSetup、MeshLoadingSetup、LoadingStandInSetup、LoadingFallback.png、UnityNativeMeshのMeshX変換規約。構成・設定の移植と素材の再利用 |
| AssetsTools.NET | UnitySerializedAssetsのバイナリSerializedFile・type tree読み取り。NuGet 3.0.5を同梱しMIT通知と内包LZ4のBSD-2-Clause通知を保持 |
| .NET | native application host。SelfContained=false でもEXEに含む。[公式ホストパッケージ](https://www.nuget.org/packages/Microsoft.NETCore.App.Host.win-x64/11.0.0)のMIT表示を確認 |
| xxHash | UnityModelFileIdResolver.XxHash64 の round・merge・avalanche。4バイト末尾は符号なしで扱い、UTF-8名での符号拡張を防ぐ。参照実装のBSD-2-Clause通知を保持 |

`LoadingFallback.png` は modular-avatar-resonite の
`Resonite~/ResoniteHook/MA.Gadgets/resources/loading_standin.resonitepackage` 内の画像とバイト一致する。
SHA-256 は `30a0bc21f298c2e75427245468405849b6c7ea67eb9ced14ecbc5dc1ef3eabb3`。
生成アバターへのライセンスコメント追加は行わず、出典と許諾文はソース・配布物側に保持する。

Unity 拡張の Manual Bake 連携では [NDMF](https://github.com/bdunderscore/ndmf) 1.15.1 の
`Menus.cs`、`AvatarProcessor.cs`、`BuildContext.cs`、`AssetSaver.cs`、エラー報告の型を参照し、
プロジェクトに導入済みの API を呼び出す。NDMF の `COPYING.md` は MIT、Copyright (c) 2023-2024 bd_ (and other contributors)。
未保存アセットの扱いは NDMF 1.15.3 の `VisitAssets.cs` も参照し、Unity の API で複製と参照の検査を実装した。
検証には [Modular Avatar](https://github.com/bdunderscore/modular-avatar) 1.19.5 の Bone Proxy も使用した
（コードは MIT、Copyright (c) 2022 bd_、`Editor/images` は別条件）。
連携とテストは独立実装で、これらのソース・ライブラリ・画像を取り込まず、配布物の通知対象は増えない。

Unity のメッシュ取得と外部プロセスへの受け渡しの設計では modular-avatar-resonite の
`1ec58b5`（MIT、Copyright (c) 2025 bd_）の `Editor/SerializeAvatar/AvatarSerializer.cs`、
`Editor/ResoniteBackendRunner.cs`、`Resonite~/ResoniteHook/Puppeteer/conversion/` の `RootConverter.cs`、`MeshTranslator.cs`、`MeshRenderer.cs` を参照した。
メッシュのバイナリ形式と MeshX の構築処理は ResoPon 独自の実装。PhysBone はプロジェクトに入っている VRChat SDK の型を使う。
検証環境は Unity 2022.3.22f1、VRChat SDK 3.10.7。参照先のコードや SDK は同梱せず、配布物の通知対象は増えない。

VPM での起動方法の比較には、同プロジェクトの配布版 `0.0.49`（MIT、Copyright (c) 2025 bd_）を参照した。
[ResoniteBackendRunner.cs](https://github.com/bdunderscore/modular-avatar-resonite/blob/927ef650bf16def9e8561b7aa3a57ccf2711c60b/Editor/ResoniteBackendRunner.cs) は Unity の `PackageInfo.resolvedPath` を基準に、Windows では `ResoPuppet~/Launcher.exe` を別プロセスで起動する。
[Launcher.cs](https://github.com/bdunderscore/modular-avatar-resonite/blob/927ef650bf16def9e8561b7aa3a57ccf2711c60b/Resonite~/ResoniteHook/Launcher/Launcher.cs) が `Puppeteer.dll` を読み込み、`RunBatch` を呼ぶ。
VPM カタログの SHA-256 と照合した ZIP 内の `Launcher.exe` は Authenticode 未署名だった。Windows の警告の有無は未検証。
この比較でソースやバイナリの取り込みはなく、既存の通知に変更はない。

PhysBone の部位別係数、分岐骨の選択、深さ別の半径、カプセルの球配置は
modular-avatar-resonite の `1ec58b5`（MIT、Copyright (c) 2025 bd_）の
`Editor/SerializeAvatar/Dynamics.cs` と `Puppeteer/conversion/Dynamics.cs` を参照した。
半径カーブの最大深度を求める対象と、回転前の全高からカプセルの球数を決める仕様も
同じ2ファイルで確認した。コライダーの正の半径は 1 mm 未満でも MA がそのまま使用することを確認した。
除外 Transform の適用範囲は同版の Unity 側 `CollectBones` で確認し、ResoPon の既存の骨探索に反映した。
これらの境界値の処理と回帰テストは ResoPon で独自に実装した。
NDMF `a5b86ee`（MIT）の `VRChatPlatformExtensions.cs` では PhysBone の設定項目の対応を確認した。
PhysBone の有効状態は同ファイルと MA の `AvatarSerializer.cs`、`Puppeteer/conversion/Dispatch.cs`
で受け渡しを確認した。Unity YAML の読み込みと共有骨の割り当て順は ResoPon の独自実装である。
同ファイルで仮想末端がある場合のキー時刻の補正を、MA の `Dynamics.cs` で部位判定に使う
2つの階層の優先順を確認した。補間・階層解決と回帰テストには ResoPon の既存実装を使用した。
カーブ評価は既存の ResoPon の補間処理を再利用する。ユーザーの Plum prefab とワールドの値は
ローカル比較に使用し、配布物とコミットにはアバターデータを含めない。
Collider の所有 Transform の追跡は、同じ prefab の Bone Proxy と保存パッケージで確認し、
既存の PhysBone 参照解決を共用した。追加の外部コード・素材は取り込んでいない。
兄弟ボーンの登録順は同版の MA の親パスによる並べ替えと Plum の保存結果で比較した。
半径の基準骨はインストール済み FrooxEngine Beta 2026.11.30.1384 の `EnsureValidData` と
`Simulate` で確認した。変換処理とテストは独自実装で、エンジンのコードは同梱しない。
テンプレート名から動的変数名を生成する構成は同版の `Dynamics.cs`、
テンプレートの有効状態を駆動する部分は `Puppeteer/filters/DynBoneAutoEnableFilter.cs` を参照した。
生成するコンポーネント構成は既存の Modular Avatar for Resonite の MIT 通知に含める。
DV 名の初期化順序への対処は、保存値の比較をもとに ResoPon で実装した。
実行環境の FrooxEngine にある `ValueTextFormatDriver<string>` を使用する。
実ボーン側の `Dynamic Bone` という子スロット名は同版の `Dynamics.cs` でも確認した。
選択フィールドと各バインディングの直下への配置は、指定された階層に合わせて実装した。
単位の異なる Bone Proxy の検証では Modular Avatar `54197df5` の
`Editor/BoneProxyProcessor.cs` で親変更と `matchScale` の動作を確認した。
FBX 単位の補正処理と回帰用の階層は ResoPon で独自に実装した。
PhysBone の所有元に連動する有効状態は、実行環境の FrooxEngine の
`MultiBoolConditionDriver` で所有元側の `Slot.ActiveSelf_Field` を読み、`DynamicBoneChain.EnabledField` を駆動する独自実装である。
FBX 配置の合成と生成コライダーの判別はリポジトリ内の解析・比較処理と合成 prefab で検証した。
子ボーンの上書きは既存の Unity オブジェクト ID 解決とインポート時のパスを使って実装した。
unpack 済みの骨の照合と、有効なコライダーの配置に関する回帰試験は既存の自作 FBX・prefab を拡張した。
EditorOnly の所有元を持つコライダーの扱いは、既存の prefab インスタンス解析と自作の入れ子 prefab で検証した。
無効なコライダーの扱いはインストール済み FrooxEngine.dll の `DynamicBoneChain.Simulate`
による静的参照の読み取りを確認した。エンジンの実装コードは取り込んでいない。

`Application/Desktop/Images/ResoPon.png`、`.ico`、`loading.svg`、`arrow.svg` は作者が自作と確認済み。
Modular Avatar の `Editor/images` はMITの対象外だが、本アプリには含めていない。

## Unity参照データの採取ツール

[vrctomのUnity用エクスポーター](https://github.com/halby24/vrctom/tree/983995e2372c30b07828b88644b971912ffb68a1/tools/unity)
（commit `983995e2372c30b07828b88644b971912ffb68a1`、[MIT](https://github.com/halby24/vrctom/blob/983995e2372c30b07828b88644b971912ffb68a1/LICENSE)）は
Unityの解決値を比較用JSONに採取する設計の参照元。ResoPon側の採取・比較は独立実装で、
vrctomのコード、依存物、アバター素材、取得済みの期待値は移植・同梱していない。
開発用エクスポーターはUnity Editor APIを利用し、VRChat SDKはローカル検証用プロジェクト側で利用する。
いずれもResoPonの配布EXEには同梱しない。検証手順は[Unity参照データとの比較](unity-reference-tests.md)。

実アバターを照合する際の素材・採取JSON・利用条件の確認記録は `.local/` または
`.tmp_verify/` に保持する。検証専用にPython公式のembeddable packageを展開する場合も、
同梱の `LICENSE.txt`（PSF Licenseと内包コードの通知）を残し、版と入手元をローカルに記録する。
これらを製品・リポジトリへ取り込まない検証では、配布用の第三者通知の追加対象にはしない。
口形は実行環境の `DirectVisemeDriver` と `DynamicVisemeDriver` の公開フィールドに割り当てる独立実装。
ローカルの reso-decompile（5b2c91380）と FrooxEngine 2026.12.17.1160 で接続と加算の仕様を確認した。
未装着時の表情メニューは、同じ参照版の `Grabbable`、`UserRootComponent`、`InteractionHandler` などで
つかんだときの親変更とメニュー登録の流れを確認した。標準コンポーネントと自作の表情グラフを使い、
外部コードの取り込みや第三者通知の追加はない。
FX の回帰テストは自作 YAML を使い、
実アバターのコントローラーやクリップ、Resonite のコンポーネント実装は配布物に取り込まない。
規約PDFのローカル確認に使うpypdf等の補助ツールも同様に、取得版・出典・ハッシュと
同梱ライセンスをローカルに保持する。再検査スクリプトはPython標準ライブラリだけを使い、
規約確認用ライブラリを製品依存やテストの必須依存へ追加しない。

解決済みv2の採取はUnity 2022.3の
[InstantiatePrefab](https://docs.unity3d.com/2022.3/Documentation/ScriptReference/PrefabUtility.InstantiatePrefab.html) と
[GetCorrespondingObjectFromOriginalSource](https://docs.unity3d.com/2022.3/Documentation/ScriptReference/PrefabUtility.GetCorrespondingObjectFromOriginalSource.html)
等の公開API仕様を参照した独立実装。ドキュメントのサンプルコードやUnity実装を転載していない。
Variantのスモークテスト用メッシュ・材質・Prefabもテスト内で自作し、第三者のアバターは同梱しない。
ResoPon側のv2ダンプ・再検証runnerも独立実装で、本リポジトリのPrefab graphと既存の
FBXメタデータ解析APIを呼ぶ。外部の実装コードや採取したアバターデータをソースへ取り込まない。
既存参照のAssimpNet等は引き続き利用者のResoniteからロードし、新しい配布依存は追加しない。
FBX診断用の階層・skin接続情報は既存の本番解析から取得する独立実装で、fileIDの修正も含め
新しい外部依存・コピーした外部コードはない。自作FBX fixtureの書き出しにも既存参照のAssimpを使う。
採取・比較ツールは開発専用で配布EXEへ含めない。追加の第三者通知対象はない。
Prefab入力から採取・比較を起動する `check-prefab-unity.py` も、本リポジトリの既存採取ツールと
Python標準ライブラリによる独立実装。Unityプロジェクトへ一時配置するのは本リポジトリの
採取コードだけであり、新たな外部コード・配布依存・通知対象は追加しない。
登録一覧の一括検証もPython標準ライブラリだけで実装する。生成Meshの比較は既存の
`ReadAssetDocument` を呼び出し、回帰用のバイナリtype treeは既存テストと同様に
AssetsTools.NETで自作する。新たな外部コード・モデルデータ・配布依存は追加しない。
ModelImporterのDeformPercent設定、Prefabのルート命名、座標軸・行列分解、暗黙の物理rootの修正は、
インストール済みUnityでの実測と既存の自作fixtureに基づく独立実装。外部ソースのコピーはない。
依存ファイルのハッシュ採取、Editor実行ファイルの版照合、BlendShapeインポート設定の解析も
既存のUnity Editor API、OSのバージョン情報、リポジトリ内のFBXパーサを使用し、配布依存や第三者通知の追加はない。
実アバターのローカル採取では、素材ごとの版・作者・利用条件と導入範囲を `.local/` に記録する。

### FBXの姿勢とメッシュ参照

FBX局所行列の復元は、[Autodesk FBX Developer Help 2020の変換行列の説明](https://help.autodesk.com/cloudhelp/2020/ENU/FBX-Developer-Help/files/nodes_and_scene_graph/fbx_nodes/FBX_Developer_Help_nodes_and_scene_graph_fbx_nodes_computing_transformation_matrix_html.html)
の数式を仕様として参照した独立実装。SDKの実装やサンプルコードをコピー・翻訳・同梱しない。
微小TRSのバイナリfixtureとskin rootの三角形モデルは自作で、既存のAssimpとUnity 2022.3.22f1で検証する。
シーン採取と依存補完も本リポジトリの既存APIによる独立実装で、新しい配布依存・通知対象はない。
ローカルのAizara再採取にはユーザー導入済みAvatarMenuCreatorForMA 1.39.0
（Narazaka、Zlib、同梱LICENSEを確認）を使用した。Yuzukiの隔離プロジェクトには既存の
FaceEmo 1.7.0（Copyright (c) 2023 suzuryg、MIT）を通知ごと保持する。
検証プロジェクトのアバター、Unity 採取値、AvatarMenuCreatorForMA は同梱しない。

スタンドアロン版には [FaceEmo 1.7.0 の Template](https://github.com/suzuryg/face-emo/tree/829f9ddf5d75aa28cbfa93293ade8c901f191ea0/Packages/jp.suzuryg.face-emo/Editor/Detail/AV3/Template)
から `FaceEmo_IndicatorSound.prefab`、`FaceEmo_EmoteLocker.prefab`、`FaceEmo_EmoteOverrideExample.prefab`
を行末空白のみ除いて取り込んだ。パッケージの LICENSE.md で MIT 許諾を確認し、
[原典と許諾文](../src/ResoPon.Core/Resources/FaceEmo/LICENSE.md) をテンプレートとともに
ResoPon.Core に埋め込み、単一 EXE と THIRD-PARTY-NOTICES.md に表示を保持する。
参照先の SDK、音声、Animator Controller、FaceEmo の内包ライブラリは取り込まない。

共有Meshのv2回帰検査は自作の最小FBX・Prefabを既存のAssimpとパーサで読み取る。
一括変換の相対パス回帰検査もPython標準ライブラリと自作データのみを使う。
外部コード・素材の取り込み、新しい配布依存・第三者通知の追加はない。

### 保存パッケージと実アバターの照合

保存パッケージの `PackageRegressionDump` とPython比較器も独立実装で、既存の
RecordPackage/DataTree APIを呼び出す。FrooxEngine 2026.11.16.1330のCollider調査は
インストール済みDLLの型・フィールドの反射確認のみで、逆コンパイル実装のコピーはない。
開発用ツール・実アバター由来の期待条件・採取データは製品EXEへ同梱しない。

VRM 0.x の Unity 側の比較には導入済みの UniVRM / UniGLTF 0.128.3 を使用した。
隔離プロジェクトでは各パッケージの LICENSE.md と同梱の通知を保持する。
参照範囲はインポーターの実行と生成Prefabの公開フィールド・Meshの読み取りで、
検証用パッケージ・モデル・採取データを ResoPon の配布物へ追加しない。

VRMに格納された視点の解析では、VRM仕様の `VRMC_vrm-1.0/lookAt.md`（3942748）と
UniVRMの `VRMImporterContext.LoadFirstPerson`（2b5ebcf3d、MIT）で座標の定義を確認した。
pixiv VRoid ProjectのAvatarSample_Cはローカルの変換比較に使い、回帰テストには独自の合成骨格を使う。

口パク照合では Unity 2022.3.22f1 と VRChat Avatars SDK 3.10.6 のローカル環境で
Descriptor の公開シリアライズ項目と FX の評価結果を参照した。保存側は既存の
RecordPackage と MeshX API でフィールド参照と形状名を読む。Voice 駆動 FX の変換と
テストは独立実装で、SDK や Resonite の実装、入力アバターのクリップ・素材は取り込まない。
新しい外部コード・配布依存・通知対象は追加しない。

変換後の階層採取と三段階比較runnerも同じ範囲の独立実装。インストール済みElements.Coreの
DataTree公開APIを反射で確認し、保存済みローカルパッケージで参照形式を検証する。
骨接続の比較テストには自作のJSON・DataTreeだけを使い、Omaneko v1.1の既存の利用条件確認を
引き継ぐ実変換は非公開のローカル検証に限る。外部ソースの転載、素材の同梱、追加依存はない。
開発用ツールは製品EXEへ含めず、THIRD-PARTY-NOTICESの追加対象はない。

EkuのRenderTexture判定とNagmaのFBX骨階層採取の修正、保存スキンの追従テストは、既存の
本リポジトリ実装とUnity 2022.3.22f1・インストール済みFrooxEngineのAPIを用いた独立実装。
Unity側の骨行列・bind pose・ウェイト採取にも外部サンプルのコピーはない。
Nagmaの視点補正は既存の骨座標変換を利用し、通常版・PhysBone版のPrefabでUnityが採取した
Descriptorと人体骨の座標をローカルで照合した。
素材ごとの既存の利用条件確認を引き継いでローカル検証だけに利用し、新たな配布物や通知対象は増えない。

骨格参照用FBXの余分なrendererを除く修正は既存Prefab解析・FrooxEngine APIによる独立実装。
回帰シーンはテスト内で自作し、Omanekoの利用条件確認済みデータはローカル検証だけに使う。
外部コード・素材・配布依存の追加はなく、既存の第三者通知を保持する。
ウェイトのない末端の再利用と未使用の骨格template枝の削除も同じ範囲の独立実装。
既存のModelImporter逆コンパイル資料は設定の意味の調査だけに参照し、実装の転載・移植はない。
blendshape無効化では、実行対象のFrooxEngine.dllでModelImportSettingsの公開フィールドを確認した。
一時FBXの接続編集とASCII・バイナリの回帰fixtureはリポジトリ内で実装し、配布依存や通知の追加はない。
ASCII接続IDの数値照合、Prefab部分木の採取、参照専用アセットの選択除外も既存コードと
自作テストだけを使う。Unity側の確認にはインストール済みEditor 2022.3.22f1を使用した。
最終確認はインストール済みFrooxEngine 2026.11.16.1330を参照したビルド・実変換で行う。
自作ASCII FBX・Prefabと生成シーンを回帰テストに使い、Omaneko v1.1およびNoraMiaree v1.0.0の
既存の利用条件確認を引き継ぐ実検証は非公開ローカルに限る。新しい通知対象・配布素材はない。
兄弟順序の復元・比較も既存の合成Prefab解析とインストール済みFrooxEngineの公開
`Slot.SortChildren` APIを利用した独立実装。既存の逆コンパイル資料はAPI名の探索のみで、
並べ替え実装のコピーはない。自作のPrefab・シーン・JSONで回帰検証し、追加の通知対象はない。
未使用ラッパーの短縮も、既存の元モデル識別と公開Slot/Rig APIによる独立実装。
TRS合成・参照保護のテストは自作シーンで行い、Omanekoの既存許諾の範囲内で非公開検証する。
外部コード・素材・依存の追加や第三者通知の変更はない。

全件変換と保存構造の比較ツールは、リポジトリ内の採取形式・比較器、Python標準ライブラリ、
.NETのLINQ、実行環境のエンジンAPIを使う独立実装。登録パス・選択引数、Renderer対応表、
FBX親子索引の検証には自作fixtureを使う。実アバターによる検証は許諾範囲内でローカルに留め、
入力・解析JSON・生成物は配布しない。これらのツールによる配布依存・通知対象の追加はない。

全件比較で見つかったFBX兄弟順・有効状態の修正は、本リポジトリのモデル階層・Prefab graphと
インストール済みFrooxEngineのSlot APIを使う独立実装。`sortHierarchyByName` の扱いは既存の
Unity参照比較実装とローカルUnity採取結果を照合した。Prefabで追加した子の挿入順、
展開済み骨格の配置、表情初期値とまばたき補完先の照合も、同じ採取結果とリポジトリ内の
Prefab・FX解析処理を参照し、外部実装は取り込まない。回帰fixtureは自作し、
登録済みの実アバターは従来の許諾範囲で非公開検証する。追加の外部依存・通知対象はない。

Descriptor視点の採取・比較はUnity 2022.3.22f1のSerializedObject/Animator API、ローカルの
VRChat SDK Base/Avatars 3.10.6の公開設定項目、既存の保存Slot採取形式を参照する独立実装。
SDKのlicense.txtが示す利用条件の下で導入された検証用プロジェクトを使用し、SDKコード・DLL・
実アバター・採取結果は転載も同梱もしない。人体の直交座標系による位置合わせと回帰JSONは自作。
製品コード・配布依存・THIRD-PARTY-NOTICESの通知対象は変更しない。

Prefabのスキニング単位補正は既存のモデル取り込み倍率とFrooxEngineの行列APIを使う独立実装。
MANUKA DR_05の指定Prefabと衣装FBXは非公開のローカル比較に使用し、コード・モデル・
計測した頂点は取り込まない。配布する回帰テストは自作の骨と頂点を使い、追加の通知対象はない。
比較ツールの寸法計測はUnity 2022.3のMesh APIと既存Resonite DLLのMeshX・行列APIを用いる
独立実装。実アバターの検証結果はローカルに置き、配布EXEには計測コードや素材を追加しない。

### テスト素材の利用条件の確認

同梱規約の探索はunitypackage直下だけでなく、その商品のダウンロードディレクトリ内の
Readme・Licenseフォルダーと `.url` も対象にする。リンク先は作者の公式販売ページと照合する。
PDFの文字抽出結果が空でも規約がないとは判断せず、表示して確認する。ダウンロードが無効で
公開プレビューが提供されている資料は、プレビューを読む。商品ページが指定する規約とPDFの
表題等に不整合がある場合は、確認できた根拠・利用範囲・残る不整合を記録し、解消済みと扱わない。
これらの資料・確認記録もローカルに保持し、製品へ同梱しない。

## 配布経路と検証

- AssetsTools.NETをNuGet PackageReferenceとして同梱する。単一ファイルpublishではEXEに含まれる。
  FrooxEngine、AssimpNet 等は
  `Private=false` の参照で、利用者のResoniteから読み込み、配布に含めない。
- .NET / WPF の共有ランタイムは別途インストールする。native host の通知は残す。
- `THIRD-PARTY-NOTICES.md` は出力フォルダーへのコピーに加え、EXE内のリソースに埋め込む。
  ReleaseにEXEだけを添付する場合も通知は含まれる。
- 埋め込みリソース名は `ResoPon.ThirdPartyNotices`。通知全文を保持し、生成グラフには転記しない。
- Release publish の同梱ファイル・EXE内通知とMarkdownリンクを確認する。
  生成アバターの動作・複製・保存・inspect・再読込は
  [ExpressionSmoke](../tests/ExpressionSmoke/README.md) で確認する。

## 調査の境界

API、シェーダーのプロパティ名、Unityの列挙値、VRMの座標規約など、
互換性のための名称や仕様だけの利用を、ライブラリの同梱とは扱わない。
Resonite.UnityShaders のシェーダーソースやテクスチャ、NDMF のライブラリは配布物に含めていない。
入力アバターの権利は各作者の条件に従う。

旧形式FBXのシェイプ変換では、Anacharis作「Rengyo」v1.9のFBX構造とUnityでの読み込み結果を
ローカルで照合した。付属VN3規約 v1.00 の調整・改変許諾の範囲で検証し、アバターや変換物は同梱しない。
変換処理は既存のFBX読み書きを使った独立実装で、コミットするテストの頂点と差分は合成データ。
同梱の `rengyo_v1.3` Prefabで視点を検証する際は、Unityで採取したDescriptorと骨の座標を
ローカル比較に使用した。視点の変換処理は独立実装で、回帰テストには合成したTransformを使う。

夏樹テル作「アルコニア」v1.1.1は、作者のVN3規約に基づくローカル変換でPrefab・FXの参照と
閉眼カーブの値を照合した。変換処理とテストは独立実装で、モデル・クリップ・変換物は配布物に含めない。
[配布元と利用規約](https://natsuki-teru.booth.pm/items/3956732)

変換後の `Assets` の分類と `Avatar System`・`Avatar Settings` への配置は、
インストール済みの FrooxEngine のプロバイダー型とスロット API を使った独立実装。
外部コード・アバター素材の取り込みや配布依存の追加はない。

この一覧はソース・素材・配布ファイルの調査結果であり、利用許諾全般の確定判断ではない。
別途確認する箇所は次のとおり。

- [AvatarSetup](../src/ResoPon/Conversion/Avatar/AvatarSetup.cs) の `SetupAwayIndicator` は、
  ローカルの逆コンパイル済み `AvatarCreator.SetupAwayIndicator` と処理手順・接続が一致する。
  `SetupVoiceOutput` にも元処理を明示するコメントがある。
  Resonite本体由来のコードの利用条件は、UnitySDKのMITライセンスとは分けて確認する。
- [VrchatExpressionDetection](../src/ResoPon/Formats/Vrchat/Expressions/VrchatExpressionDetection.cs) の
  `Approximately` は Unity Mathf.Approximately と同じ比較式を使う。
  [Unity Reference-Only License](https://unity.com/legal/licenses/unity-reference-only-license) は
  一般的なOSSの改変・再配布許諾ではない。一行の数式を用いた互換実装がソースの転載・改変に当たるかは、
  この調査だけでは断定しない。

これらにOSSライセンスを推定して付けたり、通知追加だけで利用条件を満たしたと扱ったりしない。

バイナリFBXの面の再分割は、ローカルのUnity採取値と自作FBXで出力を検証した独立実装。
五角形以上ではWindowsのシステムディレクトリから `glu32.dll` のテセレーションAPIを呼ぶ。
GLU実装、Autodesk FBX SDK、テストアバターのデータを配布物に追加しないため、
この変更で追加する第三者通知はない。[Windows GLU API](https://learn.microsoft.com/en-us/windows/win32/opengl/glutessbeginpolygon)

Unity組み込みSphereはローカルUnity 2022.3.22f1で参照IDと寸法を確認し、出力先では
インストール済みFrooxEngineの公開SphereMeshを呼び出す。Unityの頂点・UV・三角形配列や
Resoniteの実装コードを製品と生成パッケージに取り込まない。

一括変換のプロセス制御、候補IDの引き継ぎ、GLB追記前の範囲検証は、既存の変換処理と
自作の最小テストデータを用いた独立実装。外部コード・素材・依存関係の追加はない。
ワーカーへの変換設定・入力一覧の受け渡しも.NET標準のJSONシリアライザーを用い、
入力件数の回帰試験には自作のパス一覧を使う。
親プロセスの終了検出には.NET標準の標準入力パイプを使い、自作VRMの変換を中断して検証した。

PhysBone の単一末端と Angle 制限の変換は、点と直線の距離とインストール済み FrooxEngine の
`DynamicBoneChain` API を使った独立実装。NoraMiaree 1.0.0 の設定と変換結果はローカルの照合に使い、
配布物とテストにはアバター素材を含めない。追加の依存関係・第三者通知はない。

FX によるまばたきの検証には、登録済みのアバターとローカルの Unity Editor を使用した。
`com.vrchat.avatars` 3.10.6 の右手用 Avatar Mask は参照 GUID と Transform の対象リストを、
`proxy_stand_still.anim` は参照 GUID とヒューマノイドのカーブを照合した。
まばたきの差分採取は Unity 2022.3 の Editor・Playable API と UniVRM 0.128.3（MIT、VRM Consortium）の公開 API を使った独立実装。開発用の採取コード、SDK・UniVRM のアセット、実アバターの期待値は製品 EXE に同梱しない。
Bel と Aizara の FX 再生では VRChat SDK Base / Avatars 3.10.6 の Parameter Driver の型と Set 設定をローカルで確認した。SDK の実装やアバターのクリップは取り込んでいない。
Marycia 1.5.1 の待機表情は、同 SDK の Expression Parameters の型・既定値と、登録済みの 2P Prefab の FX 再生をローカルで照合した。
変換処理と合成テストは独立実装で、コントローラー、クリップ、マスク、採取データは同梱しない。
