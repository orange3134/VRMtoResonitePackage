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

ファイルの変換に Unity Editor は不要です。シーン上のアバターを変換する場合や、Modular Avatar の処理を反映する場合は、[Unity 拡張](docs/unity-extension.md)を使います。

[変換の設定と注意点](docs/standalone.md) ・ [表情の操作](docs/expression-system.md#操作)
