# VRChatのPrefab階層と骨格

[VRChat変換の全体設計](vrchat-conversion.md)で選択したアバターを、Resoniteの階層と骨参照へ変換する際の識別規則をまとめる。

## FBXの形状と組み込みメッシュ

バイナリFBXを実変換する際は、四角形の開始角を一つ巡回させる。Resoniteのインポート時に
巻き順が反転しても、非平面四角形がUnityと同じ対角線で分割される。五角形以上は
Windows GLUで三角形化し、元の境界と巻き順を検査する。頂点ID、角単位のUV・法線、
面単位の属性と既存の辺参照をそれぞれ対応付ける。連続する同位置の角はGLUが選んだ
角の属性を使う。交点の新規生成が必要でGLUが面を返さない輪郭は、Unity同様に省く。
その面を基準に登録されていた共有辺は、隣接する残存面に付け直す。未知の辺属性などは
元のインポート経路で処理する。入力FBXは変更しない。

Unityの組み込みSphereをMeshFilterで参照する場合は、半径0.5 mのResonite `SphereMesh`
を生成し、元のRendererの有効状態、GameObjectの配置とマテリアルを適用する。
これによりEkuのFresnelなど、初期状態では無効なFXの描画対象も残る。球の分割とUVは
Resoniteの生成方式による。FBXのRootNodeが配置名に改名された後も、親を解決するときは
元FBXの識別子を使う。子モデルにある別のRootNodeへ配置するとエフェクトの位置がずれる。

Unityの静的な `.asset` メッシュと組み込みSphereの頂点はメートル単位で扱う。
FBX配下ではメッシュ側と親FBXの単位の比をRendererのローカルスケールに掛ける。
子の取付位置とスケールには逆の補正を掛け、Prefabで指定された配置と寸法を保つ。

## prefab参照とstable fileID

Unity参照はGUIDとlocal fileIDの組で解決する。stripped objectは
`m_CorrespondingSourceObject` と `m_PrefabInstance` を辿って元アセットへ戻す。

- `fileIdsGeneration=1`: 型とobject名を使うxxHash64候補を生成する。
- `fileIdsGeneration=2`: `//RootNode` からのhierarchy pathとcomponent typeを使う。
- FBX の `.meta` にある GameObject・Transform の `//RootNode` はモデルルートを指す。
  `RootNode` は同名の実ノードを指す。実ノードが複数あるときは fileID のパス候補で区別し、
  一意に決まる場合だけ子の名前や姿勢の上書きを適用する。コライダーなどの配置先として
  参照された `RootNode` を特定できなければ、エラーに対象の GUID と fileID を出す。
  PhysBone やコライダーが FBX のノードを直接指定した場合も同じ規則で解決する。
  特定できない直接参照は警告に GUID と fileID を記録し、その物理設定をスキップする。
  unpack 済みの骨の姿勢を採取するときは各 Transform 自身を FBX と照合し、必要な配置にだけ親を解決する。
  骨の所属はメッシュごとに照合する。バイナリ FBX のスキン接続からフルパスを取得できる場合は、
  別の枝にある同名ノードを区別する。接続パスを取得できない場合はインポート時の骨名を使う。
- GameObjectのhash pathには `/GameObject` を付けず、componentだけ型名を付ける。
- xxHash64の4バイト末尾は符号なし32bitとして読む。符号拡張するとUTF-8の非ASCII名で
  fileIDが変わる。`Mesh` の `髪`、`頭アクセサリ`、`服` はUnityから取得したIDで回帰検証する。
  Omanekoの `ねこじゃらし` もこの修正でMesh copyの参照を解決できるようになる。
  非アクティブな親 `catToy` はcopyの親Transformに状態を保持するため、名前ベースの
  `InactiveGameObjects` からは除外される。診断件数の減少だけで状態喪失と判断せず、親の `Active` も確認する。
- serialized stripped documentがない参照は、prefab instance fileIDとのXORからsource fileID候補を復元する。
- Assimpの人工root配下に実mesh nodeが1つある場合、Unityのsynthetic `//RootNode/root` pathを実childへ割り当てる。
- A real top-level child named `root` takes precedence over the synthetic lowercase-root
  alias. Its GameObject and Transform IDs retain that branch's path for EditorOnly
  exclusion and physics references; sibling branches remain part of the model.

## FBXの選択と合成

fileID resolverは同じAssimp importから `UnityModelNode` の読み取り専用メタデータも保持する。
補助ノードを畳んだローカル姿勢・完全なpath・材質スロットをv2診断出力で使い、モデルの配置ごとに
元のメタデータを書き換えない。Assimpの列ベクトル行列をSystem.Numericsの行ベクトル形式へ転置し、
Translation→PreRotationの鎖で親の平行移動を回してしまわないようテストする。
モデルの直下へFBXのCoord/Up/Front軸変換を一度適用し、X反転による左右手系変換後に分解する。
回転済みの非均一スケールを行方向から取り出すと軸が入れ替わる。Quaternionも分解後の成分反転だけでは
Unityと符号の選び方が異なり、一部成分だけのPrefab上書きで別の回転になる。
この姿勢メタデータはv2診断用であり、本番のModelImporterによる頂点・skin変換を置換しない。
FBXのskin接続はclusterの接続順で読み、同名Jointでも完全なパスで区別する。
BlendShapeはボーンのあるメッシュに限定せず、morphだけを持つメッシュでも取得する。

### 配置の識別と不要なテンプレートの除去

- Mesh template selection and EditorOnly exclusions compare complete captured model
  paths after removing only the synthetic `RootNode` prefix (and leading slashes).
  A nested `Armature/Body` must never match a top-level `Body` by suffix; the latter
  remains an independent renderer and bone subtree even after reparenting.
- 詳細解析は `UnityPrefabInstances` の非所有ビューで行う。選択した descriptor の subtree に
  含まれる document と PrefabInstance だけを残し、すべての collector に同じ範囲を見せる。
  除外した祖先への root の `m_Father` はビュー内だけで 0 に戻し、ローカル骨の path を
  descriptor 基準にする。元 scene の document は変更しない。
- 同じ prefab/FBX の繰り返し配置は、配置経路から生成した内部 GUID で区別する。
  source file と `.meta` は共有して読み取り、instance の上書きと stripped 参照を同じ内部 GUID へ
  書き換える。元の package のアセット・キャッシュ・Unity プロジェクトは変更しない。
- 循環参照は祖先経路で検出する。兄弟の同一アセットを循環として除外しない。
- FBXのメタデータは `UnityPackage.ModelFileIds` がモデルと `.meta` のパスをキーに共有する。
  表示・表情・PhysBoneの解析では配置ごとの有効なシーンを使い、削除された対象の階層は
  `UnfilteredScene` からたどる。
