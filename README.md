# ResoPon

ResoPon は VRM（0.x / 1.0）と VRChat アバターを Resonite 用の `.resonitepackage` に変換する Windows アプリです。
リグ、視点、まばたき、口パク、揺れものを自動で設定します。

[アプリ版をダウンロード](https://github.com/orange3134/VRMtoResonitePackage/releases) ・ [Unity 拡張版の導入](docs/unity-extension.md) ・ [画像付きガイド](docs/user-guide/ja.md) ・ [English guide](docs/user-guide/en.md)

## 必要環境

- Windows x64 と .NET 11 Desktop Runtime（x64）
- .NET 11 対応版の [Resonite](https://store.steampowered.com/app/2519830/Resonite/?l=japanese)（2026.11.25.87 で動作確認）

## 使い方

初めて変換する前に、Resonite を一度起動してください。

### アプリ版

Unity Editor は不要です。既定の出力先は入力ファイルと同じフォルダです。

1. `ResoPon.exe` を起動し、`.vrm`、`.unitypackage`、または Unity プロジェクト内の `.prefab` を画面にドロップします。
2. `.unitypackage` に複数のアバターがある場合は、変換するアバターを選びます。

### Unity 拡張版

シーン上の VRChat アバターや Prefab を変換できます。NDMF を導入している場合は、Modular Avatar などの処理も反映されます。

1. [ピピピ技研の VPM 配布ページ](https://vpm.pipipigiken.jp/)を開き、[ALCOM または VCC](docs/unity-extension.md#unity-拡張を-vpm-でインストールする) で VRChat SDK 導入済みのプロジェクトに ResoPon を追加します。変換対象のルートに VRChat Avatar Descriptor を設定します。
2. Unity の **Hierarchy** でアバターのルート、または **Project** で Prefab を右クリックし、**ResoPon** を選びます。
3. **GameObject** 欄で対象を確認し、**変換開始** を押します。完了後に **エクスプローラーで表示** を押すと、出力先が開きます。

### Resonite に取り込む（両版共通）

Resonite でワールドに入り、生成された `.resonitepackage` を Resonite の画面にドラッグします。

[変換の設定と注意点](docs/standalone.md) ・ [表情の操作](docs/expression-system.md#操作)

## 開発環境

| 作業 | 必要な環境 |
|---|---|
| [アプリのビルド](docs/README.md#ビルド方法)（C#・WPF） | Windows x64、.NET 11 SDK、.NET 11 対応版の Resonite |
| [Unity 拡張の動作確認](tests/README.md#unity-拡張の入力を検証する) | Unity 2022.3、VRChat SDK - Avatars 3.0.0 以上 |
| [変換処理のテスト](tests/README.md#resonite-の-dll-を使って変換処理を検証する) | アプリのビルド環境に加えて Git、PowerShell |
| [比較ツールのテスト](tests/README.md#合成データで比較ツールを検証する) | Python 3.11 以上 |
