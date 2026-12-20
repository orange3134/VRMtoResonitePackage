# ResoPon アバターを一発でResoniteにアップロード！

アバターを超簡単にResoniteにアップロードできるツールです。

VRChat向けアバターのUnitypackageとPrefab、またはVRMに対応！（VRoidじゃなくても使えます！）

[The English documentation is available here.](en.md)

このガイドは現行の操作に合わせています。表情画面はトラスで撮影しています。その他の画像は初期版のため、現在の画面と項目名・配置が異なる場合があります。

![BoothImageResoPon.png](assets/hero.png)

## ✨️準備

[Resonite](https://store.steampowered.com/app/2519830/Resonite/?l=japanese)をインストールし、一度は起動しておいてください。

アプリ版は [Booth](https://orange3134.booth.pm/items/8515694) または [GitHub Releases](https://github.com/orange3134/VRMtoResonitePackage/releases) からダウンロードします。Unity 拡張版を VPM で導入する場合はアプリも付属します。

Resoniteが自動検出されない場合は、ResoPonの歯車アイコンから「Resoniteフォルダ」を指定してください。
Unity 拡張も保存した「Resoniteフォルダ」を使います。

## 🔰使ってみる

### アプリ版

`ResoPon.exe` を起動します。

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

### Unity 拡張版

VRChat SDK を導入したプロジェクトに [ALCOM または VCC で ResoPon を追加](https://github.com/orange3134/VRMtoResonitePackage/blob/main/docs/unity-extension.md#unity-拡張を-vpm-でインストールする)します。[手動で導入する場合](https://github.com/orange3134/VRMtoResonitePackage/blob/main/docs/unity-extension.md#unity-拡張を手動でインストールする)は、拡張と EXE の版をそろえてください。

変換対象のルートに VRChat Avatar Descriptor を設定します。シーン上のアバターは Prefab にする必要がありません。未保存のメッシュとマテリアルも反映されます。
独自の FX Controller を使う場合は、Controller、クリップ、Avatar Mask の変更を保存してください。NDMF は変換中に変更済みのアセットを保存することがあります。

**変換開始** を押すとアプリ版と共通の設定が保存されます。**アバター保護を無効化** と **アバターセットアップを省略** は今回限りです。セットアップを省略すると、保護や表情は付きません。

1. **Hierarchy** でアバターのルート、または **Project** で Prefab を右クリックし、**ResoPon** を選びます。**Tools → ResoPon** から開いた場合は、**GameObject** 欄に対象をドラッグします。
2. 必要に応じて **変換オプション** を開きます。**出力先** が空欄なら、シーンの場合はプロジェクト直下の `ResoPon/`、Prefab の場合は Prefab と同じフォルダに保存します。
3. **変換開始** を押します。NDMF があればアバターの複製に Manual Bake を実行し、Modular Avatar などの処理結果を反映します。
4. 完了後に **エクスプローラーで表示** を押します。Resonite でワールドに入り、生成された `.resonitepackage` を Resonite の画面にドラッグします。

### アバターを着て保存する

![image.png](assets/imported-avatar.png)

アバターをクリックして「アバターを着る」

![image.png](assets/equip-avatar.png)

うまく着られました！ インベントリを開いて「現在のアバターを保存」しておきましょう。

![Resoniteで装着したトラス](assets/equipped-avatar.png)

![image.png](assets/save-avatar.png)

お気に入りのアバターでResoniteをお楽しみください！

## ☺️表情を変える

アバターを着ているときにコンテキストメニューを開いてください。
着る前に表情を試すには、アバターをつかんだままメニューを開きます。
（Quest：B/Yボタン　Index：Bボタン　デスクトップ：マウスホイールボタン）

`Expressions` → `Select expression` を押してください。

![ExpressionsメニューのSelect expression・Hand gestures・Reset](assets/expression-menu.png)

変えたい表情を押してください。表情が9個以上ある場合は `Group 1`、`Group 2` などから選びます。
選択中の表情と、その表情が入っているグループが緑色で表示されます。
選んだ表情は保持されます。同じ表情をもう一度押すか、`Expressions` の `Reset` で解除できます。
着る前に選んだ表情は、装着時にリセットされます。
以下はトラスの `Group 1` の例です。表情の名前・数はアバターによって異なります。

![トラスのGroup 1に並ぶ表情一覧](assets/select-expression.png)

### キーボードで操作する

キーボードとハンドサインで表情を変えるには、アバターを着てください。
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

初期設定では、アバターのセットアップが完了すると他の人が保存できないように保護されます。セットアップを省略した場合や、必須のヒューマノイドボーンが不足している場合は、保護なしで保存されます。Unity 拡張ではボーンが不足すると完了画面に警告が出ます。

アプリの歯車アイコンから「アバター保護を付けない」で誰でも利用できるように変更することも可能です。

### アバターを原寸サイズで使いたい（着た後スケールリセットしてもデカくならないようにしたい）

アプリの歯車アイコンから「アバターの原寸サイズを維持」をオンにして変換してください。

### アバターの一部が暗いところで光って見えます

半透明になっている（MToonのAlphaModeがTransparent）マテリアルがそのように変換されます。

XiexeToonの仕様上半透明の表示と影を受け取る処理を両立することが難しいため、半透明を優先しています。

アプリの歯車アイコンから、以下の設定をオンにすることで変換時に処理を選ぶことができます。

**半透明マテリアルの変換先を手動で選ぶ** を有効にすると、変換前に材質ごとに `Alpha` または `Cutout` を選べます。初期値は毎回 `Alpha` です。

VRM では半透明の MToon 材質、VRChat アバターでは Alpha に変換する材質が対象です。スタンドアロン版は UnityPackage と Prefab の材質をアセットパスで表示します。Unity 拡張は番号と材質名を表示し、パスがあれば併記します。未保存の材質や Bake 後の同名の材質は番号で区別できます。

Cutoutを選べば、光らなくなります。（代わりに透明度は透明か不透明かの2値になります）

![image.png](assets/transparency-setting-ja.png)

![image.png](assets/transparency-mode-ja.png)

### 変換失敗しました/変換できたけどResonite上でうまく動きません

[Resonite Japan Discord](https://discord.gg/pvjt2BDMRG)の[ResoPonスレッド](https://discord.com/channels/1155744905604366489/1514226522813239346)に以下の内容をお知らせください。

- 変換しようとしたアバター
- どこがうまく動いていないか
- ログファイル（Unity 拡張はプロジェクト内の `UserSettings/ResoPon/Logs/`、スタンドアロン版は EXE と同じフォルダの `Logs/` にあります）

Unity で変換に失敗し、ログがある場合は **ログを開く** を押します。
スタンドアロン版では設定画面下部か変換失敗画面の **ログフォルダを開く** を押します。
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