- unpacked prefabのFBXはメッシュのテンプレートとして扱い、複製後に元rendererを除く。
  Animatorの `m_Avatar` だけから骨格を取得するFBXも、実際のPrefabInstanceがなければ
  元rendererを出力しない。`UninstantiatedFbxGuids` は選択済みモデルの配置IDと
  合成済みPrefabInstanceを照合して保持し、生成コピーの接続後に元rendererのcomponentだけを除く。
  bone・Transform・field参照は保持し、別配置の実FBXやPrefab由来のrendererは対象外とする。
  Omaneko v1.1の本体16メッシュは独立した `.asset` から生成するため、同名のFBXメッシュを
  名前ベースの保持リストだけで残すと二重描画になる。保存パッケージはUnity採取値にある
  各本体名のSkinnedMeshRendererが1個であることを検査する。空の元SlotやFirstPerson用の
  `_headless_` rendererはこの重複判定に含めない。
  置換したrendererの元スロットとimport側の祖先を記録し、アバター設定後に子・componentが
  なくなったものだけを葉から削除する。Prefab由来のobjectやcomponentから参照されるSlot・
  Slotのfieldは保持する。Revan underwearのように骨格統合後に空になるimport階層も対象となる。
  import wrapperに残るRig・MeshRendererMaterialRelayは、登録先のbone・rendererがすべて
  消失していて外部からの参照もない場合に除去する。有効な登録先を持つcomponentは保持する。
  Merge Armatureが統合先へ移した未一致の補助骨は、移動先の祖先にあるRigへ登録を移す。
  primary wrapperとそのRigが既に畳まれている場合はアバターrootにRigを作成して登録を保持する。
  アバター外のboneを含む場合や旧Rigが外部参照されている場合は旧wrapperを保持する。
  名前や空であることだけを条件に、アバター全体のスロットを削除しない。
  unpack済みPrefabが骨を別の親へ移した場合、骨格参照用FBXの元の枝も残り得る。
  `RemoveUnusedSkeletonTemplateNodes` は `UninstantiatedFbxGuids` に属する元importだけを対象に、
  子・component・実参照のないSlotを葉から除く。通常のRigへの登録だけは使用中の証拠とせず、
  削除時に登録も除く。スキン・BipedRig・物理・Slotのfield参照、Prefabで存在を確認した骨と
  その祖先は保持する。別componentがRig自体またはそのfieldを参照する場合は登録骨も保持する。
  実配置されたFBXや新規生成した補助階層は対象外。Omanekoの髪・耳をPhysBone用の親へ移した後の
  旧FBX枝が回帰例で、眼球PivotやIKのAligned Handは使用中の補助階層として残す。
  unpack 済みの骨を `EditorOnly` にしても、衣装や本体の `m_Bones` にその Transform が残る場合がある。
  `CollectAuthoredMeshCopy` は解決済みの Prefab インスタンスと所有 GameObject の ID で除外対象を特定し、
  元の骨配列の添字を `EditorOnlyBoneIndices` に記録する。複製スキンの接続時にインポート後の添字から
  元の添字を引き、全頂点の全ウェイトが0の対象だけ参照を空にする。骨配列と bind pose の順序は変えない。
  メッシュ未読込、骨数不一致、ウェイトが不正な場合は参照を保持する。
  その後、他のスキンや物理などからも参照されていない枝を既存のテンプレート削除処理で除く。
  Legnia 4P の髪・リボン・スカートと NoraMiaree の尻尾が回帰例。
  外側で追加されたメッシュ用に同じFBXを再importした場合、その骨格が本体とは別に残ることがある。
  `UnityAsset.IsMeshTemplate` を `VrchatFbxAsset` へ引き継ぎ、追加モデルの用途を明示する。
  `RemoveUnusedMeshTemplateModels` はコピーの接続・骨格統合・アバター設定後に、用途がtemplateである
  追加モデルだけを調べる。全子孫が元importに属し、Prefab由来のobject・使用中のrenderer・外部からの
  bone/field参照・任意の動作componentがなく、Rig登録も内部で完結する場合だけモデル全体を削除する。
  空のSlotだけの削除では、Rigが自身の骨を登録している不要な骨格全体を除去できない。
  clonka Variantに追加したBody_Base_pants/nudeのコピー元骨格が具体例。本体のRootNodeと使用中の骨は保持する。
  Authored mesh templates have a separate model identity from PrefabInstances of the
  same FBX, so an EditorOnly instance cannot exclude visible local geometry. Create
  separate template identities only from authored MeshFilter/SkinnedMeshRenderer mesh
  references; an Animator Avatar reference alone must not duplicate an instantiated model.
  Composed candidates retain the selected root Animator's humanoid model preference,
  including when nested humanoid clothing is discovered before the unpacked body.
  Select the primary model from visible identities after collecting EditorOnly exclusions.
  Local copied skin bones infer their model within the owning prefab occurrence:
  prefer the primary model if referenced by a local mesh or the root Animator's
  `m_Avatar`, otherwise the sole local model. With neither source, retain the caller's
  skeleton context; explicit source ancestors still take precedence.
  Repeated unpacked skins keep separate skeletons.
  同じモデルがPrefabInstanceとしても配置されている場合は、そのrendererを残す。
  コピーの親がローカル skeleton の骨で、FBX の skin bone と完全な path が一致するときは、
  prefab Transform identity と imported bone target を保持して既存の骨 Slot を使う。
  骨の下に追加された attachment だけを生成し、別の skeleton chain を作らない。
  ウェイトを持たない末端や中間helperも、元FBXのskin骨の子孫に完全pathが一意に存在し、
  meshノードでなければ既存Slotを再利用する。名前や `_end` suffixだけでは再利用しない。
  Unityにだけ追加されたhelperは独立して生成する。`AuthoredImportedBones` にはTRSの上書きが
  省略された骨も記録し、後段の不要template削除から保護する。
  `HierarchyOrders` には合成後Transformの `m_Children` 順を記録する。YAML文書の列挙順や
  同名骨の検索順は使わず、Prefab occurrenceとTransform ID、検証済みの元FBX pathで解決する。
  `ApplyHierarchyOrder` はアバター設定・不要階層削除・更新待ち後の保存直前に `Slot.SortChildren`
  を呼び、Unity由来の子を先に、残る生成Slotを元の相対順で後ろへ配置する。眼球Pivotや
  Aligned Handを挟む場合はその枝ごと並べる。親・TRS・SkinnedMeshRenderer.Bonesは変更しない。
  未解決対象と、複数の元兄弟が同一の枝へ統合されて並べられない群はログに記録する。
  Merge Armature では統合後に元の親が消えるため、統合前にも同じ方法で兄弟順を解決する。
  統合先の骨に吸収される子を除き、移動する子を Unity の順に統合先の既存の子の後ろへ追加する。
  統合先がさらに別の骨に統合される場合、移動済みの子には元の親での位置を再適用しない。
  FBX内部は `VrchatAvatarParser.HierarchyState.cs` が元の階層と `ModelImporter.meshes.sortHierarchyByName`
  （省略時true）から順序を採取する。falseなら元FBXの順序を保持し、明示的なPrefabの
  `m_Children` を後から優先する。改名後の表示名で再ソートせず、元pathを照合キーにする。
  FBXの子にPrefabでオブジェクトを追加した場合は、削除済みの子を除いてから
  `m_AddedGameObjects` の `insertIndex` に挿入する。負数は末尾を表す。
  `EditorOnly` の子は挿入位置の計算に含め、すべての追加が終わってから除く。
  親と追加対象の両方でstripped参照を解決し、基底PrefabからVariantの順に適用する。
  この配列にない旧形式の子には `m_RootOrder` を使う。どちらの形式でも
  `Transform` と `RectTransform` を同じ兄弟順に含める。
  YuzukiのArmature直下は先頭への連続挿入、Sanatiaの胸のColliderは末尾への追加順を確認する例。
  順序指定は既存Slotだけに適用し、除外対象の子を新規生成しない。残っているtemplateの子も、
  元配列にあれば相対順を復元する。
  `HierarchyActiveStates` はFBXの明示的な `m_IsActive` 上書きと、合成済みローカルGameObjectの
  値を保持する。従来の非アクティブ指定の後に適用し、明示的なtrueも復元する。
  FBXの上書きは配置ごとの元パスに一度だけ適用する。たとえば `Left/Shared` を無効にしても、
  上書きのない `Right/Shared` はそのまま残る。FBXの階層を取得できずメタデータに名前だけがある場合は、
  同じ配置のインポート済みSlotが1つに特定できた場合だけ適用する。
  値を持たないstripped参照からtrueを捏造せず、FBXの既定trueでtemplateや配置の状態を戻さない。
  配置対象のローカルGameObjectは名前だけの非アクティブ指定から除き、Prefab identityで処理する。
  Nagiya Ruriの無効な `Hair_Odango.L/R` 小物が、同名の有効な髪ボーンを無効化するため。
  除外されたtemplateの従来の非アクティブ抑制は維持する。
  ローカル非meshノードは検証済みの一意な元pathを補助キーにできるが、同名のローカルmeshは
  Prefab identityでのみ解決する。後者を元meshへ誤対応するとLilLeoのCat_Tail等を再有効化してしまう。
  FBXルートは `importedFbxRoots` の配置先を使い、内部のAssimp RootNodeだけを無効にしない。
  HinaのTulipやEkuのTaktのような小物は、この配置ルートと内部ノードの区別が必要。
  `m_Father` のないstripped FBXルートは `m_PrefabInstance` の `m_TransformParent` で親を
  検証して子配列へ含める。Aizaraのベルト下の追加モデルがこの形式。FBX内部のstripped骨を
  インスタンス全体の直下の子と誤認しないよう、ルートidentityであることも確認する。
  順序確定後、unpacked配置でprimary FBXが骨格参照用templateである場合に限り、
  `VrchatHierarchyCleanup` が採取済みのimportルートと選択Prefabルートを葉側から畳む。
  名前検索で任意の `RootNode` を除去せず、元import pathとモデルID、保持したSlot identityで限定する。
  正の均一スケールのラッパーだけを対象に、ローカルTRSを子へ合成して兄弟順を保持する。
  Slot・field・componentへの参照、非アクティブ、tag、動作component、非均一/反転スケール、
  使用中のmaterial relayがあるラッパーは保持理由を記録して残す。参照されていないRig登録は
  アバターrootのRigへ移し、スキンのBones配列と元の骨Slotは変更しない。
  `CenteredRoot` はVRIKのroot基準・身体colliderを持つため対象にしない。Omanekoでは
  `アバター/CenteredRoot/Prefab名/FBX名/RootNode/アーマチュア/Root/Hips` を
  `アバター/CenteredRoot/アーマチュア/Root/Hips` に短縮する。
  絶対パスの変わる処理なので、パス解決・表情構築・並び順適用を終えた保存直前に実行する。
  unpack済み骨格の通常のTransform文書に保存された位置・回転・スケールも保持する。
  PhysBoneやskinから直接参照されないArmatureなどの親を含め、skin骨またはその祖先であることと
  元モデルの完全なpathが一致することを確認して `AuthoredBoneTransforms` に収集する。
  骨格モデルの候補は合成済みシーンごとにroot AnimatorとrendererのFBX参照から一度だけ収集し、
  子のTransformや別Prefabの祖先をたどる際も、そのシーンを所有するビューの候補を使う。
  合成済みPrefabを読むため、Variantの上書きも反映し、省略フィールドはimport値を残す。
  Assimp補助ノードの折り畳みと配置の完了後、primary wrapperの折り畳み・MA統合・IK設定の前に適用する。
  FBXのmesh・bindposeを元の単位で保持するため、位置だけをそのモデルのimport scaleで割り、
  wrapperによるメートル補正を維持する。回転・スケールには単位倍率を掛けない。
  主骨格の最上位ノードまで保存されたunpacked姿勢では、hips→headからの上方向推定を行わない。
  推定補正を重ねるとUnityで設定した胴体の傾きまで変わってしまう。
  MANUKAのNDMFベイク済みPrefabは、Headの1.15倍拡縮や脚・胴体のTRSがFBXから変更された回帰例。
  `PrefabInputSmoke` / `AuthoredBoneTransformChecks` に加え、`PrefabSceneSmoke --native-package` は
  元YAMLから独立に階層行列を組み、保存パッケージの使用骨のrenderer相対基底と比較する。
  生成meshの頂点・shape・bindposeと、FBX由来meshの骨index対応も確認する。
  imported bone を親として再利用するときも model GUID と authored active state を保持し、
  static attachment の import scale を親モデル分で補正して、既存の骨 Slot へ active state を適用する。
  コピーの skin bone は全 renderer と親 Slot の生成後に prefab Transform identity を優先して解決する。
  unpack 後に改名されたローカル骨の path が FBX と一致せず、対応する authored Slot もない場合は、
  元の skin binding を保持して警告する。別名の骨を名前だけで推測しない。
  改名後のPrefab骨が実在する場合は、そのTransformへ接続する。元のbind poseが出力する
  骨ローカル座標に、メッシュの取り込み単位を接続先の単位で割った倍率を3軸とも適用する。
  接続先の単位は最も近いimport済み祖先のモデルから取り、モデル外では1 mとする。
  作者が設定した骨のスケールはこの比に含めない。Merge Armatureによる骨の置換行列を左から
  合成し、各renderer専用のmeshに一度だけ保存する。MANUKA DR_05の追加下着は、
  センチメートル単位のFBXと、Prefabで改名されたメートル単位の`Armature.1`を持つ回帰例。
  unpack時にFBXの単一コンテナがPrefabルートへ置き換わる場合は、モデル側で確認したコンテナ名を
  最初の子のpathへ補う。対象はTRSがidentityで、meshもskin boneとしての使用もない単一の直下ノード。
  既存の完全一致を優先し、任意の祖先名を削るsuffix照合には広げない。子孫も元モデルの完全なpathで照合する。
  再利用したFBX骨の下へ新規作成する親・子ボーンは、各local positionを親モデルのimport scaleで割る。
  scaleは作者の値を保持し、meshコピーの位置も同じ単位へ変換する。
  これにより追加された骨もFBXのbindposeと同じ単位系を保つ。
  Ritori 1.0.5の`Ritori_lil`は、identityコンテナ`md_ritori`の省略と、`Skirt_Root`等の追加親が併存する回帰例。
  ルート省略を扱わないとメートルの複製骨へセンチメートルのbindposeを接続し、100倍の変形になる。
  ルートだけを修正しても、追加親以下の位置換算がないとスカート等が腰付近へ縮む。
  `UnpackedModelRootChecks`で厳密なpath照合と除外条件、`FbxTransformHelperChecks`で
  メートル／センチメートル・追加親の非一様scale・使用頂点の変形を確認する。
  `PrefabSceneSmoke --skin-package`は単一のunpacked Prefabを対象に、保存後の使用骨の基底を元YAMLと比較する。
  unpack済み骨格へ追加FBXを取り付ける場合も、配置収集時に主モデルの骨所属と完全pathを検証し、
  `ImportedBone` と親モデルの単位を保持する。追加FBXの配置はmesh copyより先に行われるため、
  この段階で通常の親Slotとして骨格を複製すると、そのPrefab identityがskinの接続先になってしまう。
  `ResolvePrefabParent`へimport済み参照と単位を渡し、追加した中間親の位置も同じ単位へ換算する。
  Nagmaは手の剣の親階層がこの複製を起こし、胸・腕の骨が100倍の基底となって本体と衣装が破裂した回帰例。
  剣だけがFBXインスタンスで、本体は展開済みの骨格とMeshの直接参照を持つ。
  Mesh参照だけでも配置レコードができるため、本体FBXのインスタンスの有無を別に確認する。
  本体に配置親がなく、DescriptorのルートAnimatorが同じ本体FBXを指す場合は、
  展開済みのルートに骨格を置く。保存後に `accessory`、`Armature`、`Body` の順を確認する。
  `UnpackedFbxAttachmentChecks`で配置収集、`FbxTransformHelperChecks`で追加モデルとskinの骨共有・
  中間親の非一様scale・異なるFBX単位・変形後頂点を検証する。
