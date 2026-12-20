# Unity・変換前・変換後の階層比較

骨やスロットの増加を調べるときは、UnityとResoPonの**変換前解析が一致しただけで修正完了にしない**。
同じ入力・選択アバターを変換し、保存済み `.resonitepackage` から階層・骨接続を採取して比較する。
以下は開発用ツール。配布GUIの通常変換には影響せず、採取JSONや実アバターを配布物に含めない。

視点位置の調査は [DescriptorとHead Proxy／Targetの比較](avatar-viewpoint-tests.md) を使う。
Unityの設定値と、骨格で座標系を揃えた保存位置を別々に判定する。

## 一括実行

[Unity参照データ](unity-reference-tests.md)で作った解決済みv2の `coverage.json` を使う。
Python 3.11以降、.NET 11 SDK、インストール済みResoniteが必要。Unityの再起動は不要。

```powershell
python -B scripts/check-converted-avatar.py .local/unity-resolved/<collection>/coverage.json `
  --case omaneko-110 --output .tmp_verify/structure-check/run-001
```

出力先は `.tmp_verify/` 以下の新規ディレクトリ。入力・期待値のSHA-256、選択Prefab GUID、
Prefab入力の依存ファイルと設定を検査する。既存の期待値やローカル登録一覧を上書きしない。
coverageの `conversionArguments` は `[]`（本番の既定選択）または `['--avatar', '名前']` が必須。
`check-prefab-unity.py` の新しい採取結果には選択引数が入る。項目のない旧Prefab基準は再採取する。
アーカイブ外の依存を補完したUnity基準は、通常変換と入力が異なるためこのrunnerでは拒否する。
その場合は依存が揃ったプロジェクト内Prefabで再採取する。

実行内容:

1. 現行ソースから解析・採取ツールをビルドする。
2. 本番と同じアバター選択を検証し、変換前解析を再採取してUnity基準と比較する。
3. 同じ入力を変換し、保存パッケージを `--inspect` で再読込する。
4. パッケージの保存値から構造を採取し、三段階の比較レポートを出す。
5. 入力・期待値・監視対象依存のハッシュを再照合する。

| 出力 | 用途 |
| --- | --- |
| `report.json` | コマンド、ログ、コード・DLL・入力のハッシュ、各工程の成否 |
| `parser.json` / `parser-comparison.json` | 変換前のv2解析とUnityとの差分 |
| `package/*.resonitepackage` / `inspect.log` | 実変換結果と保存形式の再読込確認 |
| `converted.json` | 全スロット・親子構造・姿勢・骨参照の保存値 |
| `converted-tree.tsv` | 表計算等で読めるID・親・有効状態・名前パス・コンポーネント型一覧 |
| `comparison.json` | 階層の対応候補、骨接続の差分、未対応スロットとその参照元 |

変換成功・解析一致・採取成功・構造比較は別の状態として記録する。解析不一致でも変換と採取を続け、
入力不整合では停止する。終了コードは、比較対象範囲の一致0、差分・未検証・工程失敗1、事前条件不備2。
`captured` や `inspect=passed` は階層の正しさを保証しない。runnerはUnity基準を再採取しない。

## スキンの巨大化・縮小を検出する

Unityの解決済み解析には各SkinnedMeshRendererの `skinSizes` が含まれる。
Unityと保存パッケージの両方で、元頂点にbind pose・各骨のワールド行列・ウェイトを適用し、
初期骨格で変形させた頂点の外接箱の幅・高さ・奥行きをメートルで記録する。
非アクティブな衣装も対象にする。比較を骨格の影響に限定するため、両側ともモーフ適用前を測る。
保存側はアーカイブ内のStaticMeshをデコードするため、エンジンの起動は不要。

通常の `comparison.json` の `summary.skinScale` と各Rendererの `skinScale` で判定を確認する。
向き補正により外接箱の各辺は変わるが、点群の直径は常に最長辺以上、対角線以下である。
一方の最長辺が他方の対角線の2倍を1 mm超えて上回る場合だけ `expanded`／`shrunk` とし、
`differences` に `skin-scale` を追加する。`no-scale-outlier` はこの閾値での判定で、
小さな形状差、位置だけのずれ、モーフや動作中の破綻は検出対象外。
旧基準の寸法欠落、ウェイト付き骨の欠落から寸法を復元できない場合、比較先が曖昧なケースは `unverified` にする。
旧Unityデータには `scripts/check-prefab-unity.py` での再採取が必要。

MANUKA DR_05 Variant 1では、修正前の下着2件で巨大化を検出し、修正後はどちらも閾値内となった。
変換前解析を作成できない場合も、同じ入力・選択アバターであることを確認したUnity基準と
保存構造を次のように直接比較できる。この場合の `parserParity` は `unverified` となる。

```powershell
python -B scripts/compare-converted-structure.py unity.json converted.json --report comparison.json
```

単体CLI、保存済み結果の再比較、一括比較では、各JSONを読み込んだバイト列から解析値とSHA-256を取得する。
PackageRegressionDumpも同じファイルハンドルでパッケージのSHA-256を計算してからデコードする。
採取中に同じパスへ別のパッケージが保存されても、記録したハッシュと階層の対応を保つ。
比較中に同じパスが再採取で置き換わっても、レポートの `inputs` は比較に使った版のハッシュを記録する。

## 保存済みパッケージから採取する

登録全件の変換を `scripts/convert-all-local-avatars.py` で完了した後は、
その実行の `report.json` と隣接する凍結済み `registry.json` を使って一括採取できる。

```powershell
dotnet build tests/PackageRegressionDump -c Release -o .tmp_verify/structure-tools
python -B scripts/check-converted-batch.py .tmp_verify/all-avatar-conversions/<run>/report.json `
  --dump .tmp_verify/structure-tools/PackageRegressionDump.dll `
  --output .tmp_verify/structure-review/<new-run>
```

全登録ケースの存在、入力・パッケージ・Unity基準・解析JSON・coverageのハッシュを確認し、
Prefab入力は採取時のプロジェクト依存ファイルも照合する。変換・inspect済みの全パッケージから
構造を採取し、Unity基準のないケースも骨参照の `null / unresolved` を記録する。
ケース別の `converted.json`、比較可能なら `comparison.json`、全件の `report.json` と `index.html` を出力する。
一覧のケース名から比較結果を開ける。比較できなかったケースでは工程の記録を開く。
VRMは変換時に保存した本番パーサのHumanoidパスとUnity採取ファイルのハッシュを検証し、
読み直したパッケージのBipedRigを同じUnity基準で再照合する。
保存後の `LeftEye` と `RightEye` では、元の親と眼球ボーンの間に Resonite の視線制御用スロット
（左は `Left Eye Pivot`、右は `Right Eye Pivot`）が1つ入り、`EyeRotationDriver` の
`Eyes[n].Root` がそのピボットを参照していれば、経路は一致とする。
変換前パーサの経路は Unity と直接照合し、保存後の眼球の位置も他のボーンと同じ基準で比較する。
既存結果や入力は更新せず、実行DLLと変換時commitの識別情報を引き継ぐ。

Unity/parserが外部プロジェクト依存を補って解析したアーカイブは、通常変換のアーカイブ単独入力と
同一とは扱えない。この場合は `not-compared` にする。古いPrefab基準に依存ハッシュがない場合は、
`scripts/check-prefab-unity.py` で再採取し、出力されたcoverageで `check-converted-avatar.py` を再実行する。
元のバッチ結果は上書きしない。
終了コード0は比較対象範囲の一致、1は差分・未検証・未比較・失敗を含む結果。

### 保存階層の判定

| 一覧の表示 | JSON の `status` | 読み方 |
| --- | --- | --- |
| 要確認 | `needs-review` | Prefab・unitypackage の保存後の比較で `differences` が1件以上ある |
| 不一致 | `different` | VRM の比較で差分がある |
| 差分なし | `no-differences` | 比較できた範囲の差分は0件。未検証項目、未対応の入力や出力、解析の不一致などが残る |
| 対象一致 | `matched-covered-fields` | 比較対象の全項目が一致した |
| 比較不可・失敗 | `not-compared`・`failed` | 比較の前提が揃わなかったか、実行に失敗した |

「差分なし」は終了コード1を維持する。入力・出力の未対応数には、対応も用途も特定できない項目を数える。
統合先を照合した使用骨は `mergedSources`、生成元や役割を特定した補助スロットは `generatedSlots` に分ける。
後者には物理・表情制御のほか、Assets 配下の素材、IK の参照先、装着用アンカーなどが含まれる。
親が補助スロットでも子の骨やメッシュは個別に照合する。
「Unity 解析」は別に確認する。Prefab のまばたき設定が解析時に不一致でも、保存階層の差分が0件なら「差分なし」と表示する。

全件の判定では、変換成功数・同一入力での解析一致数・保存構造の比較対象数を別々に集計する。
`parserStatus` はUnityと変換前パーサの照合結果を示す。VRMの保存パッケージを再読込できなかった場合も、
元のバッチで記録されたパーサ単独の判定を使う。登録ケースが0件のレポートは受け付けない。
次の差分は修正優先度を決めるため追加確認する。

- `activeSelf` は対象の完全なパスと、再読込後の値・driver有無を確認する。
  Hinaの `FY_Tulip` / `Fyuett_afk_object` のような、Prefabで無効な小物が有効になる事例を
  rendererの読み込み待ちEnabled差と混同しない。元FBX名だけの非アクティブ指定では、
  改名・複数インスタンス・別FBX由来の配置を区別できるか確認が必要。
- `sibling-order` は同じ親の対応済み子同士の順を確認する。Prefabの `m_Children` を
  復元しても、インポートしたFBX内部の兄弟順まで一致するとは限らない。
- `renderers[].boneTargets` は、Unityの `Mesh.GetAllBoneWeights()` と保存したMeshXの頂点から、
  ウェイトが **0より大きい** 骨番号をそれぞれ列挙する。Unity側は同じMeshを所有する元モデルの
  骨名、保存側はMeshXの骨名で、各表内で一意な項目を対応させる。その後、Prefabインスタンスで
  実際に指定されたTransformと保存Rendererの参照先Slotを比較する。Prefabで骨を差し替えた場合も
  元モデルの骨名とインスタンスの参照先を区別する。配列長・同じ添字での不一致数は診断情報に残す。
  使用骨の対応がすべて一致すれば、並べ替え・未使用骨の増減は差分にならない。
  Unityと保存側の両方で描画面がなく、骨参照がともに0件で使用ウェイトの記録も空または未採取の場合、
  このRendererの使用骨照合は `excluded` にする。
- `bone-target` は使用骨の参照先の変更、または保存側で使用する骨参照の欠落・null・未解決を表す。
  `missing-weighted-bone` と `extra-weighted-bone` は、一方で使用される参照先が反対側の使用骨に
  存在しないことを表す。保存側の該当indexが分かる場合は、その骨の頂点ウェイトの最大値も記録する。
  元モデルの骨名が重複・不明、Transformが未対応、旧スナップショットに使用骨の記録がない場合など、
  証明できない対応は `unverified` に残す。全null参照は `unresolvedOrNullBones` で調査できる。
  ここでの一致は骨参照の一致を示す。頂点ごとのウェイト配分とbind pose、実際に動かした際の変形は別途確認する。
- Yuzukiの `tail-dog` はPrefabの骨参照が174本、現行FBXの骨表が183本で、Unityでは使用骨の
  `tail-dog_02` が `tail-dog_11` を指す。ResoPonの `ResolveShortenedBoneArray` は同一FBXの
  オブジェクトID・一意なパス・省略骨が未使用であることを確認する。この例では未使用の舌の骨9本が
  途中に加わったため、範囲内5本も含めた使用骨14本の参照を復元する。
  比較側は解析一致を前提に、Unity が採取した元モデルの骨名、参照元の GUID、欠落区間と後続の並びから
  復元先を別に求め、保存先と一致した場合は `recovered` とする。`recoveredBindings` に元の参照と復元先を残す。
  Unity が `missing weighted bone` で寸法を採取できなかった場合、元の FBX から重み付き頂点を読み取る。
  メッシュ ID、骨表と全使用骨の対応が確定した場合に限り、Unity の姿勢で寸法を再計算する。
  `skinScale.sizeReference` は `fbx-unity-pose`、計算値は `referenceSizeMeters` に記録する。
  Unity の欠測理由を残し、計算できなければ未検証とする。
- 元の骨名がすべて空、または名前の相違が他の骨と衝突しない1か所だけのとき、両側の骨表と参照配列の
  長さが等しく、使用添字とその全参照先が添字ごとに一致すれば `pairedByIndex` に記録する。
  Nagma のように同じ親の下に同名骨が並ぶ場合は、Prefab の配置ごとの識別子と fileID を使う。
  保存スロットまで一意にたどれる候補を `prefab-identity` とし、親・有効状態・兄弟順も照合する。
  識別子で確定できない場合は、対応済みの親から同名の子の数と兄弟位置を照合する。
  位置を使った骨接続の照合は `siblingIndexBindings` に記録し、兄弟順の判定には使わない。
- Unity でメッシュ参照が空、またはジオメトリが空と確認でき、保存側にも候補がない Renderer は除外する。
  両側で骨参照・骨表が空でウェイトがないことを確認した場合、スキン寸法は `not-applicable` とする。
- `Renderer.Enabled` はResoPonのメッシュ読み込み制御が駆動するため、Unity解析と差分比較の対象から除く。
  読み込み中・完了後の表示切替はResoPonの動作試験で確認する。

```powershell
dotnet build tests/PackageRegressionDump -c Release -o .tmp_verify/structure-tools
dotnet .tmp_verify/structure-tools/PackageRegressionDump.dll --structure `
  avatar.resonitepackage .tmp_verify/structure-check/converted.json
python -B scripts/compare-converted-structure.py unity.json parser.json `
  .tmp_verify/structure-check/converted.json --report .tmp_verify/structure-check/comparison.json
```

親ディレクトリは事前に作成し、JSONには新しいファイル名を指定する。
`--structure` なしの既存 `resopon.package-snapshot` v1形式は従来どおり。
新形式は `resopon.converted-structure` v1。エンジンを起動せずRecordPackage/DataTreeを読む。
単独比較は渡されたJSONを比較するだけなので、元入力と変換パッケージの同一性の確認は一括runnerを使う。

採取内容:

- 非アクティブを含む全スロットのID、親ID、兄弟index、名前パス配列、tag、有効状態。
- ローカル位置・回転（xyzw）・スケール。Resoniteの保存座標系をそのまま記録する。
- コンポーネント型とEnabledの保存値、SkinnedMeshRendererの順序付きBones・BlendShapeWeights。
- BipedRigの部位名からスロットへの参照。
- 各コンポーネントの保存フィールドにあるスロット参照候補（フィールドパス付き）。
  DynamicBone等の参照元調査にも使える。シリアライズされた値がスロットIDと一致するものを列挙するため、
  同じID文字列を持つ文字列フィールドと参照型の区別までは行わない。

スロットIDは `r/兄弟index/...`。同名スロットを区別するが、階層挿入で変わる。
`serializedId` は保存データ内の参照解決用で、別変換との照合キーにはしない。
骨参照は `resolved / null / unresolved` を区別し、順序、重複、nullを消さない。
骨かどうかは名前で推定せず、スキンまたはrigの参照で判断する。

## 口形とブレンドシェイプの照合

Unity の新しい v2 採取には `lipSync` が入る。Descriptor の方式、参照 Renderer、宣言した
shape 配列を記録する。パラメーター方式では独立したプレビュー階層で FX に音素0〜14を入力し、
Voice=1 で1秒評価したとき、その音素だけで100になる shape を測る。既定状態で反応がなく、
音素レイヤーの Any State に単一の真偽スイッチがある場合は、その反対値も測定して条件を残す。
これらは指定条件での割当であり、動作中の音量曲線や表情の全組合せは測定しない。

保存側は `PackageRegressionDump --structure` の `visemeDrivers` に、有効状態、Analyzer の接続先、
各音素のフィールド参照、その所有 Renderer、ウェイト添字、埋め込みメッシュの shape 名を保存する。
上記の一括実行または `compare-converted-structure.py` が `comparison.json` の `visemes` に
一致数・欠落・余分な割当を出す。名前が同じ表情制御用 Slot もあるため、対象 Renderer を
一意に識別できないときや、旧データに採取項目がないときは未検証になる。
無音と母音が同じRendererの同じshapeを使う場合、保存したドライバーは無音時にそのshapeを
駆動しない。他の音素に未採取分があっても、この接続が残っていれば不一致として報告する。
パラメーター方式で一部の音素しか採取できなかった場合も、接続先が確定した音素の余分な割当は不一致になる。

口形を全件照合するときは、次の回帰ケースを区別する。

- GameVketChan は FBX インポーターが省略する `Silence` を含む。復元したチャンネル名と
  保存後のドライバーの接続先をセットで確認する。
- アイザラ、Omaneko、Tolass は複数の音素に同じ shape を指定する。期待値は
  Renderer・音素・shape の組で数える。ユニークな shape 数だけを比較すると欠落を見逃す。
  `DynamicVisemeDriver` では `Drivers` の各 `Target` に対して `Sources` の音素を一つずつ記録する。
  `field` と `weightField` は同じウェイトを指す。旧版の ProtoFlux 合成では前者が音素の直結先、
  後者が最大値を合成した後のメッシュの接続先。
  `PrefabSceneSmoke --viseme-package <package> <expectations.json>` はヘッドレスエンジンに
  パッケージを読み戻し、音声解析を止めて Analyzer の出力にテスト信号を与える。
  単独のヘッドレスワールドでもドライバーが更新されるよう `ForceFullUpdateCycle` を有効にする。
  個別入力、同時入力（動的ドライバーは加算、旧版は最大値）、ゼロ、無音復帰で各 shape の応答を確認する。
  期待値は Unity 等から得た音素名と shape 名の JSON オブジェクトで指定する。
- Ricorine は Descriptor の宣言配列が空でも FX を評価すると15音素が得られる。
  Bel Albino は `MouthMode=2`、`CN_MOUTH_MORPH_CANCEL_ENABLE=true`、`Voice=1` で
  5母音の独立した応答を確認できる。接続の比較には FX で観測した対応を優先し、残りの音素は
  Descriptor の指定先 Renderer に存在する宣言名で照合する。Bel Albino の接続期待数は15。
  レポートの `declaredFallbacks` は宣言から補った数で、FX の測定条件と結果は別に記録する。
- VRM 0.x は入力の母音プリセットから対象メッシュとモーフ添字を引き、保存先の Renderer・
  shape 名と比較する。AvatarSample_C は5母音が比較対象になる。

VRMのテストアバターを登録するときは、元の入力と同じSHA-256のVRMを隔離プロジェクトでUniVRMの
該当世代のインポーターに読み込ませる。VRM 0.xでは、生成Prefabの `VRMBlendShapeProxy` から
各母音クリップの `RelativePath` と `Index` を取り、対象の `SkinnedMeshRenderer.sharedMesh` で
shape名を引く。保存側でも実際のメッシュ名・shape名とドライバーの接続先を照合する。
AvatarSample_C.v0ではUniVRM 0.128.3の顔が57 shape、保存メッシュが55 shapeで、5母音の
添字が2ずつずれる。5母音の名前・接続先・発話後のリセットは個別に検査できる。
元のshape列の欠落と、口パクが意図したshapeに届くかを別々に記録する。

FBXのshape名を検証するときは、Unityの選択Rendererと、対応する保存メッシュ（埋め込みMeshX）の
名前を添字ごとに比較する。同名の表情制御用Slotを件数に含めない。

Lyphosのように別チャンネルが同じGeometry名を持つケースでは、名前に加えて順序と頂点変位を照合する。
前処理と別名解決の条件は[VRChatのブレンドシェイプ](vrchat-blendshapes.md)を参照する。

チャンネル順の回帰検査では、Unity採取結果の各Rendererの `blendShapes` と、保存パッケージの
対応するStaticMeshを復号した名前配列およびRendererの `BlendShapeWeights` を同じ添字で照合する。
名前・順序・要素数は完全一致とし、ウェイトは `abs(Unity値 / 100 - 保存値) > 1e-5` を差とする。
元のチャンネルが保持されたかは、名前で対応させて全frameのウェイトと全頂点の位置変位を
修正前後で比較できる。Rendererの対応や参照先のメッシュを確かめられない場合は未検証として残す。

## Modular Avatar の骨格統合を追跡する

`convert-all-local-avatars.py` と `check-converted-avatar.py` は変換時に
`RESOPON_TRACE_MODULAR_AVATAR=1` を設定する。Prefab 系の変換では、検証用の
`*.resonitepackage.merges.json` を変換元ケースのパッケージの隣に作る。
通常の変換では出力しない。パッケージ本体には追跡用のコンポーネントを追加しない。
一括実行では元のケース別出力を保持する。集約したパッケージだけでは追跡を再現できない。

1. 全件の保存階層レポートで「MA 追跡」の件数を開く。`merges.html` の各行は Unity の
   Transform ID・階層と、再読込した Slot ID・階層の組である。処理は統合先への置換
   (`merged`)、親の変更 (`reparented`)、Bone Proxy による取り付け (`proxy`)、
   移動した枝の子孫 (`descendant`) に分かれる。
   連続した統合は最後の置換先までたどる。同じ保存先に複数の入力が統合されることがある。
2. `comparison.json` の `mergeTrace` は Unity の Transform ID で引ける。
   `index` は統合前の変換シーンでの番号、`sourcePath` はその時点のパス、
   `target` と `targetPath` は保存先を表す。`destinationPath` は最終的な置換先の統合前パス。
   `proxy` では `destinationPath` が取り付け先の統合前パス、`target` が移動したスロット自身を指す。
   `tracedSources` は対応できた入力数、`tracedSlots` は通常の一対一対応に含まれない追跡先の実数。
   使用骨から照合した `mergedSources` と重複するので加算しない。
3. 追跡は Unity と変換前解析の一致を前提にする。インポート時のルートを考慮して完全パスを照合し、
   元モデルの GUID を確認する。展開済みの衣装は同じ配置・元 Prefab の Renderer が使うモデルが
   一意なら、その GUID を使う。モデル情報のない手動配置の骨は独立して特定した衣装の親と
   完全パスを使う。手動配置の Bone Proxy は、元の Transform または GameObject の識別子で
   保存先を一意に特定できればルート直下でも追跡する。パスの重複や由来の矛盾、消失した
   追跡先は `merge-armature` の未検証に残す。
4. 本体側の既知の統合先や保存先の統合前パスと矛盾した場合は `merge-target` を調べる。
   どちらの根拠もない場合は未検証になる。追跡した枝の親子関係の差は
   `merge-parent` を調べる。統合先に移った子同士の相対順も検査する。本体の骨に吸収された子の
   元の位置は `siblingOrders[].projectedOut` に理由を記録してから比較対象を決める。
   Fyuett Hina の `FY_Chignon_Hina` では頭の下に移動した
   花・髪・リボンの3枝の順序を確認できる。Clonka Variant 4 では帽子・髪・耳の10枝、
   Variant 5 では左右の手の下に移った指の枝が対象になる。残る子が2つ未満なら順序は
   `not-applicable` とする。用途不明の子があれば分かる範囲で相対順を調べ、全体は未検証に残す。
5. Bone Proxy は計画時の取り付け先と保存後の親を照合する。予定どおり親が変わった場合は
   元の親との違いを差分に含めない。`proxy-parent` が出た行は
   `mergeTrace` に載らない。差分は `differences` の `expected` と `actual`、未検証は
   `unverified` の `reason` を調べる。計画上の親は元の `*.merges.json` の `entries` にある
   `plannedParent` と `destinationPath` で確認する。物理の挙動、見た目は別途検証する。

単体比較 CLI で使うときは `compare-converted-structure.py` に `--merge-trace FILE` を指定する。
単体 CLI は追跡ファイルと保存階層のパッケージ SHA-256、保存側の ID とパスを照合し、
比較中に追跡ファイルが変わっていないことを確認する。一括比較と保存済み結果の再比較では、
変換時に記録した追跡ファイルの SHA-256 とも照合する。
旧レポートで追跡ファイルやその `origins`・`added`、解析の `transformOrigins` が欠けると、
入力の識別子を使った照合ができない。既存の Unity 基準を使い、現行の `convert-all-local-avatars.py`
または `check-converted-avatar.py` で変換からやり直す。保存済みの比較を再実行するだけでは記録は増えない。

## 独立した保存先を持たない入力を調べる

全件一覧の「独立スロットなし」は、用途を確認した入力の数を示す。
ケース別の `comparison.json` で `projections` のキーを `transforms[].sourceId` と照合する。
Unity と解析結果が一致したケースで、解析時の配置計画、コンポーネント、骨や描画の参照、
変換中に記録したスロットの由来を使う。配置予定の子や不明な枝が消えた場合は入力未対応に残す。

| `role` | 確認した用途 |
|---|---|
| `prefab-group`、`empty-transform` | 独立して配置しないグループ、空の Transform |
| `component-only` | メニューやパーティクルなどの設定用オブジェクト。各機能の動作は照合範囲外 |
| `empty-mesh` | メッシュ参照または描画面が空の Renderer |
| `bounds-anchor` | スキンが `rootBone` として参照し、骨配列には含まれない単独のアンカー。参照元は `rootBoneFor` |
| `collider-owner` | PhysBone コライダーの設定元。保存後の接続先は `colliders` に記録 |

独立スロットなしと確認したコライダー設定元について、Unity の参照元・ルートと解析側の形状を使う。
球とカプセルは保存した
`DynamicBoneChain.StaticColliders` の順序、球の数・親・位置・半径を照合する。
統合前に別々の骨に付いた同じ形状のコライダーは、統合後も別々に数える。
未参照と無効は別に記録する。平面と内側判定は球の外側との衝突では再現できないため、
一覧の内訳に形状の変換対象外として表示する。「対象一致」は階層の判定であり、衝突の再現を保証しない。

出力側では変換前からあったスロットを追跡ファイルの `origins`、後から生成したものを
`added` で区別する。`setupRoles` は部位コライダー、一人称用メッシュ、離席表示の用途を示す。
他の出力は、FBX の親スロットを `modelContainers`、入力のオブジェクトと別のスロットに
描画を保存した場合は `separateRendererSlots` で確認できる。生成時期だけでは用途を確定しない。

## 統合後の衣装と使用骨を確認する

Unity で衣装の下にあった骨が、本体の骨格に統合されることがある。
この場合は Transform の一対一対応と、メッシュが参照する骨の検査を分ける。

1. 一覧で「統合骨一致」「統合骨不一致」「統合骨未検証」を確認する。
   各欄は統合先の候補を得た使用骨をメッシュごとに数える。同じ骨を複数の衣装が使えば複数回数える。
2. `comparison.json` の `renderers[].boneTargets.mergedCandidates` で、
   Unity の `sourceBone`、推定した `expected`、保存後の `actual` を照合する。
   パスは `transforms` と `converted.json` の `slots` から ID で引ける。
3. 統合先を推定できなかった骨は `unverified` の `bone-target` で調べる。
   骨名が空のメッシュでも、両側の使用骨をすべて特定できれば `targetSet` に参照先の集合の比較結果が残る。
   集合が一致しても個々の割り当てが不明なら、メッシュの判定は未検証のままにする。

統合先の推定には、対応済みの衣装直下にある骨格と、単一の `BipedRig` の腰を使う。
追跡で確定した保存先と推定先が異なる場合は、追跡先で使用骨を照合し、推定の集計には含めない。
衣装の骨格名が `Armature` で始まらない場合は、Unity の Renderer の `rootBone` が衣装の腰を指すことを条件にする。
衣装の骨格が元のパスに残らず、腰からの経路が一意な場合に、本体の腰以下で同じ経路を探す。
経路全体に `.1` などの同じ連番が付く場合は、元メッシュの骨名が各段階で連番を除いた名前と一致することも確認する。
この候補を同じ衣装のメッシュにだけ使い、実際の保存先と比較する。
Unity の採取値には Modular Avatar の統合指定が含まれないため、この推定だけでは元の Transform の帰属は確定しない。
照合した統合候補がすべて一致した骨は `mergedSources` に元IDと統合先IDを記録する。
元の Transform は詳細に残し、親子や兄弟順の一対一対応には使わない。

## 比較結果から修正する手順

1. `parserParity` が不一致なら、先にUnityと変換前の `parser-comparison.json` を確認する。
   元のUnity基準を保持し、Prefab合成・FBX解析など原因の工程を修正する。
2. `transforms` の対応候補と `unmappedSlots` を確認する。完全なルート相対名前パスを
   変換後パスの末尾と照合する。複数候補はまず `prefab-identity` で区別する。
   その後も対応済みの親と子から一意に絞れなければ
   `ambiguous` とする。名前中の `/` は区切らず親IDからパスを復元する。
   同じFBX由来の子を探す際は、モデルルート直下に同名で変形もコンポーネントもない有効な
   ラッパーだけがある場合、その直下も調べる。Aizara の武器でこの構造が使われる。
   `--structure` は動的変数の配置と参照先から、ルート直下の `DV`、`Avatar System`、`Avatar Settings` の ID を
   `generatedRoots` に記録する。これらと子孫を自動対応から外し、入力に由来する同名スロットは残す。
   `avatarSettingsRoots` には `Avatar/Settings` の参照先を記録する。解決できなければ空配列になる。
   設定フォルダーとその中のテンプレートを除く判定には `generatedRoots` を使う。
   コントローラーは同じスロットの `DynamicBoneChain` と `ValueField<string>`、直下の `DynamicField` で識別する。
   Legnia 4P では、Unity の `EditorOnly` の衣装と物理設定テンプレートが
   同じ `skirt` という名前を持つ。対応先が見つからない衣装は未対応として残す。
   `DynamicBoneSphereCollider` が1個だけ付いた末端スロットは生成球として除く。
   角度制限用の `Authored Endpoint` はチェーンの2本目の参照と設定項目で識別する。
   `generatedRoots` がない JSON では生成フォルダー全体を候補から外せない。
   同名候補が混在する場合は、保存パッケージから `--structure` で JSON を再取得する。
3. `unmappedSubtrees` で連続した未対応部分木を数え、`referencedBy` で利用箇所を追う。
   `sameNameSourceIds` は調査用で、対応判定には使わない。表情・装着・素材用の生成スロットも
   含まれる。参照がないことだけを削除理由にしない。
4. 曖昧な対応を入力・変換処理から確認できた場合だけ、明示的な対応表を作る。
   ファイルには `unitySha256`、`packageSha256`、`transforms`（Unity Transform ID→変換後Slot ID）を
   記録し、比較CLIへ `--mapping mapping.json` を渡す。ハッシュが変わった対応表は拒否する。
   多対一指定は認めず、自動候補との衝突も曖昧として残す。
   ルート名が一致し、単一の `BipedRig` の腰が `CenteredRoot` 配下の対応済みの骨なら、
   階層比較で保存ルートを候補にする。ルート直下の同名候補が複数あれば、別の対応済みの枝に属するものを除き、
   一意に絞れた場合だけ採用する。球の位置比較でルートを座標基準に使うには明示的な対応が必要。
   Omaneko のように保存名の末尾に番号が付く場合、頭と腰が別々に対応し、元の直下の枝が
   2本以上あり、すべてが `CenteredRoot` 直下に対応するときだけルート候補にする。
   単体runnerにも `--mapping FILE` を指定できる。初回の生成物を見て対応を確認したら、
   同じcoverage・ケースに `--review-run 初回の出力ディレクトリ --mapping FILE` を追加し、
   `--output` に新しいディレクトリを指定する。元の変換・inspect・採取の完了と入力・パッケージ・
   比較用JSONのハッシュを検査し、そのパッケージを再ビルドや再変換なしで照合する。
   全件runnerは `--mapping ケースID FILE` を必要なケースごとに指定する。
5. 対応候補上の有効状態、対応した祖先、同型Renderer、頂点が使用する骨の参照先を比較する。
   対応先ごとにMeshRendererとSkinnedMeshRendererの数を双方向に照合し、増減を
   `renderer-count` として記録する。骨の個別照合は同型Rendererが両側で一つずつの場合に行う。
   `siblingOrders` は元の兄弟同士の相対順序を比較する。補助階層を経由したSlotの位置も考慮し、
   未対応の親・子や親関係の不一致がある群は `unverified` にする。2本以上の子を照合できるときは
   部分的な順序を `partialOrder` に記録する。部分照合で見つかった差も `sibling-order` として
   報告する。生成補助Slotを含む絶対indexの一致や、skinのBones配列順とは区別する。
   UnityのRendererに対応するSlotで件数が0なら、その子のFBX階層も調べる。たとえば
   KipfelのFishToyでは同名の子、HinaのFY_TulipではRootNode配下の同名の子にRendererがある。
   直下または未対応のRootNode直下に同名・同型・同じ階層有効状態の候補が一つあり、
   他の元Rendererが所有し得ないとき、そのコンポーネントを対応先として検査する。
   `differences` と `unverified` を分け、未対応骨をnull一致と見なさない。
   bone数・順序の差にはインポータの未使用骨除去やスキン再構成もあり、差分だけで不具合とは断定しない。
6. 原因の変換工程を修正し、自作fixtureまたは明示したパッケージ期待条件を回帰検査に追加する。
   新しい出力ディレクトリで一括runnerを再実行し、修正前後の報告を保持する。
   スキン変更は[保存スキンの追従試験](local-avatar-tests.md)、外観と装着はクライアントで確認する。

完全に一意な名前対応も出典を証明するものではなく `unique-path-candidate` と表記する。
Modular Avatarで移動した子が、削除された別の同名オブジェクトの元pathを占める場合もある。
Legniaの `PBcollider_chest` はこの判別が必要で、元の無効な本体側オブジェクトと、髪側の
有効なcolliderを同じものと見なさない。元Prefab occurrence/Transform ID、除外指定、
配置・Merge Armatureの情報で出典を確認し、候補pathだけで有効状態を戻さない。
除外元が親の原点から離れ、保存先だけが原点にあり、親と自身の名前が同じ未対応の非除外コライダーも
原点にある場合は、`editor-only-transform` を未検証に残す。確認済みの明示対応があればそちらを優先する。
ただし無効な除外元と有効な保存先を区別でき、有効な PhysBone が参照する有効なコライダーを
その保存先に統合する候補が一意なら、`mergedCollider` にその入力IDを残す。
未使用の除外骨を調べるときは、修正前後で削除されたパス、使用骨の参照先、メッシュ寸法を照合する。
骨配列の空きは `unresolvedOrNullBones` の `status` が `null` で `weighted` が `false` であることを確認する。
変換後のTRSは階層・単位・座標軸が異なるため、そのままUnityと数値一致判定しない。
RootBone相当、bind pose、頂点ウェイト、物理の挙動、実行時のEnabledを駆動するリンクも別検証。
`matched-covered-fields` でもこれら未比較範囲が検証済みになるわけではない。

### 子スロットに移ったRendererと三角形の照合

UnityのRendererが対応Slotに見つからない場合は、子孫の同型Rendererを調べる。親パスとメッシュ参照を使って同名の小物を区別する。

UnityではFBX・metaを読み込み、RendererのGUIDとlocal fileIDからメッシュを取得する。保存側はRendererの参照から埋め込みMeshXを引く。
軸の順列・符号、一様スケール、平行移動を揃え、使用頂点の位置と、面を構成する3点の組を重複込みで比較する。
四角形の対角線が異なる場合は、面積最大の三角形から残りの点までの距離を測る。非平面なら対角線の変更で表面が変わる。

全Rendererを調べるときは、Unityの各Rendererを1行として、同じメッシュを参照する複数の
インスタンスも個別に残す。Aizaraのナイフのように、同名部品の前にFBXのRootNodeと
モデルルートが挿入されるケースでは、鞘・ナイフを区別する親パスも使って対応付ける。
対応先がない場合はUnity側のメッシュ参照、階層上の有効状態、EditorOnlyタグを確認する。
Unityが採取した `editorOnlyTransforms` は子孫も含めて出力対象から外れる。除去できた階層は
未対応Transform数と兄弟順の期待値から除く。保存側に対応するSlotやRendererが残っていれば、
非アクティブでも差分として報告する。同名の候補を区別できない場合は未検証とする。
メッシュ参照がnullのRenderer、およびUnityが頂点または描画インデックスがないと確認した
Rendererは、保存側に存在しない場合に除外理由を記録する。対応するRendererが残る場合は
`hasGeometry` を照合する。埋め込みメッシュには頂点とインデックスを持つプリミティブの両方があれば
不一致とし、両側とも空なら形状は一致とする。SphereMeshは旧ダンプでも `sphereRadius` から
識別できる。読み取れないプロバイダーや形状の証跡がない旧ダンプは未検証として報告する。非アクティブなだけで除外すると、
衣装を後から有効にするアバターの欠落を見落とす。
Unity側に描画可能なメッシュがあり、保存側の対応Rendererに形状がなければ `renderer-geometry` の差分になる。
通常の静的メッシュの有無を確定するには、Unity側の `emptyMeshRenderers` と保存側の `hasGeometry` が必要になる。
保存側の `Mesh` は MeshRenderer と SkinnedMeshRenderer でメッシュ参照として読む。
他のコンポーネントでは同名フィールドにリストなど独自のデータを保存できる。

三角形数に差があれば、面積ゼロの退化面を除いて再集計する。
近い頂点が複数ある場合は最近傍の衝突を記録し、許容距離内の候補から一対一対応を
作れるかを調べる。対応が曖昧な位置をまとめても残る面の差は、その頂点の選び方だけでは説明できない。

`python scripts/compare-mesh-surface.py mesh.json` は、位置を対応付けた後の基準姿勢の表面を
比較する。JSONの `positions` は共有の3次元座標配列、`unityTriangles` と `savedTriangles`
は各三角形の位置インデックス3個の配列。共有座標・別座標ともに、面積ゼロの面を除いた結果、
両側の描画面がゼロなら未検証、片側だけがゼロなら不一致とする。共有座標では同じ面を重複数込みで相殺する。
残りの連結領域は、面積が最大の三角形を基準に、各頂点の平面からの距離を測る。
領域の最長軸寸法の `1e-5` 以内に収まれば一つの平面として扱う。折れ目がある領域は、
各基準面に沿って隣り合う三角形を集め、面ごとに有向境界の被覆と重複度を照合する。
共有座標で同一直線上にある辺は、途中に頂点が追加されても同じ区間として照合する。
端点で接するだけの面は別領域として扱う。
近接頂点の対応が一意にならない場合は、単位・座標をそろえた保存側の `savedPositions`
も渡す。両側の退化面を先に除き、Unityの描画面が参照する頂点だけから最長軸寸法を求める。
残った三角形の3点がその寸法の `1e-5` 以内で合うか調べる。
頂点候補が接する面の最も少ない角から実在する面をたどり、残りの2頂点を照合する。
同じ位置に複数の面が重なる場合も各面を一度だけ使って対応付けられれば一致とする。
両側に描画面が残って対応を確定できない場合は未検証として未対応数を報告する。
この方法で骨ウェイトや頂点IDの同一性は判定しない。
UV、法線、変形後の差を調べる際は、これらの属性を別途比較する。

Unity組み込みSphere（fileID 10207）の元の半径は0.5 m。センチメートル単位のFBXの下では
Rendererに親の単位の補正を適用し、子の取付位置とスケールにその補正が伝わるのを防ぐ。
比較結果の `renderers[].sphere` に、参照先のSphereMeshの半径、親のTRSをすべて適用した
中心と実寸を記録する。腰・頭・左右上腕の対応でメートル単位の座標系を揃える。
骨の対応が揃わない場合は、明示的に対応付けたアバタールートの位置と回転を基準にできる。
中心位置の許容差は1 mm。半径はX・Y・Z・XY・XZ・YZの6方向に投影した広がりを比較し、
絶対差1 µmまたは相対差0.01%までを許容する。基準が確定しない場合、回転に依存しない
実寸の差があれば不一致を報告し、それ以外は未検証とする。

保存した表情はMeshXのチャンネル名・順序とRendererの初期ウェイトを検査する。
通常はUnityのPrefab値を100で割り、絶対差 `1e-5` を超えたら報告する。
VRChatの変換前解析では、顔のRendererとチャンネルが一意に特定できる場合に、
FXの定数、開眼時の値、左右の手を離した状態（L0R0）の元クリップから初期表情を求める。
Prefab値から変わるチャンネルだけを `animatorInitialPose` に記録する。
たとえばTolassの口と頬は3チャンネルが変わる。Unityとパーサの比較には元のPrefab値を使う。
解析が一致したときだけ、保存後の比較にこの初期表情を使い、対象Rendererの比較結果にも残す。
この値はResoPonの表情解析を使った予測であり、UnityでのAnimator再生結果は別途確認する。
同じチャンネルの `initialPoseWeights` があればそちらを優先する。
neutralで初期値を上書きする入力には、元クリップ・VRMプリセットから取得した証跡を
`compare-converted-structure.py --initial-pose pose.json` に渡せる。
JSONには `unitySha256` と `initialPoseWeights`（Renderer ID → チャンネル名 → 0–1単位の値）を記録する。
単体runnerにも同じオプションを指定でき、全件runnerでは `--initial-pose ケースID FILE` を使う。
口パクは同じRenderer・同じシェイプを母音とSilenceが共有した場合だけ、無音時の接続を除く。
独立したSilenceの欠落や、無音で共有母音を駆動する接続は差として検出する。
直接指定の口形では空欄と `-none-` は未設定を表す。指定したシェイプの一部がUnityで見つからない場合も、
取得できた接続の欠落を不一致として報告し、確認できなかった音素は `unavailablePhonemes` に記録する。
同名の兄弟Rendererでも、Transformの明示対応からコンポーネントまで一意に特定できれば、
口形はUnityのRenderer IDと保存側のコンポーネントIDで照合する。対応が曖昧な接続は未検証として記録する。

### Omanekoでの調査上の注意

FBXから読み込んだ骨格下の元メッシュスロット、Prefabから再構築したrendererスロット、
表情制御内の項目に同名が現れる。rendererを取り除いた元スロットが残る場合もあるので、
名前別の件数だけでは重複描画や余分な骨格を判定できない。骨格自体がスキン・rig・物理の
どこから参照されているかと、現在のrendererコンポーネントの有無を合わせて確認する。
実入力パス、採取結果、修正前後の件数は `.local/avatar-tests.json` とローカル結果に記録する。

Omanekoの余分な骨格には二つの原因があった。ウェイトを持たないFBX末端をPrefab由来の
新規helperとして重ねて生成する経路と、Unityで髪・耳の親を変更した後も元FBXの未使用の枝を
残す経路である。前者は完全な元pathを検証して再利用し、後者は実参照とPrefab上の存在を
保護したうえで骨格参照用templateに限って削除する。単なるSlot数削減を期待条件にしない。

眼球の Pivot は `EyeRotationDriver` の Root、`Aligned Hand` は VRIK の手の参照で用途を確認する。
対応する左右の `BipedRig` の骨が直下にあれば、その骨と子孫のパスから補助スロットを除いた候補も調べる。
補助スロット自体を元の親へ多対一対応させない。元骨の一意な対応・祖先関係、
順序付きskin bone接続、Unityにある末端の欠落と重複を確認する。
補助階層・外観・物理などの未検証項目は報告に残す。

未使用のラッパーを畳んだ出力では、元Prefabルートの対応先が残る親Slotへ変わり得る。
古い対応表を流用せず新しいパッケージに対して採取し直す。子のワールド基底、スキンの
renderer相対基底・bind pose、視点、Root追従、兄弟順を確認する。元ルートのTRS自体は
子へ合成するため数値一致を求めない。`CenteredRoot` のIK参照とcolliderは保持する。

## ツールの回帰検証

```powershell
dotnet .tmp_verify/structure-tools/PackageRegressionDump.dll --check-structure .tmp_verify/structure-check/synthetic.json
python -B -m unittest discover -s tests/ConvertedStructureComparison -v
python -B -m unittest discover -s tests/PackageRegressionComparison -v
```

自作階層で同名の曖昧性、骨配列の順序、null・未解決参照、入力不整合、対応表の期限、
既存レポートの保護を確認する。実DLLの保存形式は実変換後の採取・再読込でも検証する。
