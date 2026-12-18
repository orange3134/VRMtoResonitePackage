# ResoPon

ResoPon は VRM と VRChat アバターを Resonite 用の `.resonitepackage` に変換する Windows アプリです。

## 必要環境

- [Resonite](https://store.steampowered.com/app/2519830/Resonite/?l=japanese)
- .NET 11 Desktop Runtime（x64）

## 使い方

[画像付きガイド](docs/user-guide/ja.md) ・ [English guide](docs/user-guide/en.md)

初めて変換する前に、Resonite を一度起動してください。

### アプリ版

[アプリ版をダウンロード](https://github.com/orange3134/VRMtoResonitePackage/releases)

Unity Editor は不要です。

1. `ResoPon.exe` を起動し、`.vrm` または `.unitypackage` を画面にドロップします。
2. `.unitypackage` に複数のアバターがある場合は、変換するアバターを選びます。
3. 既定では、入力ファイルと同じフォルダに `.resonitepackage` が出力されます。

### Unity 拡張版

[Unity 拡張版の導入](docs/unity-extension.md)

シーン上の VRChat アバターや Prefab を変換できます。NDMF を導入している場合は、Modular Avatar などの処理も反映されます。

1. [ピピピ技研の VPM 配布ページ](https://vpm.pipipigiken.jp/)を開き、[ALCOM または VCC](docs/unity-extension.md#unity-拡張を-vpm-でインストールする) でプロジェクトに ResoPon を追加します。
2. Unity でアバターを右クリックし、**ResoPon** を選びます。
3. **GameObject** 欄で対象を確認し、**変換開始** を押します。
4. 完了後に **エクスプローラーで表示** を押すと、 `.resonitepackage` のある出力先が開きます。

### Resonite に取り込む

Resonite でワールドを開き、生成された `.resonitepackage` を Resonite の画面にドラッグします。

ResoPon が追加するアバター階層、ProtoFlux、表情メニューの固定文言について、生成 AI の利用内容を[AI タグ](docs/avatar-conversion.md#変換結果の生成-ai-タグ)に記録します。
Resonite のインスペクターでアバタールートの `AI_GeneratedContent` を開くと、`Source` に要約、`UsageDetails` に分類と英語・日本語の説明があります。
入力モデルや画像の制作経緯は自動判定しません。Resonite の公式チャンネルに公開する前に、入力素材についても分かっている AI 利用を開示してください。

[変換の設定と注意点](docs/standalone.md) ・ [表情の操作](docs/expression-system.md#操作)

## 開発環境

| 作業 | 必要な環境 |
|---|---|
| [アプリのビルド](docs/README.md#ビルド方法)（C#・WPF） | Windows x64、.NET 11 SDK、.NET 11 対応版の Resonite |
| [Unity 拡張の動作確認](tests/README.md#unity-拡張の入力を検証する) | Unity 2022.3、VRChat SDK - Avatars 3.0.0 以上 |
| [変換処理のテスト](tests/README.md#resonite-の-dll-を使って変換処理を検証する) | アプリのビルド環境に加えて Git、PowerShell |
| [比較ツールのテスト](tests/README.md#合成データで比較ツールを検証する) | Python 3.11 以上 |

## ライセンス

本アプリは [MIT License](LICENSE) で公開しています。
外部由来の処理・素材の著作権表示と許諾文は [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) を参照してください。