- prefabの外側にあるattachmentも複製の親階層へ含める。上書きは表示名ではなく、
  explicit/omitted stripped参照を解決したobject identityへ適用する。EditorOnlyタグも同様。
  `m_RemovedGameObjects` also resolves per-occurrence object identities, including
  explicit/omitted stripped aliases. Apply permanent subtree exclusions after collecting
  keep entries and before authored mesh copies or physics placements, so deleted parents
  cannot be recreated by descendants. Repeated sibling instances retain their geometry
  and components; tag overrides cannot restore a deleted subtree.
- authored rendererは全コピーを登録してから親を解決する。descriptor rootにrendererがある場合も、
  子rendererや先に生成したattachmentを同じGameObject相当のSlotへ配置する。
  mesh供給元のFBX instanceがroot placeholder配下にある場合、置換Slotをplaceholderの親へ
  先に退避してから子を移す。複製時の親を保ったまま移すと祖先を自身の子にしてしまう。
- `.unity` のcompositionもprefabと同じcollectorで配置・上書き・ローカル参照を解決する。

### 物理参照と顔Rendererの捕捉

- PhysBoneのroot、ignore、collider参照はモデルのinstance identityとpathを保持し、
  prefab GUID/Transform fileIDに対応する生成済みSlotがあれば先に使用する。
  共通モデルの physics node も prefab GUID/Transform fileID を優先して intern し、
  同じ名前・FBX path の兄弟や FBX GUID のない authored object を混同しない。
  authored rendererのコピーはimport pathを持たないため、FBXテンプレートより優先する。
  import時に捕捉したSlotへ解決してから共通のSpringBoneSetupへ渡す。
  Merge Armature前にSlotを解決し、各mergeのskin用bone mappingでphysics参照も更新する。
  破棄後のsource identity検索や名前fallbackでは、移動先や別instanceを正しく区別できない。
  FBX rootを指す空pathも保持する。primary wrapperとimport alignmentを畳むときは、
  捕捉済みのGUID/pathとモデルルート表を生存する親Slotへ移し、physics・並び順・有効状態の参照を維持する。
  主FBXのルートに無効化指定がある場合は専用Slotを残し、アバター全体や兄弟モデルへの波及を防ぐ。
  additional wrapper を畳む場合も、生存する source root へ GUID/空path と import root 表を移す。
  When a captured `RootNode` survives beneath the primary wrapper, root references
  prefer that node over the wrapper's empty-path identity, including after wrapper
  and alignment collapse. Imports without `RootNode` retain the empty-path fallback.
