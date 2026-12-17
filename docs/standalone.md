# スタンドアロン版の設定と変換

基本操作は[画像付きガイド](user-guide/ja.md)を参照してください。
アプリ右上の **？** からも日英のガイド、配布先、Resonite、不具合報告先、ライセンス表記を開けます。

## Resonite の場所を指定する

自動検出できない場合は、設定の **Resoniteフォルダ** でインストール先を選びます。
[Unity 拡張](unity-extension.md)と `--use-settings` を指定した CLI もこの設定を使います。

- CLI で今回だけ別の場所を使うには、`--resonite-path "D:\Games\Resonite"` のように指定します。
- ファイルや環境変数で指定する場合は、環境変数 `RESONITE_PATH` を設定するか、`ResoPon.exe` と同じフォルダの `resonite-path.txt` にパスを 1 行で書きます。

## VRChat アバターを変換する

### Unity プロジェクト内の Prefab

`Assets` 内の `.prefab` をプロジェクトに置いたまま ResoPon にドロップします。
`.unitypackage` への書き出しは不要です。元のアセットは変更しません。

ResoPon は次の場所の `.meta` から関連アセットを探します。Prefab だけをプロジェクト外にコピーしても変換できません。

- `Assets` とプロジェクトに埋め込んだ `Packages`
- `Library/PackageCache` のうち、`Packages/packages-lock.json` で使用する版を特定できるパッケージ

ロックファイルがない場合はキャッシュを読みません。キャッシュがない場合や候補を絞れない場合は、Unity でパッケージを解決してください。
プロジェクト外のローカルパッケージやシンボリックリンク先は走査しません。

### Modular Avatar と FaceEmo

- スタンドアロン版は Modular Avatar や NDMF のビルド処理を実行しません。[Unity 拡張](unity-extension.md)を使うか、Manual Bake 後のメッシュや材質などの[生成アセット](vrchat-conversion.md#unityで生成したネイティブアセット)を含むプロジェクトまたは `.unitypackage` を指定してください。
- FaceEmo をインストールしていなくても、FaceEmo で設定したアバターの `.unitypackage` を変換できます。ResoPon が補うのは[標準 Prefab 3 点](vrchat-expression-import.md#faceemo-の標準-prefab)です。アバター固有の表情データと生成済み FX Controller はパッケージに含めてください。

## CLI で変換する

PowerShell で `ResoPon.exe` のあるフォルダを開き、入力と出力先を手元のパスに置き換えて実行します。
`.vrm` と `.unitypackage` も同じ形式で指定できます。

```powershell
.\ResoPon.exe --use-settings "D:\MyUnityProject\Assets\Avatar\Avatar.prefab" -o "D:\ConvertedAvatars"
```

`--use-settings` は保存済みのアバター設定、Resonite フォルダ、タイムアウトを読み込みます。
出力先と作業ファイルの保持は別途指定します。引数は保存済みの設定より優先されます。

| オプション | 動作 |
|---|---|
| `--import-timeout <秒数>` | モデルごとの読み込みを待つ時間を指定します。既定は 300 秒です。時間を超えた入力は失敗として次のファイルに進みます。 |
| `--no-expression-menu` | 表情メニューだけを省きます。ハンドサイン、キーボード、外部 API、口パク、まばたきは使えます。 |
| `--face-tracking` | フェイストラッキング用のドライバーを生成します。シェイプキーの名前によっては表情が意図どおりに動かない場合があります。 |
| `--no-avatar` | モデルのみを変換します。アバター保護、表情、一人称視点で頭部を隠す処理も省きます。 |

その他の引数は `.\ResoPon.exe --help` か[入力形式別のオプション一覧](avatar-conversion.md#入力形式別のオプション対応)で確認できます。

## 変換の制限とアバター保護

- MToon と lilToon は XiexeToon で近い見た目に変換します。元の色や質感と異なる場合があります。
- VRM 1.0 のコンストレイント（`VRMC_node_constraint`）には対応していません。
- アバターのセットアップが完了すると、既定で `SimpleAvatarProtection` が付きます。必須のヒューマノイドボーンが不足していると保護は付きません。**アバター保護を付けない** の選択は保存されないため、保護を外す場合は起動ごとに選択します。

## ログとデータの保存場所

変換ログのファイル名は `convert_*.log` です。

| 変換方法 | 保存先 | 開き方 |
|---|---|---|
| スタンドアロン版 | `ResoPon.exe` と同じフォルダの `Logs\` | 設定画面下部か変換失敗画面で **ログフォルダを開く** |
| Unity 拡張 | プロジェクト内の `UserSettings/ResoPon/Logs/` | 変換失敗時に **ログを開く** |

ResoPon は Resonite 本体とは別に、`%LOCALAPPDATA%\ResoPon\` にエンジン用のデータを保存します。
実行ごとに `Data-<GUID>` を作り、次回起動時に使用済みのフォルダを削除します。`Cache\` は次回も使います。
削除対象の判定は [LocalDB の管理](headless-engine.md#localdb)を参照してください。

## 更新する

日付形式の旧バージョンから移行する場合は、初回のみ [GitHub Releases](https://github.com/orange3134/VRMtoResonitePackage/releases) から `ResoPon.exe` をダウンロードして置き換えます。
配布版は起動時に最新版を確認します。更新を承認すると、ダウンロード、実行ファイルの差し替え、再起動を行います。
自動確認を止めるには、設定の **起動時にアップデートを確認する** をオフにします。
