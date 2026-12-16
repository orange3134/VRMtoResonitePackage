# ResoPon

VRMアバターを **.resonitepackage** に変換するWindows用ツールです。
変換した resonitepackage は、Resonite のファイルブラウザやインベントリへの
ドラッグ＆ドロップでそのままインポートできます。

## 特徴

- **VRM をexeにドラッグ＆ドロップするだけ**で変換完了
- VRM 0.x / VRM 1.0 の両方に対応
- Resonite本体（FrooxEngine）のインポーターをヘッドレスで動かしているので、
  Resonite内で手動インポートしたときと同じ品質のモデルが得られる
- さらにVRMの正確なメタデータを使って、ゲーム内の手動セットアップを超える自動化:
  - **ヒューマノイドリグ**: VRMのhumanoidボーンマップから正確にBipedRigを構築（名前推測に頼らない）
  - **視線・まばたき**: VRMのexpression（blink/blinkLeft/blinkRight）から目のセットアップ
    EyeRotationDriverのMaxSwingを自動調整
  - **視点位置**: VRMは左右の目ボーンの中点を基準に前方・上方へ配置。両目が揃わない場合は頭ボーンを使う。VRChatはDescriptorの視点を優先
  - **アバター保護**: SimpleAvatarProtectionを既定で付与。「アバター保護を付けない」は保存されないため、保護を外す場合はEXE起動ごとに選択してください。
  - **AvatarRenderSettings**: 前髪が一人称視点を遮る問題を回避
  - **手の向き**: ボーン位置から決定論的に計算（+Z=中指方向、+Y=手の甲）
  - **リップシンク**: VRMのExpressionを元に設定。
  - **揺れもの**: VRMスプリングボーン → DynamicBoneChain変換（コライダー込み）
  - **マテリアル**: MToonのマテリアル設定を極力忠実にXiexeToonに反映。

## 必要環境

- Windows x64 + .NET 11 Desktop Runtime（x64）
- .NET 11 対応版の Resonite（2026.11.25.87 で動作確認）

日付形式の旧バージョンから移行するときは、初回のみ手動で `ResoPon.exe` を更新してください。
配布版は起動時に GitHub Releases の最新版を確認します。更新がある場合は確認画面から
ダウンロード、実行ファイルの差し替え、再起動まで行えます。起動時の確認は設定画面で無効にできます。

## 使い方

画像付きの使い方は[日本語ガイド](docs/user-guide/ja.md) / [English guide](docs/user-guide/en.md)を参照してください。
原稿はGitHubで管理し、Notionで公開します。[編集・公開の運用](docs/user-guide/README.md)はこちらです。

アプリ右上の設定ボタンの左隣にある「？」から、日英の使い方、配布先、Resonite、
不具合報告先、外部ソース・素材のライセンス表記へのリンクを開けます。

### ドラッグ＆ドロップ

`ResoPon.exe` を起動して `.vrm` をドロップしてください。

### Resoniteのパス指定

自動検出できない場合は、次のいずれかで指定できます。

1. ResoPon の設定画面で「Resoniteフォルダ」を指定。Unity 拡張と `--use-settings` でも使います。
2. CLI で `--resonite-path "D:\Games\Resonite"` を指定。保存したパスより優先します。
3. 環境変数 `RESONITE_PATH`
4. exeと同じフォルダに `resonite-path.txt` を置いてパスを1行書く

### Unity 拡張を VPM でインストールする

Unity から VRChat アバターを変換するには、**Unity 拡張と同じバージョンの `ResoPon.exe`** が必要です。
VPM でインストール・更新できるのは Unity 拡張だけです。