- Descriptor roots created by FBX placement must resolve through the prefab Transform slot map,
  even without authored mesh copies, so descriptor-relative Merge Armature paths retain their scope.
- FBX GameObject `m_Name` overrides need explicit import-time application because model nodes
  have no YAML documents for `UnityPrefabGraph` to update. Fold them base-to-variant by
  occurrence and original full model path, including stripped aliases. Apply the final names
  after source-name mesh/EditorOnly filtering and before capturing expression paths or merging
  armatures. Retain captured import paths for identity, materials, and initial active states;
  ancestor renames must not redirect children or another occurrence's namesakes.
  Modular Avatar's `ModularAvatarMergeArmature.FindCorrespondingBone` matches the effective
  child name after stripping the configured prefix/suffix, recursively under each matched parent.
  Drawers clothing can rename imported `Hips`/leg nodes to `.1` names in its prefab and configure
  suffix `.1`; ignoring those overrides leaves the clothing skin on its own skeleton.
- Internal FBX Transform `m_LocalScale.x/y/z` overrides are folded per occurrence and
  original path, independently per axis. Keep unspecified axes from import and honor
  explicit `1`, zero, and negative values. Model-root scale remains in the existing
  placement/unit-conversion path and must not be applied a second time.
  Apply internal scales after prefab placement (including additional single-payload resets)
  and Assimp helper collapse, before primary wrapper collapse and before MA captures
  `destination^-1 * source * bindPose`.
  Top-level internal nodes without a retained `RootNode` inherit the wrapper's unit and
  prefab-root scale when it is collapsed. A later raw override would discard those factors
  (for example, explicit `1` would replace `0.01` meter conversion). Keep the factors on
  separate wrappers until authored scales have been applied. The resulting skin retains the authored
  clothing fit after its bones are replaced by body bones; scaling the body instead would
  incorrectly change other clothing. A nested HolidayMessenger bone scaled to `1.05`
  is a regression case. Compare saved skin geometry and bone identities, not just Slot
  scale: a merged source bone is removed and its deformation lives in corrected bind poses.
- Capture Animator renderer paths after prefab placement and mesh removal, before Merge Armature.
  Fold variant `m_Name` overrides into authored renderer and ancestor transforms by object
  identity before creating slots; synchronize renderer material records with the final names.
  The deleted-mesh pass retains authored copies by Slot identity, since variant names
  can differ from the imported inclusion records. Unauthored namesakes remain excluded.
  Reuse that resolver for blink and visemes so moved renderers retain their identities through
  bone merging and eye-pivot insertion; missing or ambiguous paths still cannot select namesakes.
- Descriptor blink and visemes retain the referenced prefab Transform identity or FBX
  occurrence/path through adaptation. Capture the exact renderer before hierarchy changes;
  missing identities must not fall back to other same-named renderers. An explicit
  `VisemeSkinnedMesh: {fileID: 0}` suppresses descriptor viseme bindings even when inherited
  shape names and `lipSync=3` remain.

### 主モデルと骨格の統合

