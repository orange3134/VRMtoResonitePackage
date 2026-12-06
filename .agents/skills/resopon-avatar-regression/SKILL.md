---
name: resopon-avatar-regression
description: ResoPonでVRM・VRChatアバターの変換不具合を再現するとき、修正後に登録ケースを再検証するとき、またはUnityの基準値と保存パッケージを照合するときに使う。
---

# アバター変換の回帰検証

1. 何を観測できれば修正を確認できるか決める。[ローカルアバター回帰テスト](../../../docs/local-avatar-tests.md) の `-List` で登録ケースを探し、症状、入力形式、選択アバター、変換引数が合うケースを選ぶ。ケースを追加するときは同じ入力・選択アバターを Unity Editor で採取し、採取先を登録する。
2. 変更が影響する工程を検査する。変換前の解析だけを調べる場合は登録ケースの `Dump` または採取済みデータの再比較を使う。実変換は同じケースの `Convert` で現行ソースをビルドし、生成パッケージを `--inspect` で再読込する。修正前後を比べるときは入力・選択・引数を揃える。
3. 症状に対応する値を比較する。階層や骨接続の異常は [Unity・変換前解析・保存後の階層比較](../../../docs/converted-structure-tests.md)、VRChat の視点ずれは [Descriptor・Head Proxy・Head Target の比較](../../../docs/avatar-viewpoint-tests.md) に従う。
   網羅検証では各ケースで同じ入力・選択を照合する。Prefab・unitypackage は [Unity 参照テスト](../../../docs/unity-reference-tests.md) の解決済みデータ、VRM は [登録ケースの一括検証](../../../docs/local-avatar-tests.md#登録アバターをすべて変換して一か所へ集約する) の UniVRM 採取値を使い、比較できた項目を記録する。
4. ケース ID と実行結果の保存先を示す。実変換と再読込の成否、比較した項目の一致・不一致、未検証項目と理由を記録する。装着時の挙動が完了条件に含まれる場合は、クライアントでの確認結果も記す。
