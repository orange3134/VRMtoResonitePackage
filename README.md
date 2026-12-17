# ResoPon

ResoPon は VRM（0.x / 1.0）と VRChat アバターを Resonite 用の `.resonitepackage` に変換する Windows アプリです。
リグ、視点、まばたき、口パク、揺れものを自動で設定します。

[ダウンロード](https://github.com/orange3134/VRMtoResonitePackage/releases) ・ [画像付きガイド](docs/user-guide/ja.md) ・ [English guide](docs/user-guide/en.md)

## 必要環境

- Windows x64 と .NET 11 Desktop Runtime（x64）
- .NET 11 対応版の Resonite（2026.11.25.87 で動作確認）

## 使い方

1. [Resonite](https://store.steampowered.com/app/2519830/Resonite/?l=japanese) をインストールして一度起動します。
2. `ResoPon.exe` を起動し、`.vrm`、`.unitypackage`、または Unity プロジェクト内の `.prefab` を画面にドロップします。
3. Resonite でワールドに入り、生成された `.resonitepackage` を Resonite の画面にドラッグします。既定の出力先は入力ファイルと同じフォルダです。

この手順では Unity Editor は不要です。シーン上のアバターを変換する場合や、Modular Avatar の処理を反映する場合は、[Unity 拡張](docs/unity-extension.md)を使います。

- [Resonite のパス指定、CLI、変換の制限、ログの場所](docs/standalone.md)
- [表情メニュー、ハンドサイン、キーボードの操作](docs/expression-system.md#操作)

## ビルド方法

Windows x64 用の .NET 11 SDK をインストールし、リポジトリ直下で PowerShell から実行します。

```powershell
.\publish.ps1
```

配布用の単一ファイル EXE が `publish\ResoPon.exe` に生成されます。
Resonite が Steam の標準フォルダ以外にある場合は、`.\publish.ps1 -ResonitePath "D:\Games\Resonite"` のようにインストール先を指定します。

[開発用ビルド](docs/README.md#ビルドと-ui-の翻訳) ・ [配布手順](RELEASE.md)

## ライセンス

[MIT License](LICENSE) ・ [外部コード・素材の著作権表示と許諾文](THIRD-PARTY-NOTICES.md)