- descriptor hierarchyが参照するhumanoid FBXをprimaryとして優先する。
- `humanDescription.human` がない場合は、必須human boneが揃うskeletonからhumanoidを推定する。
  モデル選択と実際の割り当ては同じ `HumanoidSkeletonMapper` を使い、必須15部位が
  揃わない推定は採用しない。明示的な対応表は部分的でも優先し、自動補完で変更しない。
  左右の識別は `.L` / `.R` / `_L` / `_R` 接尾辞に加え、`L_` / `R_` と
  `Left` / `Right` 接頭辞に対応する。namespace、Bip接頭辞、番号付き指などを正規化し、
  名前の手掛かりを親子関係とrest poseの位置で検証する。髪・胸などの枝は除外し、
  twistなどの補助骨は階層を辿る際に通過できるが、人体ボーンには割り当てない。
  アイザラ 1.1.1 は `human: []` で、四肢・指が `L_UpperArm` / `R_Index_Proximal`、
  目が `LeftEye` / `RightEye` という混在形式。接尾辞だけの推定では体幹6本しか得られず、
  メッシュ読込後にアバターセットアップが省略される。旧接頭辞対応は54本、階層推定は
  `J_Jaw` を含む55本を解決する。
  ただし `.meta` の `human: []` は、Unityインポート後の `Avatar` にも対応表がないことを
  意味しない。アイザラのPrefabはFBXからAnimatorを継承し、その `m_Avatar` はFBX内の
  `AGS_01Avatar`（fileID `9000000`）を参照する。Unity 2022.3.22f1の生成済みデータでは
  このAvatarの `m_HumanDescription.m_Human` に55本の対応がある。ただしUnity側は
  `Jaw` が `J_F_D_Hair_2` に割り当てられており、本変換器の `J_Jaw` とは異なる。
  [入力比較](avatar-input-parity.md)の `aizara-111` でも、元のパッケージと同じ FBX・meta を使った
  `Animator.GetBoneTransform(Jaw)` は Manual Bake の前後とも髪の枝の `J_F_D_Hair_2` を返した。
  Bake 前の `Head` 直下には `J_Jaw` があり、スタンドアロンでは `J_` を除いた名前と親子関係から
  この骨を推定する。Bake 後の採取階層に `J_Jaw` は残らないが、割り当ての差は Bake 前からある。
  同じ本数でもUnityと同一の結果とは扱わない。
  現在の変換器はAnimatorのAvatar参照をモデル選択に使うが、生成済みAvatarの対応表は読まない。
  調査ではUnityの `Library/Artifacts` にある生成済みFBXを付属の `binary2text` で読み、
  Animatorの参照先fileIDとAvatarの対応表を照合できる。これはUnityプロジェクト側の
  インポート結果であり、元の `.unitypackage` 内の `.meta` と区別する。
  UnityなしでAvatar参照から対応表を取得できる割合を調べる場合は、参照の有無だけを数えない。
  元データ内のAvatarオブジェクト（Unity classID `90`）とその対応表の実体を確認する。
  全収録アセットにAvatar実体がなければ、選択Prefabや継承経路によらず取得不可と判定できる。
  FBX内の生成サブアセットへの参照は、FBX `.meta` の明示対応表と区別して集計する。
  バイナリ形式の未解析アセットは取得不可と断定せず未判定にし、Prefab入力の
  `Library/Artifacts` は「Unity生成物を使用しない」集計から除外する。
