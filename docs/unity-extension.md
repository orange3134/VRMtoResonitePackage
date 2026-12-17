# Unity 拡張で VRChat アバターを変換する

Windows の Unity プロジェクトに VRChat SDK を導入し、変換する Prefab またはシーン内の GameObject のルートに VRChat Avatar Descriptor を設定します。ResoPon の動作に必要な環境は[プロジェクト README](../README.md#必要環境)を参照してください。

## Unity 拡張を VPM でインストールする

VPM 版には拡張と同じ版の `ResoPon.exe` が含まれます。EXE を含まない旧版（`1.0.0-alpha.1` など）を使っている場合は、ALCOM または VCC で更新してください。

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

VPM に使いたい版がない場合は、[GitHub Releases](https://github.com/orange3134/VRMtoResonitePackage/releases) から `ResoPon.exe` と同じ版の **Source code (zip)** をダウンロードして展開します。自分でビルドした場合は、そのときのソースを使います。

プロジェクト内に `UserSettings/ResoPon/` を作り、`ResoPon.exe` を置きます。次のファイルを `Assets/Editor/` にコピーします。更新時は拡張と共通型をすべて EXE と同じ版にそろえてください。

- [ResoPonPrefabConverter.cs](../tools/unity/Editor/ResoPonPrefabConverter.cs)
- [ResoPonAvatarExporter.cs](../tools/unity/Editor/ResoPonAvatarExporter.cs)
- [ResoPonMeshExporter.cs](../tools/unity/Editor/ResoPonMeshExporter.cs)
- [ResoPonMaterialExporter.cs](../tools/unity/Editor/ResoPonMaterialExporter.cs)
- [ResoPonPhysicsExporter.cs](../tools/unity/Editor/ResoPonPhysicsExporter.cs)
- [共通型](../src/ResoPon.Contracts)の `AvatarInput.cs`、`AvatarMesh.cs`、`AvatarMaterial.cs`、`AvatarPhysics.cs`、`ConversionMessage.cs`。ビルド済みの `ResoPon.Contracts.dll` を使う場合は、この 5 本の代わりに DLL をコピーします。
- [ResoPonLogo.png](../tools/unity/Editor/ResoPonLogo.png)（ロゴ制作 YOUR さん）

## Unityのメニューから変換する

1. **Hierarchy** でアバターのルート、または **Project** で `Assets` 内の Prefab を右クリックし、**ResoPon** を選びます。
2. **GameObject** 欄で対象を確認し、**変換開始** を押します。
3. 完了後に **エクスプローラーで表示** を押します。**クリップボードにコピー** で出力ファイルのフルパスを取得できます。続けて変換するには **変換設定に戻る** を押します。

設定と取り込みの手順は[日本語ガイド](user-guide/ja.md#unity-拡張版)・[English guide](user-guide/en.md#unity-extension)を参照してください。

### 変換オプション

- **GameObject** 欄の右で表示言語を切り替えると、その場で保存され、次回のアプリ起動時にも反映されます。変換オプションは **変換開始** を押したときに保存されます。
- 視点のオフセットは空欄で自動調整します。Near Clip の既定値は 0.075 m で、0 にすると無効になります。メッシュの読み込みタイムアウトは既定で 300 秒です。[入力形式別の設定一覧](avatar-conversion.md#入力形式別のオプション対応)
- **作業ファイルを残す** を選ぶと、変換後に **Unity 作業フォルダを開く** で `avatar.json` とメッシュを確認できます。

### NDMF と未保存の変更

NDMF を導入している場合は、アバターの複製に Manual Bake を実行します。処理中にプロジェクトの変更済みアセットが保存されることがあります。Bake に失敗すると変換を中止します。NDMF のエラーレポートと Unity Console を確認してください。

- 未保存の Mesh、Material、Texture2D を複製できない場合は、表示されたアセットを保存してから再実行してください。
- 参照するボーンは変換対象の階層内に置いてください。
- 独自の FX Controller を使う場合は、Controller、アニメーションクリップ、Avatar Mask の変更を保存してください。Animator Override Controller の表情はスキップされます。
