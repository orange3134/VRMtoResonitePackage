# Unity 拡張とスタンドアロンの入力比較

同じアバターを Unity 拡張のエクスポーターと ResoPon のスタンドアロン解析に通し、変換前の値を項目ごとに突き合わせる。Unity で採取したファイルを保存しておくと、スタンドアロンの変更後に比較だけを再実行できる。保存後のパッケージを調べる場合は[変換後の階層比較](converted-structure-tests.md)を使う。

## 準備

- [登録手順](local-avatar-tests.md)に従い、`.local/avatar-tests.json` に入力と選択引数を登録する。VRChat では採取済みの `unityResolvedCollection` の `resultPath` と `coveragePath` を使って、対象の Prefab またはシーン、GUID、ハッシュ、シーン内のルートを特定する。対応する選択は自動選択と `--avatar 名前`。Prefab 内の子アバター指定は未対応。
- 対象のアセットと依存パッケージをインポートした Unity プロジェクトを閉じ、`Assets`（meta を含む）、`Packages`、`ProjectSettings` を `.tmp_verify` 以下の専用ディレクトリにコピーする。既存の ResoPon 拡張や Contracts DLL はコピーから除く。採取スクリプトは各コピーの `Assets/Editor/ResoPonInputTest` に現在のコードを書き込む。プロジェクト外を指すジャンクションは使わない。
- VRChat 用のコピーを複数指定すると、登録時とパス・SHA-256 が一致した最初のコピーを使う。Unity で GUID も検査する。NDMF があれば通常の変換と同じ Manual Bake が走る。依存アセットやパッケージの版は結果に影響するため、再現時には同じコピーを使う。
- VRM 0.x 用には UniVRM を導入した別のコピーを用意する。検証環境は Unity 2022.3.22f1、UniVRM 0.128.1。Unity の場所は `-Unity` で変更できる。比較側は ResoPon の[ビルド環境](../README.md#ビルド方法)と Resonite のインストールを使う。

## 全件を実行する

リポジトリ直下の PowerShell で実行する。プロジェクト名は用意したコピーに合わせる。採取先と比較先は毎回新しいディレクトリにする。

```powershell
$base = '.tmp_verify/parity'
$run = "$base/$([guid]::NewGuid())"
$projects = @("$base/projects/ResoPonTest", "$base/projects/MameFriends",
              "$base/projects/Manuka", "$base/projects/Yuzuki")
.\scripts\capture-avatar-inputs.ps1 -Projects $projects -VrmProject "$base/projects/VRM0" -Output "$run/capture"
dotnet build tests/UnityReferenceDump -c Release -o "$run/dump"
if ($LASTEXITCODE) { throw 'Build failed' }
.\scripts\compare-avatar-inputs.ps1 -Capture "$run/capture" -Dump "$run/dump/UnityReferenceDump.dll" -Output "$run/report" -AllCases
$LASTEXITCODE
```

`-AllCases` は採取した ID 一覧が登録リストと異なる場合に停止する。一部だけ調べるときは採取に `-CaseId pilica-kumagaya` などを指定し、比較から `-AllCases` を外す。採取に失敗した場合も `jobs.json` があれば比較を実行できる。採取できなかったケースは未検証になる。拡張や入力を変更した場合は再採取する。

## 結果を読む

`capture/<ID>/` に拡張の `avatar.json`、`meshes.bin`、採取条件の `capture.json` が残る。`report/report.md` のケース名から差分に移動できる。`report/<ID>/unity.json` と `standalone.json` は比較対象に絞った値で、`diff.json` には各項目内の JSON Pointer と両方の値が入る。外部共有やコミットの対象から採取物と結果を除外する。

| summary.json の status | 判定 |
|---|---|
| matched | 対象項目がすべて一致 |
| different | 対象項目を比較でき、差がある |
| partial | 一部の項目を取得できない。比較できた範囲の差は different 欄に残る |
| unverified | 入力の取り違え、採取失敗、解析失敗などで判定できない |

集計が完了した場合、終了コードは全件一致が 0、不一致ありが 1、部分比較または未検証ありが 2。表の `?` は未比較を表す。外部 Prefab 不足で階層を取得できない場合は、登録済みの Prefab と meta をハッシュ照合して階層の再解析を試みる。追加結果は `supplemented/summary.json` に分け、元の集計と終了コードを維持する。

## 比較できる範囲

- VRChat では `EditorAvatar.Extract` と `VrchatAvatarParser.Extract` の結果を共通の解析・モデル変換に通す。Humanoid の骨名、視点、左右の目、口パク方式と Viseme、まばたきと初期値、表情の初期値、FX のクリップ・カーブ、PhysBone と変換用モデルの SpringChain の主要設定を比べる。
- 階層と Renderer は Unity 拡張の出力とスタンドアロン側の `ResolvedSnapshot` を比較する。名前、アクティブ状態、ローカル姿勢、スキニングの有無、骨参照、マテリアル GUID、BlendShape 名・ウェイトを調べる。Unity 側の Bake によるノード追加や並べ替えも差に含む。
- VRM 0.x は UniVRM が読み込んだ GameObject に拡張の階層・メッシュ採取処理を適用する。VRChat Descriptor と NDMF は使わない。スタンドアロンの VRM 解析と照合する項目は、読み込み用の親を除く階層名、Humanoid の骨名と位置（階層内のアドレス）、メッシュごとの BlendShape 名。
- 階層は親からの兄弟インデックス列、配列は要素順で照合する。数値の絶対差は `0.00001` まで許容する。兄弟の追加で後続要素の差分が増えることがある。頂点データ、テクスチャ、シェーダー設定、最終パッケージ全体の一致は判定しない。