- Unityの公開実装を調べる際は、2022.3の
  [AvatarSetupTool](https://github.com/Unity-Technologies/UnityCsReference/blob/2022.3/Editor/Mono/Inspector/Avatar/AvatarSetupTool.cs) と
  [AvatarAutoMapper](https://github.com/Unity-Technologies/UnityCsReference/blob/2022.3/Editor/Mono/Inspector/Avatar/AvatarAutoMapper.cs) を参照する。
  インポート時はbind poseとスキン対象の骨を取得し、Biped専用または一般の自動割り当てへ進む。
  一般の割り当ては階層・名前・左右・方向・長さを評価し、体と手指を分けて処理する。
  Unityの参照用ソースは製品コードへ移植せず、上記の判断材料に基づく独立実装とする。
- 本変換器のフォールバックは `.meta` の `skeleton` にある `parentName` とlocal TRSから
  全体座標を再構成する。名前で一意に識別できるHipsとHeadを基準に中心の鎖を取り、
  腕・脚は祖先関係を満たす3関節の組み合わせを比較する。名前が不足する関節では、
  体に対する左右・伸びる方向・隣接する長さの比を使う。ルートの回転とスケールも反映する。
  顔・指は追加の名前と階層の証拠を必要とし、指は同じ手に属する3関節が揃う場合だけ採用する。
  同名・同点候補、矛盾する左右名、循環、欠落した親、非有限の変換は推測で解消しない。
  親の位置が欠ける場合は幾何判定を使わず、親名のない旧形式では一意の名前対応に限定する。
  Unityのbind pose再標本化、スキン重みの候補選別、T-pose補正は再現していない。
  中心の骨を名前で特定できないモデルや曖昧な姿勢は未対応として扱い、完全互換を保証しない。
- nested animatorはprimary選択に使わず、選択アバタールート直下のAnimatorだけを権威とする。
- 参照される追加FBXを再帰収集し、各FBXのmaterial mapを混ぜずに保持する。
- `PrefabInstance.m_TransformParent` とsource objectを辿り、追加FBXを対応する親boneへ配置する。
- Merge Armatureは同じsource/target名でもcomponentごとに適用する。
  [骨格統合の追跡](converted-structure-tests.md#modular-avatar-の骨格統合を追跡する)では、
  変更前のノード番号と置換表から統合先の Slot を保持し、保存時の子順と名前パスを記録する。
  途中で消える骨、別の親へ移る骨、親と一緒に移動する子孫を区別する。
  Authored source/target hierarchies are captured even without physics or mesh-parent
  placements. Skin bone references select the owning FBX in multi-model unpacked prefabs;
  imported bones and their armature ancestors are reused only at verified full paths.
  Resolve all merge identities before consuming any armature, then remap subsequent
  source and target references (including descendants) with each skin bone replacement.
  source GameObjectとtargetObjectをprefab instance・Transform・FBX pathの参照として保持し、
  名前や一致する骨の数で別の衣装を選ばない。variantのtargetObject・prefix・suffix上書きと
  component削除を反映する。targetObjectがない旧形式ではdescriptor rootからreferencePathを辿る。
  authored Transformの旧形式pathは、合成済みPrefab上の親子identityを辿って先に参照へ解決する。
  Legnia 4Pでは本体のimport骨格がdescriptor用Slotの外側に残るため、変換後のSlot階層だけで
  `Armature` を探すと衣装・髪の統合が両方スキップされる。解決した統合先も配置収集へ渡し、
  skinと同じimport骨格へ接続する。明示targetObjectを優先し、同名の別branchへ名前検索しない。
  authored親子関係で解決できないimportモデル内のpathは、従来のruntime path解決を継続する。
  `$$AVATAR` もruntimeでdescriptorへ解決する。参照化してdescriptor全体を配置収集すると、
  複数FBXの骨格が混在し、本体のimport骨がauthored Slotへ置き換わるため収集対象にしない。
  複数FBXのskinが同じ統合先を共有する場合は、その骨格を使う本体FBXを優先候補に残し、
  骨の所属と完全pathを検証してimport骨を再利用する。衣装の共有skinを理由に本体骨を複製しない。
  Bone Proxyも同じ削除集合を使い、outer variantで削除された操作を再生成しない。
  descendantに配置済みのsourceも統合できる。Revan underwearを含む複数衣装では、
  同名の別衣装に一致する骨が多くても指定された衣装だけを消費することを検証する。
- Merge Armature の bind pose は Modular Avatar の `Editor/MeshRetargeter.cs` と同じ式
  `新しい骨のworldToLocal * 元の骨のlocalToWorld * 元のbindPose` で補正する。
  骨の参照だけを置換すると、単位が異なる衣装の頂点が骨へ潰れる。
  `VrchatSkinRetargeter` が骨を破棄する前に行列を記録し、連続した統合の補正を順に合成する。
  最後にRendererごとにMeshXを複製して保存し、共有元のmesh/providerや別の配置を変更しない。
  再読込と初期blendshape weightの復元が終わってからアバター設定・FirstPerson生成へ進む。
- 未統合の補助骨・子オブジェクトは、Modular Avatar の `SetParent(..., true)` と同様に
  global transformを保持して移動する。同名骨でもlocalの単位・軸・姿勢は一致するとは限らない。
- Bone Proxyは表示名で重複除外せず、各componentの所有Transformをprefab配置ごとに保持する。
  接続先はdescriptor rootからの完全なsubPath、または主FBXのhumanoid bone参照とその相対subPathで解決する。
  `$$AVATAR` はdescriptor rootを指す。Merge Armatureで消費された参照を更新し、
  全Proxyの接続先を移動前に確定する。明示参照やpathの解決失敗時は同名の別objectへfallbackしない。
  rendererやPhysBoneのない所有objectも配置を生成し、物理と共有する同一配置は重複記録しない。
  boneReferenceの番号は[Unity HumanBodyBones](https://github.com/Unity-Technologies/UnityCsReference/blob/master/Modules/Animation/ScriptBindings/Avatar.bindings.cs)に従い、親指は既存のVRM 1命名へ正規化する。
- primaryを含むimport wrapperは、モデル単位の無効化を保持する場合を除いて最終階層から取り除く。

## FBXの単位と軸

- Unityの「Convert Units」がオンなら `globalScale * UnitScaleFactor / 100`、オフなら
  `globalScale` をモデルのルート階層に適用する。主モデル、追加FBX、変換前解析で同じ倍率を使う。
  Unity 2022.3では `.meta` の `meshes.useFileScale` がこのスイッチに対応し、
  オフでも `useFileUnits: 1` が残る。`useFileScale` のない旧形式に限り `useFileUnits` を読む。
- 単位と上方向はAssimpで読み込んだFBXの `GlobalSettings` を参照する。
  `UnitScaleFactor` が省略された場合は1単位を1 cmとして扱う。`OriginalUnitScaleFactor` は
  作成時の単位なので、先に記録されていても換算には使わない。
- ローカルのGameObjectを起点にアバターを選ぶ場合も、取り付け先のstripped Transformから
  所属PrefabInstanceを経由して親へたどる。候補の抽出と変換対象の絞り込みに同じ判定を使う。
- 主FBX・追加FBXとも、Prefabの親モデルを先に配置する。親のRootNodeと単一ペイロードの整理を
  終えてから子を取り付けることで、子モデルを親FBXの元のペイロードに数えない。
  別FBX内へ配置するときは、local scaleに `子モデルのImportScale / 親モデルのImportScale`、
  Unityで保存されたlocal positionに `1 / 親モデルのImportScale` を掛ける。
  親の実測global scaleでは割らない。ユーザーが設定した親の拡縮は子へ引き継ぐ。
- 「Convert Units」がオンで `UnitScaleFactor=100` のとき、top-level wrapperのuniform 0.01は
  Unity生成scaleとの二重適用を避ける。オフのときはPrefabで指定された倍率を保持する。
- `UpAxis` メタデータだけで事前回転せず、import後のHipsからHeadの実方向をY+へ最小回転で合わせる。
- `FBX Import Alignment` は一時スロットであり、global transformを保持して畳む。
- static meshをモデル階層外へ複製するときはimport scaleを保持し、配置先FBXの補正分を除く。
  この補正はそのmeshだけに必要なので、子の位置とscaleへ逆補正して二重適用を防ぐ。

## prefabの状態反映

- `m_RemovedComponents` は共通のinstance別component collectorで継承順に畳む。
  static MeshRendererまたはMeshFilterの削除は描画を除き、authored objectと子の階層を残す。
  元FBXのテンプレートrendererも復活させず、削除componentのmaterial/weight overrideは無視する。
  FBX上のcomponent削除はYAML sceneの列挙には現れないため、graphの削除identityを別途取り出す。
  fileID resolverでRenderer／SkinnedMeshRenderer／MeshFilterの型と所有nodeの完全なpathを確認し、
  FBX配置IDとpathの組でインポート後まで保持する。hash生成IDとmetaの型付きID・旧recycle IDを扱う。
  削除するのは該当rendererだけで、同じobjectのTransform・骨参照・子rendererや別配置・authored copyは残す。
  pathが解決できない参照を同名node全体の削除へ置き換えない。
  outer variantのexplicit/omitted stripped aliasを解決し、同じprefabの別instanceへ削除を伝播しない。
- `m_RemovedGameObjects` とprefabに存在しないrendererを除去する。
- `m_IsActive`、material、初期blendshapeはbaseからderivedの順に畳み、外側overrideを最後に適用する。
- overrideはrenderer名だけでなくsource FBX GUIDでscopeする。同名rendererを持つ合成FBXを混同しない。
- standalone `.asset` meshだけはFBX GUIDがないため名前照合を許可する。
  未解決GUIDを `.asset` と同一視してscopeを外してはいけない。
  Descriptor face targets for baked standalone meshes use a unique matching renderer
  path in the selected FBX. Missing or ambiguous matches retain strict prefab identity.
  Physics / eye targets and placement capture include the prefab root Animator's
  `m_Avatar` FBX in their local skeleton candidates, even when only accessories
  reference FBX meshes directly. Reuse bones only after skeleton membership and
  full-path checks; helpers absent from that skeleton remain authored objects.
  Without an explicit Animator, ambiguous physics / eye references retain prefab
  identity rather than guessing one of several models.
  Omaneko v1.1 は本体が standalone mesh、小物が複数FBXの構成。小物だけから骨格を
  推定すると目とPhysBone用にPrefab側の骨が重複生成され、頭は高さ約1.52mなのに
  目は約1.12m、HeadProxyは約1.13mになる。Animatorの参照先を候補に保持すると目が本体の頭の
  子になり、目は約1.60m、視点は約1.62mに揃う。視点オフセットだけで補正しない。
- authored FBX meshのコピーはprefab GUIDとGameObject fileIDから実Slotを保持し、同名でも
  materialと初期blendshapeを個別に適用する。識別子を持たない従来のrendererは、空のoverrideも
  含めて出現順に1対1で消費する。
- コピーとその親のactive stateもobject単位で保持し、従来の名前照合による非アクティブ化を重ねない。
- Assimpが挿入する `_$AssimpFbx$_PreRotation` などの補助nodeはUnityのobjectではないため、
  FBX fileID生成と骨格pathの収集から除き、実import階層との照合でも中間の補助nodeを無視する。
  補助node自身のpathは親と区別し、同名boneの別branchを一意とみなさない。変換行列は保持する。
  GameVketChanではこのpath差によりunpacked prefabの骨格が別途作られ、センチメートルの
  bind poseをメートルの骨へ接続して数十メートルに変形していた。physicsとskinが元の骨格を
  共有すれば単位補正も保持され、8メッシュすべての頂点が元FBXと一致する。
- 複数materialのskinned FBXはAssimpでsubmeshへ分割され、bone配列も重複・部分化する。
  bone index表はmaterial読込を無効にした別importの未分割geometryから取得する。
  名前による重複除去は同名の別boneを失うため行わない。通常importのmaterial情報は保持する。
- コピーへのbone参照適用時は、インポート済みMeshXのbone表から元のFBX indexへ対応付ける。
  `LimitBoneWeights`は未使用boneを除去するため、Prefabの`m_Bones[i]`をインポート後の
  `Bones[i]`へ直接代入してはいけない。服やベールだけbone数が減り、肩・裾が別の骨に
  接続されて形状が反転するケースがある。照合には参照先の名前ではなく元のbone名を使い、
  改名・別骨へのoverride・明示nullも元indexで適用する。配列が同一なら同名boneもindexを
  保持し、配列変更後に元indexが曖昧な場合は誤接続せず変換エラーにする。
- 保存済みPrefabのbone配列が現行FBXより短い場合、各参照が同じソースFBXの一意なboneを
  指すことをobject identityと完全pathで検証して、現行FBXのindexへ対応付け直す。
  バイナリFBXではメッシュのskin clusterが指すpathから候補を取る。別の枝に同名の骨が
  あっても、そのメッシュに接続された骨が1本なら区別できる。同名の骨が複数接続されて
  元のindexを確定できない場合は変換を止める。接続情報のないFBXはモデル内の名前で照合する。
  FBX更新で未使用boneが増えたり並びが変わったケースに対応するが、省かれたboneに
  頂点weightがある場合、null・ローカル骨・別モデル・重複などで対応を確定できない場合は
  変換を止める。weightの有無もmaterial分割前のgeometryから取得する。
  範囲外はFBXの対応から復元する。範囲外に使用骨があり、未使用骨の欠落が連続した1区間で、
  その直後から末尾まで全参照が同じ幅だけずれている場合は、区間後の範囲内の使用骨も復元する。
  書き戻す前に全参照を退避して、復元先が別の復元元と重なる場合も元の参照を使う。
  後続の並びが異なる場合の範囲内の参照と、同じ長さの配列はindex指定のoverrideとして扱う。
- 同名のauthored rendererの一方がEditorOnlyでも、残るobjectのmodel/nameをkeep-listに残す。
  除外objectのmaterialと外側overrideは取り込まず、残るrendererへ流用しない。
- outer variant自身の変更を読むときは、descriptorの親sceneではなく選択候補のsourceを再読込する。

## PhysBone

取り込み後のチェーン生成・テンプレート・Grabの設定は
[揺れものの共通出力](avatar-conversion.md#揺れものの共通出力)を参照する。

袖のように、`ignoreTransforms` を除くとルート骨に子がなく、`endpointPosition` がゼロ以外なら、
静止姿勢を中心とする一定の Angle 制限を標準の `DynamicBoneChain` で近似できる。
ResoPon は端点を骨のローカル座標・単位に換算し、元の骨の子に `Authored Endpoint` を作る。
チェーンにこの2本を登録し、`SimulateTerminalBones` を無効にする。元の骨は腕の回転を親から継承する。
除外したリボンの骨は袖のチェーンに入らない。

重力は `(0, -gravity, 0)` とする。Resonite は骨の長さを戻す前に、静止位置からの末端のずれを制限する。
長さ L の骨を静止方向から θ だけ傾ける直線は、静止時の末端から最短で L sin θ の距離にある。
0°～90° では、この距離に対応する `Stiffness = 1 − 0.5 sin θ` を使う。例えば 6° なら約 0.948 になる。
89°～90° の入力は 89° として換算する。90° 相当の剛性では、親が半回転したとき末端が根元と重なり、骨の向きが反転することがある。
衝突補正やつかみ操作では設定角度を超える場合がある。90° を超える制限、回転した制限軸、
角度・揺れの係数・重力減衰・伸縮にキー付きカーブがある場合や、複数の骨を動かすチェーンには従来の変換を使う。

- `multiChildType=Ignore` は、除外後も子が複数ある骨だけを飛ばし、その子孫は引き続き処理する。
  半径カーブは元のルートからの階層の深さで評価する。親と同じ位置にある末端骨が実チェーンから
  省かれる場合も、カーブの評価に使う最大深度と最大半径は入力側の対象骨全体から求める。
  最大半径を `BaseBoneRadius` に、実チェーンの各骨の相対値を `RadiusModifier` に保存する。
  キーが空なら入力の半径を全骨に使い、全キーがゼロなら半径と倍率をゼロにする。
  `endpointPosition` が非ゼロのときは、ルートを含む最長経路の骨数を N として
  半径カーブのキー時刻を N/(N+1) 倍する。接線とウェイトを保ったまま、補間前に適用する。
- テンプレートの部位判定は、対象ボーンの祖先から自身までを先に調べる。どの名前も該当しなければ
  PhysBone コンポーネントを置いた GameObject 側の階層を調べる。所有元が別の場所にある場合は、
  その Transform と祖先も出力し、所有元の有効状態とテンプレート名の両方を解決する。
  入力で有効な PhysBone は、所有元から実ボーンとの共通祖先の手前までの各 `ActiveSelf` の論理積で
  `DynamicBoneChain.Enabled` を切り替える。入力で無効な PhysBone は、所有元を再び有効にしても無効のままになる。
- FrooxEngine はシミュレーションの基準骨のスケールを半径に掛ける。ルートが分岐で除外されると、
  エンジンは登録骨を階層の深さでソートし、先頭を基準骨とする。異なる FBX 単位が混在する場合も
  この骨を使って半径を換算する。PhysBone の半径とコライダーの中心・寸法は
  それぞれの骨の FBX 単位へ換算する。Plum のスカートではローカルの 2.624 が 0.02624 m に相当する。
  単位は Merge Armature・Bone Proxy による移動前の配置から取得する。例えばメートル座標の
  コライダーをセンチメートルの骨の子にしても、半径 0.03 は元の座標系で解釈する。
  Bone Proxy の `matchScale` は、移動元と移動先の単位比を考慮して Unity の等倍を再現する。
  カプセルは中心に球を置き、全高を半径で分割した内点にも球を置く（1形状あたり最大256個）。
  球の個数は prefab の全高と半径から決める。球の配置に回転を適用しても個数は変わらない。
  1 mm 未満でも正の有限なコライダー半径はそのまま使う。半径が未指定、0 以下、または非有限の場合は 1 mm を使う。
  prefab の上書きまで反映して `m_Enabled` が無効な PhysBone Collider は、解析結果に有効状態を残す。
  コライダーの所有元が `EditorOnly` なら、参照を解決した prefab インスタンスの除外情報を使って取り除く。
  FBX の骨にタグを付けた場合は、その骨のパスと後付けの子をたどり、別の枝の同名ボーンは残す。
  外側の PhysBone が参照していても、可視の骨を `rootTransform` に指定していても、球と静的参照は生成しない。
  取り付け先の配置、球の生成、チェーンの `StaticColliders` への登録は有効なコライダーに対して行う。
  同じ取り付け先を別の骨やメッシュが使う場合は、その用途で配置する。
  FrooxEngine のシミュレーションは静的参照にある球の座標と半径を直接読む。
- 子 prefab にあるコライダーやメッシュの取り付け先が unpack 済みの骨なら、親 prefab にある骨の
  FBX パスと単位を使う。骨と子 prefab の間に追加された GameObject は両者で共有する。
  中間 prefab に FBX と同じパスがあっても、その GameObject の位置・回転・スケールは作成先のスロットにだけ適用する。
  コライダーが取り付け具の prefab に直接書かれていても、別の子 prefab でも配置は同じになる。
  同じ取り付け具に FBX インスタンスがある場合も、外側の骨までの親階層と単位を FBX・メッシュ・コライダーで共有する。
  FBX を包む prefab variant は外側の取り付け先を引き継ぐ。FBX ルートの位置・回転・スケールは
  同じインスタンスの上書きをプロパティごとに適用する。FBX に直接指定した X 位置 0.37 m と
  variant で指定した同じ位置は、センチメートル単位の親でどちらも 37 と保存される。
  ルートの改名・姿勢は対象のインスタンスとルートの fileID で識別する。子ボーンの改名・位置・回転・スケールは
  元の FBX パスで該当スロットに適用する。1 軸だけを指定した場合も、ほかの軸はインポート時の値を保つ。
  取り付け具内の相対パスからモデルの骨を推定する際は、スキンの `m_Bones` が参照する Transform とその祖先、
  またはルート Animator の Avatar を照合する。別 prefab のスキンから stripped Transform 経由で参照される骨も対象になる。
- 未配置の FBX から骨格を借りた場合、元モデルの不要な枝を PhysBone の子孫走査と分岐数から除く。
  Nagma のイヤリングでは、Prefab が `Earrings_1` 直下へ移した3組の骨と末端が、
  元の `Earrings_2` の下にも残ると生成したチェーンから参照され、後段で削除できなくなる。
  名前で判定せず、Prefab の配置先、スキン、コンポーネントの参照を調べ、設定後に再確認してから削除する。
- Plum (Sailor) Variant の比較では41チェーンの部位別係数、対象ボーン名、静的コライダー数を照合した。
  スカートの `Skirt_A_1` ～ `Skirt_Q_1` は各5骨・46コライダー。比較元で半径が正の26チェーンは、
  単位換算後の各骨の半径も一致した。残る15チェーンでは、比較元が半径0・倍率が非数で、
  いずれも入力 prefab の半径カーブにキーがない。ResoPon の保存結果は15件とも入力の半径・倍率1だった。
  分岐では Unity の兄弟順を適用して同じ親の骨を続けて記録し、リグ設定後に FrooxEngine が
  駆動できる骨だけをその順で登録する。Plum の保存結果では41チェーンすべてでボーン順が MA 版と一致した。
- FBX 内の同名ジョイントの子に追加した `PB_Collider` は、親 Transform の fileID から取得した
  モデルとフルパスで配置する。モデルや複製メッシュと配置を共有する場合も同じ親に解決する。
  古い FBX メタデータで親の名前だけが分かる場合は、指定された FBX 配置内で候補を絞る。
  一意に解決できなければ、変換エラーに対象 FBX と親名を表示する。

- unpack済みprefabが複数のFBXを参照しても、物理用の親骨は主モデルを候補にして所属とフルパスを照合する。
  renderer数だけで候補を捨てると、物理とskinが複製した骨へ接続される一方、humanoidの名前解決は
  元の骨を選び、着用時の姿勢がメッシュへ伝わらない。明示的なsource祖先はそのFBX identityを優先する。

- Physics-only prefab roots retain their prefab Transform identity without an inferred FBX-root identity.
  Capture their local descendants and enclosing prefab placement even when no mesh needs those slots;
  create them before resolving physics targets. Imported skeleton parents are reused when verified.
- Create physics placements after registering and placing mesh copies, but before resolving
  copied skin bones and compensating static-renderer children. With multiple local FBX
  sources, authored physics bones may have no verified imported match; skins must then
  resolve to the same authored Transform slots as physics. Children created by physics
  placement need the same inverse mesh import-scale correction as existing children.
- Local physics descendants may carry an inferred FBX GUID in unpacked prefabs. Capture
  their authored hierarchy regardless of that GUID; only reuse imported skeleton bones
  when skeleton membership and the full path match. The inferred GUID alone is not proof
  that a helper chain or collider exists in the imported model.
- Merge Armature remaps physics references on the source armature itself to the target armature,
  as well as remapping descendants. Apply this at every merge so later merges retain live references.

- `insideBounds=1` とplane colliderはResoniteで正しく再現できないため変換しない。
- PhysBoneの `rootTransform` 未指定時は所有Transformを使う。12BのようにFBXオブジェクトへ
  コンポーネントを追加すると、stripped GameObjectだけが保存され、TransformのYAMLがない場合がある。
  この場合もGameObjectの出典IDからモデル内の完全なパスを解決し、物理を欠落させない。
- Collider の基準は明示された `rootTransform`、省略時は所有 GameObject 自身の Transform。
  暗黙の FBX ノードも含めてこの参照を保持し、Merge Armature・Bone Proxy 適用後のスロットへ
  局所座標のまま球を生成する。元の親に座標を畳むと、所有 Transform だけが移動した際に球が取り残される。
- Plum (Sailor) Variant では衣装の `PB_Collider` 以下にあった8個の所有 Transform が Bone Proxy で
  腰と左右の太もも・すね・足に移る。スカート17チェーンの `StaticColliders` は、その8個の下の
  46球を共有する。保存パッケージの検証では個数に加え、参照先の親とボーンを動かした際の追従を確認する。
- 12Bの登録ケースにはplane colliderが7個ある。PhysBone 14個を取り込めても、これらは既存の
  plane非対応方針により出力されない。チェーン生成の成功を衝突挙動の完全な再現とみなさない。
- FrooxEngine 2026.11.16.1330の実DLLを反射で確認したところ、`DynamicBoneChain.StaticColliders`
  は `SyncRefList<IDynamicBoneCollider>` で、同DLL内の具象実装は `DynamicBoneSphereCollider` のみ。
  PlaneCollider型は存在しない。標準コンポーネントへの直接変換はできず、独自コンポーネントは
  受け取るクライアント側にも実装を必要とするため、通常パッケージの互換性を満たさない。
  大球による平面近似も境界・裏面・接触方向が変わるので自動適用しない。必要ならUnity側で
  対応するSphere/Capsuleへ調整した別ケースを作り、実クライアントで衝突を確認する。
  APIは更新され得るため、再検討時は実行対象DLLで実装型と保存可能な参照先を再確認する。
- 複数の PhysBone で、取り付け先ノード・中心・軸方向・全高・半径がすべて一致するコライダーを共有する。

## FBX衣装の明示的な骨参照の回帰事例

Nagmaの手動結合済み衣装では、FBXのメッシュが通常のPrefab Transformを `m_Bones` で参照する。
この階層の採取を生成メッシュだけに限定すると、参照先が生成されず、テンプレート側の骨へ
フォールバックする。静止時の形状が似ていても、本体のHipsを動かした際に衣装が追従しない。
FBXを使うMeshCopyも参照先の階層を採取し、検証済みのimport骨を親として明示的な子骨を生成する。
削除済みRendererはこの採取対象から除く。名前だけで別枝の骨へ結び直さない。

腰に装着する衣装・アクセサリーの追従は、Hipsの一時親を動かし、Hips自身と各Rendererの使用骨が移動したことを確認する。
静止形状は全Renderer共通の剛体変換で座標を揃えて照合する。骨ごとに位置合わせをすると接続の誤りを見落とす。

Unity 2022.3の標準スキン設定では、頂点ごとに正規化前のウェイトの下限0.001と最大4本を適用する。
カスタム設定ではFBXの.metaから `minBoneWeight` と `maxBonesPerVertex` を読む。保存先のMeshXが
保持できるのは1頂点4本まで。元のFBXのコントロールポイントで強い順に選び、全候補が下限未満なら
最も強い1本を残す。同じウェイトの順位にはスキンクラスターの接続順を使う。
一時FBXで残ったウェイトを正規化し、骨配列とPrefabの参照インデックスを保つ。
短い `m_Bones` 配列を検査するときも、同じ下限と本数を頂点ごとに適用する。
全頂点で除外された骨は未使用として扱い、配列内の元の位置を保持する。
例えばMilfyの包帯の `Elbow_support.R` はFBXでは最大0.001057、保存後は約0.000881になる。
保存後の値で一律に切り捨てるとUnityが使用する肘の骨を失う。各FBXのインポート設定を
マテリアル分割・頂点結合より前に適用する。Prefabが直接持つ生成メッシュにはそのアセットのウェイトを使う。
