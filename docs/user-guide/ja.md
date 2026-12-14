# ResoPon アバターを一発でResoniteにアップロード！

アバターを超簡単にResoniteにアップロードできるツールです。

VRChat向けアバターのUnitypackageとPrefab、またはVRMに対応！（VRoidじゃなくても使えます！）

[The English documentation is available here.](en.md)

このガイドは現行の操作に合わせています。表情画面はトラスで撮影しています。その他の画像は初期版のため、現在の画面と項目名・配置が異なる場合があります。

![BoothImageResoPon.png](assets/hero.png)

## ✨️準備

[Resonite](https://store.steampowered.com/app/2519830/Resonite/?l=japanese)をインストールし、一度は起動しておいてください。

[Booth](https://orange3134.booth.pm/items/8515694)または[GitHub Releases](https://github.com/orange3134/VRMtoResonitePackage/releases)からResoPonをダウンロードしてください。

Resoniteが自動検出されない場合は、ResoPonの歯車アイコンから「Resoniteフォルダ」を指定してください。
Unity の右クリックメニューも保存した「Resoniteフォルダ」を使います。

## 🔰使ってみる

ResoPon.exeを起動してください。

![image.png](assets/start.png)

（初回起動時にネットワークの許可を求められる場合があります。変換中にResoniteのエンジンを起動するためです。）

ResoPonの画面にアップロードしたいアバターファイル（Unitypackage、Prefab、VRMに対応）をドラッグしてください。

- VRMは0.x / 1.0に対応しています。
- `.unitypackage` に複数のアバターがある場合は、変換する対象を選んでください。
- ResoPon 単独で `.unitypackage` や `.prefab` を変換する場合、Unity Editor のインストールは不要です。`.prefab` は関連アセットと必要なパッケージがそろった元の Unity プロジェクト内で指定してください。Modular Avatar / NDMF のビルド処理は実行しません。

変換が始まります。所要時間はアバターの複雑さやPCによって異なります。
出力される `.resonitepackage` は、初期設定では入力ファイルと同じフォルダに保存されます。変更する場合は歯車アイコンから「出力先フォルダ」を指定してください。

![image.png](assets/converting.png)

変換完了したら、Resoniteを起動してワールドに入り、画面上のアイコンをResoniteの画面にドラッグしてください。

![image.png](assets/import-to-resonite.png)

Windows の Unity では、[GitHub Releases](https://github.com/orange3134/VRMtoResonitePackage/releases) から `ResoPon.exe` と同じバージョンの **Source code (zip)** を展開します。自分でビルドした場合は、そのときのソースを使います。[右クリックメニューの導入手順](https://github.com/orange3134/VRMtoResonitePackage/blob/main/README.md#unityの右クリックメニューから変換する)にあるスクリプト 5 本、ロゴ、共通型（`ConversionMessage.cs` を含む C# ファイル 5 本または `ResoPon.Contracts.dll`）を `Assets/Editor/` にコピーし、更新時も EXE と版をそろえてください。

VRChat SDK を導入し、Prefab でもシーンでも変換対象のルートに VRChat Avatar Descriptor を設定してください。

シーンで編集中のアバターは Hierarchy で Avatar Descriptor が付いた GameObject を右クリックし、**ResoPonで変換** を選びます。Prefab を作成せずに変換でき、プロジェクト直下の `ResoPon/` に出力されます。未保存のメッシュとマテリアルも反映されます。ボーンは選択した階層内に置いてください。独自の FX Controller は事前に保存してください。Animator Override Controller の表情はスキップされます。

Project で保存済みの Prefab からも同じメニューを開けます。**GameObject** 欄で対象を変更できます。開始時の対象が Prefab なら、出力先は Prefab と同じフォルダです。

**変換オプション** を展開すると、フェイストラッキング、表情メニュー、原寸維持、視点の前後・上下、Near Clip を確認できます。ウィンドウを開いた時点で保存設定があれば、初期値に反映します。視点の欄を空にすると自動調整します。Near Clip の既定値は 0.075 m で、0 にすると無効になります。

保護を付けずに出力する場合は **アバター保護を無効化** にチェックを入れます。この選択は今回限りです。ウィンドウを開くたびに保護は有効に戻ります。

**変換開始** を押します。初回は `ResoPon.exe` を選びます。変換開始時に上の6項目を保存します。オプションを折りたたんでも入力内容は残ります。保存した値は次に開く変換ウィンドウとスタンドアロン版の初期値になります。変換を開始せずに閉じた場合は保存しません。

NDMF を導入したプロジェクトでは、変換開始時にアバターの複製に Manual Bake を自動実行し、Modular Avatar などの処理結果を変換します。Bake に失敗した場合は、NDMF のエラーレポートと Unity Console を確認してください。NDMF がない場合はそのまま変換します。

Unity 拡張は常にアバターセットアップを行い、変換後に一時ファイルを削除します。

**ResoPon 変換** ウィンドウで工程と経過時間を確認できます。失敗時に変換ログがある場合は **ログを開く** で確認できます。完了したら **エクスプローラーで表示** を押し、生成された `.resonitepackage` を Resonite にドラッグします。

アバターが出てきました！

![image.png](assets/imported-avatar.png)

アバターをクリックして「アバターを着る」

![image.png](assets/equip-avatar.png)

うまく着られました！ インベントリを開いて「現在のアバターを保存」しておきましょう。

![Resoniteで装着したトラス](assets/equipped-avatar.png)

![image.png](assets/save-avatar.png)

お気に入りのアバターでResoniteをお楽しみください！

## ☺️表情を変える

アバターを着た状態でコンテキストメニューを開いてください。
（Quest：B/Yボタン　Index：Bボタン　デスクトップ：マウスホイールボタン）

`Expressions` → `Select expression` を押してください。

![ExpressionsメニューのSelect expression・Hand gestures・Reset](assets/expression-menu.png)

変えたい表情を押してください。表情が9個以上ある場合は `Group 1`、`Group 2` などから選びます。
選んだ表情は保持されます。同じ表情をもう一度押すか、`Expressions` の `Reset` で解除できます。
以下はトラスの `Group 1` の例です。表情の名前・数はアバターによって異なります。

![トラスのGroup 1に並ぶ表情一覧](assets/select-expression.png)

### キーボードで操作する

`Shift + テンキー0～7` が左手に設定された表情、`Ctrl + テンキー0～7` が右手に設定された表情を変更できます。

テンキーの番号は、次のハンドサインに対応します。

| 番号 | ハンドサイン |
|---|---|
| 0 | Neutral |
| 1 | Fist |
| 2 | HandOpen |
| 3 | FingerPoint |
| 4 | Victory |
| 5 | RockNRoll |
| 6 | HandGun |
| 7 | ThumbsUp |

VRMの標準割り当ては、3が悲しみ、4が喜び、5が怒り、6が驚き、7がリラックスです。

## ⚠注意

ご使用になるアバター・素材の使用許諾・ライセンス情報とResoniteのTerms of Use・EULAをよくご確認の上、ルールを守ってご使用ください。

Resonite ポリシー
[https://resonite.com/policies/index.html](https://resonite.com/policies/index.html)

## ❓️Q&A

### アップロードしたアバターは自分専用になっていますか？（他人に保存されたりしませんか？）

初期設定で自分専用・他人に保存できない状態になっています。

アプリの歯車アイコンから「アバター保護を付けない」で誰でも利用できるように変更することも可能です。

### アバターを原寸サイズで使いたい（着た後スケールリセットしてもデカくならないようにしたい）

アプリの歯車アイコンから「アバターの原寸サイズを維持」をオンにして変換してください。

### アバターの一部が暗いところで光って見えます

半透明になっている（MToonのAlphaModeがTransparent）マテリアルがそのように変換されます。

XiexeToonの仕様上半透明の表示と影を受け取る処理を両立することが難しいため、半透明を優先しています。

アプリの歯車アイコンから、以下の設定をオンにすることで変換時に処理を選ぶことができます。

設定名は「半透明マテリアルの変換先を手動で選ぶ」です。VRM・UnityPackage・Prefabの対象マテリアルがある場合、変換前に材質ごとに `Alpha` / `Cutout` を選べます。
VRMは半透明MToon材質、UnityPackage・PrefabはAlphaに変換される材質が対象です。
Unity側は同名の材質を区別できるようアセットパスで表示します。初期値はAlphaで、材質ごとの選択は変換のたびに行います。

Cutoutを選べば、光らなくなります。（代わりに透明度は透明か不透明かの2値になります）

![image.png](assets/transparency-setting-ja.png)

![image.png](assets/transparency-mode-ja.png)

### 変換失敗しました/変換できたけどResonite上でうまく動きません

[Resonite Japan Discord](https://discord.gg/pvjt2BDMRG)の[ResoPonスレッド](https://discord.com/channels/1155744905604366489/1514226522813239346)に以下の内容をお知らせください。

- 変換しようとしたアバター
- どこがうまく動いていないか
- ログファイル（ResoPonと同じフォルダにある `Logs` 内にあります）

設定画面の下部、または変換失敗画面の「ログフォルダを開く」からログを確認できます。
複数の入力の一部だけが失敗した場合も、出力できたパッケージはアイコンからResoniteへドラッグできます。

### フェイストラッキング対応アバターをアップロードするには？

アプリの歯車アイコンから「フェイストラッキング用ドライバーを生成」をオンにしてください。

アバターがResoniteのフェイストラッキング要件に合ったシェイプキーを持っている必要があります。

### コンテキストメニューにExpressionsボタンがありません

歯車アイコンの「表情メニューを生成しない」がオフになっているか確認し、再変換・再インポートしてください。
取り込める顔の表情がない場合もメニューは生成されません。

「表情メニューを生成しない」はメニューだけを省略します。ハンドサイン・キーボードでの表情操作は引き続き利用できます。

## ライセンス

MIT license

## スペシャルサンクス

コントリビューター

yoshi1123\_さん

claude Fable 5ちゃん

claude Opus4.8ちゃん

ChatGPT GPT5.5ちゃん

ロゴ作成

YOURさん

テストに参加いただいたみなさま

アバター作者のみなさま
