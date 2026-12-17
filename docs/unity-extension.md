# Unity 拡張で VRChat アバターを変換する

Windows の Unity プロジェクトに VRChat SDK を導入し、変換する Prefab またはシーン内の GameObject のルートに VRChat Avatar Descriptor を設定します。ResoPon の動作に必要な環境は[プロジェクト README](../README.md#必要環境)を参照してください。

## Unity 拡張を VPM でインストールする

VPM で導入・更新すると、拡張と同じ版の `ResoPon.exe` が `Packages/jp.pipipigiken.resopon/Tools~/ResoPon.exe` に配置されます。拡張はこの EXE を起動します。`1.0.0-alpha.1` など EXE が含まれない旧版を使っている場合は、ALCOM または VCC で EXE 同梱版に更新してください。

手動導入から切り替える場合は、先に `Assets/Editor/` から[手動導入時にコピーしたファイル](#unity-拡張を手動でインストールする)を取り除いてください。

### ALCOM を使う場合

1. プレリリースを使う場合は、**設定** の **VPMパッケージ** で **プレリリース版のパッケージを表示する** をオンにします。
2. **パッケージ＆テンプレート** → **VPMリポジトリを追加** を開き、`https://vpm.pipipigiken.jp/vpm.json` を入力して **VPMリポジトリを追加** を押します。
3. **pipipigiken Packages** に **ResoPon** があることを確認し、**VPMリポジトリを追加** を押します。
4. **プロジェクト** で対象プロジェクトの **管理** を開きます。
5. `ResoPon` を検索し、**＋** を押して **適用** を選びます。

### VRChat Creator Companion（VCC）を使う場合

1. プレリリースを使う場合は、**Settings** → **Packages** で **Show Pre-Release Packages** をオンにします。
2. [ピピピ技研の VPM 配布ページ](https://vpm.pipipigiken.jp/)で **VCCに追加する** を押し、VCC でリポジトリの追加を承認します。
3. **Projects** で対象プロジェクトの **Manage Project** を開きます。
4. `ResoPon` を検索し、**＋** を押します。

## Unity 拡張を手動でインストールする

VPM に使いたい版がない場合は、`ResoPon.exe` と同じ版の **Source code (zip)** を展開します。自分でビルドした場合は、そのときのソースを使います。[GitHub Releases](https://github.com/orange3134/VRMtoResonitePackage/releases)

プロジェクト内に `UserSettings/ResoPon/` を作り、`ResoPon.exe` を置きます。次のファイルを `Assets/Editor/` にコピーします。更新時は拡張と共通型をすべて EXE と同じ版にそろえてください。

- [ResoPonPrefabConverter.cs](../tools/unity/Editor/ResoPonPrefabConverter.cs)
- [ResoPonAvatarExporter.cs](../tools/unity/Editor/ResoPonAvatarExporter.cs)
- [ResoPonMeshExporter.cs](../tools/unity/Editor/ResoPonMeshExporter.cs)
- [ResoPonMaterialExporter.cs](../tools/unity/Editor/ResoPonMaterialExporter.cs)
- [ResoPonPhysicsExporter.cs](../tools/unity/Editor/ResoPonPhysicsExporter.cs)
- [共通型](../src/ResoPon.Contracts)の `AvatarInput.cs`、`AvatarMesh.cs`、`AvatarMaterial.cs`、`AvatarPhysics.cs`、`ConversionMessage.cs`。ビルド済みの `ResoPon.Contracts.dll` を使う場合は、この 5 本の代わりに DLL をコピーします。
- [ResoPonLogo.png](../tools/unity/Editor/ResoPonLogo.png)（ロゴ制作 YOUR さん）

## Unityのメニューから変換する

1. **Hierarchy** でシーン上のアバター、または **Project** で `Assets` 内の Prefab を右クリックし、**ResoPon** を選びます。対象を選択する前に開く場合は **Tools → ResoPon** を選びます。
2. **ResoPon** タブの **GameObject** 欄で対象を確認します。欄にドラッグするか、別のアバターを右クリックして **ResoPon** を選ぶと、入力中の設定を保ったまま対象を切り替えられます。
3. 必要に応じて **変換オプション** を展開します。スタンドアロン版で保存した設定が初期値です。出力先が空欄の場合、シーンからの出力はプロジェクト直下の `ResoPon/`、Prefab からの出力は Prefab と同じフォルダに保存します。
4. **変換開始** を押します。Unity は共有の変換オプションを保存し、工程と経過時間を表示します。半透明マテリアルの手動選択を有効にすると、対象がある場合に選択画面が開きます。[入力形式別のオプション対応](avatar-conversion.md#入力形式別のオプション対応)
5. 完了したら **エクスプローラーで表示** で出力先を開くか、**クリップボードにコピー** で `.resonitepackage` のフルパスをコピーします。続けて変換するには **変換設定に戻る** を押します。

**変換オプション** の選び方や、変換したアバターを Resonite に取り込む操作はユーザーガイドを参照してください。[日本語ガイド](user-guide/ja.md) / [English guide](user-guide/en.md)

### 設定と変換結果を確認する

- **ResoPon** タブは、別の Unity タブの横にドラッグしてドッキングできます。**GameObject** 欄の右側で切り替えた表示言語はその場で保存され、次にスタンドアロン版を起動すると反映されます。
- **アバター保護を無効化** と **アバターセットアップを省略** は今回の変換にだけ適用します。セットアップを省略すると、保護や表情も省きます。必須のヒューマノイドボーンが不足して保護を付けられない場合は、完了画面に警告が出ます。
- 失敗の理由は同じタブに表示します。変換ログがあれば **ログを開く** で確認できます。**作業ファイルを残す** を選んだ場合は、終了後に **Unity 作業フォルダを開く** で `avatar.json` などを確認できます。

### NDMF と未保存の変更

NDMF を導入したプロジェクトでは、ResoPon が変換開始時にアバターの複製へ Manual Bake を実行します。Modular Avatar などの処理結果が変換に反映されます。Bake に失敗すると変換を中止します。NDMF のエラーレポートと Unity Console を確認してください。

NDMF はプロジェクトの変更済みアセットを保存することがあります。シーンが参照する未保存の Mesh、Material、Texture2D は複製して処理します。複製できない参照がある場合は、表示されたアセットを保存してから再実行してください。

NDMF がなければ、保存済み Prefab または編集中の GameObject から直接読み取ります。いずれの経路でも一時 Prefab の作成は不要です。シーンの未保存のメッシュやマテリアルも読み取れます。参照するボーンは変換対象の階層内に置いてください。

独自の FX Controller を使う場合は、Controller、アニメーションクリップ、Avatar Mask の変更を保存してください。未保存の変更で変換が止まった場合は、表示されたファイルを保存してから再実行してください。Animator Override Controller を使っている場合は、警告を出してその Controller の表情をスキップします。