以前の拡張を手動で導入した場合は、先に `Assets/Editor/` から[手動でコピーしたファイル](#unity-拡張を手動でインストールする)を取り除いてください。

#### ALCOM を使う場合

1. α 版などのプレリリースを使う場合は、**設定** の **VPMパッケージ** で **プレリリース版のパッケージを表示する** をオンにします。
2. **パッケージ＆テンプレート** → **VPMリポジトリを追加** を開き、`https://vpm.pipipigiken.jp/vpm.json` を入力して **VPMリポジトリを追加** を押します。
3. 確認画面で **pipipigiken Packages** の一覧に **ResoPon** があることを確認し、**VPMリポジトリを追加** を押します。
4. **プロジェクト** で対象のアバタープロジェクトの **管理** を開きます。
5. `ResoPon` を検索し、**＋** を押して **適用** を選びます。

#### VRChat Creator Companion（VCC）を使う場合

1. α 版などのプレリリースを使う場合は、**Settings** → **Packages** で **Show Pre-Release Packages** をオンにします。
2. [ピピピ技研の VPM 配布ページ](https://vpm.pipipigiken.jp/)で **VCCに追加する** を押し、VCC でリポジトリの追加を承認します。
3. **Projects** で対象のアバタープロジェクトの **Manage Project** を開きます。
4. `ResoPon` を検索し、**＋** を押してプロジェクトに追加します。

#### ResoPon.exe を用意する

[GitHub Releases](https://github.com/orange3134/VRMtoResonitePackage/releases) から、インストールした Unity 拡張と同じ版の `ResoPon.exe` をダウンロードします。
たとえば拡張が `1.0.0-alpha.1` なら、[v1.0.0-alpha.1](https://github.com/orange3134/VRMtoResonitePackage/releases/tag/v1.0.0-alpha.1) の **Assets** にある `ResoPon.exe` を使います。
Unity で[最初の変換](#unityの右クリックメニューから変換する)を開始するときに、このファイルを選びます。
拡張を更新したときも、EXE を同じ版にそろえてください。

### Unityプロジェクト内のPrefabを変換する

Unityプロジェクト内のVRChatアバターの `.prefab` をResoPonへドロップすると、
`.unitypackage` に書き出さずに `.resonitepackage` へ変換できます。CLIでも指定できます。

```powershell
ResoPon.exe "D:\MyUnityProject\Assets\Avatar\Avatar.prefab" -o "D:\ConvertedAvatars"
```

所属プロジェクトの `Assets`、`Packages`、`Library/PackageCache` の `.meta` を使って
関連アセットを解決します。Prefabだけをプロジェクト外へコピーしたものは使用できません。
キャッシュは `Packages/packages-lock.json` の使用バージョンに絞ります。
ロックファイルがない場合は `PackageCache` を読み込まず、`Assets` と埋め込み `Packages` のみを使用します。
一致するキャッシュがない、または複数候補から特定できない場合は、Unityでパッケージを解決してください。
外部フォルダのローカルパッケージやシンボリックリンク先は走査対象外です。
入力アセットは変更せず、出力先の既定値はPrefabと同じフォルダです。
ResoPon 単独で `.unitypackage` や `.prefab` を変換する場合、Unity Editor のインストールは不要です。
FaceEmo で設定したアバターの `.unitypackage` は、FaceEmo がない環境でも変換できます。
パッケージにない[標準 Prefab 3点](docs/vrchat-expression-import.md#faceemo-の標準-prefab)は ResoPon が補います。
アバター固有の表情データや生成済み FX Controller はパッケージに含めてください。

#### Unity 拡張を手動でインストールする

VPM に使いたい版がない場合は、[GitHub Releases](https://github.com/orange3134/VRMtoResonitePackage/releases) でお使いの `ResoPon.exe` と同じバージョンの **Source code (zip)** を展開してください。自分でビルドした場合は、そのときのソースを使います。

Windows の Unity プロジェクトに `Assets/Editor/` を作成し、以下をコピーします。更新時は拡張と共通型をすべて `ResoPon.exe` と同じ版にそろえてください。

- [ResoPonPrefabConverter.cs](tools/unity/Editor/ResoPonPrefabConverter.cs)
- [ResoPonAvatarExporter.cs](tools/unity/Editor/ResoPonAvatarExporter.cs)
- [ResoPonMeshExporter.cs](tools/unity/Editor/ResoPonMeshExporter.cs)
- [ResoPonMaterialExporter.cs](tools/unity/Editor/ResoPonMaterialExporter.cs)
- [ResoPonPhysicsExporter.cs](tools/unity/Editor/ResoPonPhysicsExporter.cs)
- [共通型](src/ResoPon.Contracts)の `AvatarInput.cs`、`AvatarMesh.cs`、`AvatarMaterial.cs`、`AvatarPhysics.cs`、`ConversionMessage.cs`。ビルド済みの `ResoPon.Contracts.dll` を使う場合は、この 5 本を置かずに DLL だけをコピーします。
- [ResoPonLogo.png](tools/unity/Editor/ResoPonLogo.png)（ロゴ制作 YOUR さん）

#### Unityの右クリックメニューから変換する

VRChat SDK を導入したプロジェクトに、Unity 拡張を [VPM](#unity-拡張を-vpm-でインストールする) または[手動](#unity-拡張を手動でインストールする)でインストールします。
Prefab とシーンのどちらでも、変換するルートに VRChat Avatar Descriptor を設定してください。

1. 変換するアバターを右クリックし、**ResoPonで変換** を選びます。
   - **Hierarchy** では、シーン上の Avatar Descriptor が付いた GameObject を選びます。保存前の変更も反映されます。
   - **Project** では、`Assets` 内の `.prefab` を選びます。
2. **ResoPon 変換** ウィンドウの **GameObject** 欄で対象を確認します。別の GameObject や Prefab をドラッグして変更できます。
   - 欄の右側で **日本語** と **English** を切り替えられます。表示言語はその場で保存され、次にスタンドアロン版を起動したときにも反映されます。入力中の変換オプションはそのまま残ります。
3. 必要に応じて **変換オプション** を展開します。スタンドアロン版で保存した出力先も初期値になります。出力先を空欄にすると、シーンの場合はプロジェクト直下の `ResoPon/`、Prefab の場合は Prefab と同じフォルダに出力します。
4. **変換開始** を押します。初回は対応する `ResoPon.exe` を選びます。別の版に切り替える場合は、**変換オプション** の **ResoPon.exe** 欄から選び直せます。Unity は変換に成功した EXE の場所を記憶します。変換開始時に[共通の設定](docs/avatar-conversion.md#入力形式別のオプション対応)を保存し、工程と経過時間を表示します。半透明マテリアルの手動選択を有効にすると、対象がある場合に ResoPon の選択画面が開きます。
5. 「変換が完了しました」と表示されたら、**クリップボードにコピー** で生成された `.resonitepackage` のフルパスをコピーできます。**エクスプローラーで表示** でファイルの場所を開けます。失敗した場合は同じウィンドウに理由が表示されます。変換ログがある場合は **ログを開く** で確認できます。

**アバター保護を無効化** と **アバターセットアップを省略** は今回限りです。セットアップを省略すると、アバター保護や表情も付きません。必須のヒューマノイドボーンが足りない場合も保護を設定できないため、完了画面に警告が出ます。**作業ファイルを残す** を有効にすると、終了後に **Unity 作業フォルダを開く** で `avatar.json` などを確認できます。

CLI では `ResoPon.exe --use-settings avatar.prefab` で保存済みのアバター設定、Resonite フォルダ、タイムアウトを読み込めます。出力先や作業ファイルの保持は個別に指定します。

**NDMF が入っている場合**は、どちらのメニューでも変換用の複製に Manual Bake を自動実行し、Modular Avatar などの処理後の状態を ResoPon に渡します。事前の手動 Bake は不要です。Bake に失敗した場合は変換を中止します。NDMF のエラーレポートと Unity Console を確認してください。

NDMF は処理中にプロジェクトの変更済みアセットを保存することがあります。シーンが参照する未保存の Mesh、Material、Texture2D は複製して処理します。安全に複製できない参照がある場合は、表示されたアセットを保存してから再実行してください。

NDMF がない場合は、保存済み Prefab または編集中の GameObject から直接読み取ります。どちらの場合も一時 Prefab を作成しません。未保存のメッシュとマテリアルも取得できます。参照するボーンは対象の階層内に置いてください。

独自の FX Controller を使う場合は、Controller、アニメーションクリップ、Avatar Mask の変更を保存してください。未保存の変更で変換が止まった場合は、表示されたファイルを保存してから再実行してください。Animator Override Controller は未対応のため、警告を出してその Controller の表情をスキップします。

開発・回帰検証では、`python scripts/check-prefab-unity.py "D:\MyUnityProject\Assets\Avatar\Avatar.prefab"`
でUnityが解決した情報の採取とResoPon解析との比較を一括実行できます。
テストアバター一覧のPrefabをまとめて検証する場合は、同じコマンドに
`--registry .local/avatar-tests.json` を渡します。結果一覧と再比較用の `coverage.json` を保存します。
必要環境・保存先は[PrefabからのUnity参照採取](docs/unity-reference-tests.md#プロジェクト内prefabから採取と比較を一括実行する)を参照してください。

NDMFのManual Bakeなどで保存された生成Meshと、`.asset` 内の材質・テクスチャ・Animatorの
サブアセットも読み込みます。生成アセットを含むプロジェクトまたはunitypackageを指定してください。
対応形式と制限は[生成Unityアセット](docs/vrchat-conversion.md#unityで生成したネイティブアセット)を参照してください。
ResoPon 単独での変換では Modular Avatar / NDMF のビルド処理は実行しません。
アバター変換時は頭部ボーンのウェイトを使って一人称表示を生成し、
装着者の視界から頭部を隠します（`--no-avatar` 指定時を除く）。

## ビルド方法

Windows x64 用の .NET 11 SDK を使用します。

```
dotnet build src/VrmToResonitePackage -c Release
```

配布用:

```
.\publish.ps1
```

Resonite DLLの参照解決には、ビルド時に `ResonitePath` プロパティ
（または環境変数 `RESONITE_PATH`）を使います。標準のSteamパス以外に
インストールしている場合:

```
dotnet build src/VrmToResonitePackage -c Release -p:ResonitePath="D:\Games\Resonite"
```

### UIの言語を追加する

UIの翻訳は `src/VrmToResonitePackage/Application/Desktop/Locales/` に言語ごとのJSONファイルとして分離されています。
新しい言語を追加するには、`en.json` をコピーして一意なBCP 47言語コード（例: `fr`、`pt-BR`）、
その言語での表示名、各文字列の翻訳を記述してください。追加したファイルはビルド時に自動で埋め込まれ、
設定画面の言語一覧に表示されます。翻訳がないキーは英語で表示されます。

## 互換性ワークアラウンド

Resonite（FrooxEngine）のインポーターには特定のVRMでクラッシュする既知の問題があり、
変換前にGLBを自動修正して回避しています：

- **モーフターゲット名の欠落**（旧UniVRM/UniGLTF-1.28等）: ターゲット名がprimitive側の
  extrasにしかないとAssimpが読めず全シェイプ名が空になり、FrooxEngineの重複名チェックが
  空名を素通しして「BlendShape with given key already exists」でクラッシュ
  → mesh.extras.targetNamesへ昇格・補完
- **プリミティブ間のモーフ属性不一致**（メッシュ結合ツール使用モデル等）: 同一メッシュ内の
  プリミティブ間でモーフターゲットのNORMAL有無が混在するとマージ処理が範囲外アクセスで
  クラッシュ → 不一致ターゲットからNORMAL/TANGENTを除去して整合させる
- **インポートのハング**: インポートコルーチンが例外で死ぬと完了通知が来ないため、
  タイムアウト（`--import-timeout`、既定300秒）で検出して次のファイルへ進む

## 仕組み

1. VRM（= glTFバイナリ）のJSONチャンクを自前でパースし、humanoid/expressions/
   springBones/MToonなどのVRM固有データを抽出
2. FrooxEngineを `StandaloneFrooxEngineRunner` でヘッドレス起動し、一時ワールドを作成
3. `.vrm` を `.glb` としてResonite標準の `ModelImporter`（XiexeToonプリセット）でインポート
4. VRMデータを使ってアバターセットアップ（ゲーム内AvatarCreatorの処理をヘッドレスで再現）
5. `Slot.SaveObject` + `PackageCreator.BuildPackage` で `.resonitepackage` を出力

## データの保存場所

このツールはエンジン起動時に`-DataPath`/`-CachePath`相当の指定を行い、
エンジンのデータを専用フォルダ `%LOCALAPPDATA%\ResoPon\` 配下に生成します：

- `Data\` — エンジンのLocalDB（アセットキャッシュ）。破損時は自動でリセットされます
- `Cache\` — エンジンのキャッシュ

変換ログは `ResoPon.exe` と同じフォルダの `Logs/convert_*.log` に出力します。
GUIでは設定画面下部、または変換失敗時の「ログフォルダを開く」ボタンから開けます。

**Resonite本体のデータフォルダには一切触れません**（プレイ環境に影響しません）。
自動リセット処理にも、このフォルダ外では動作しないガードが入っています。
ツールの動作がおかしくなった場合は`%LOCALAPPDATA%\ResoPon`を
丸ごと削除しても安全です。

## 制限事項

表情メニュー、機種別ジェスチャー、キーボード、外部 Dynamic Impulse の設定方法は
[表情システム](docs/expression-system.md)を参照してください。対応する VRChat Animator の範囲と、
自動変換できない設定の手動割り当て方法も記載しています。

「表情メニューを生成しない」（CLI: `--no-expression-menu`）は、VRM・unitypackage共通で
表情メニューだけを省略します。ハンドサイン・キーボード・外部APIによる表情操作や、口パク・瞬きは引き続き利用できます。

- MToon/liltoonの完全再現はできません（ResoniteのXiexeToonへの近似マッピング）
- VRMの表情（happy/angry等）のフェイストラッキング連動は`--face-tracking`指定時のみ、
  かつ名前ヒューリスティクスによる割り当てです
- VRM 1.0のコンストレイント（VRMC_node_constraint）は未対応

## ライセンス

本アプリは [MIT License](LICENSE) で公開しています。
外部由来の処理・素材の著作権表示と許諾文は [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) を参照してください。
