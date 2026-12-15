# Unity 拡張とスタンドアロンの入力比較

同じアバターを Unity 拡張のエクスポーターと ResoPon のスタンドアロン解析に通し、変換前の値を項目ごとに突き合わせる。Unity で採取したファイルを保存しておくと、スタンドアロンの変更後に比較だけを再実行できる。保存後のパッケージを調べる場合は[変換後の階層比較](converted-structure-tests.md)を使う。

## 準備

Unity はコピーしたプロジェクトでも Editor スクリプトや NDMF プラグインを実行する。アバターと依存パッケージを含め、信頼できるプロジェクトだけを使う。

- [登録手順](local-avatar-tests.md)に従い、`.local/avatar-tests.json` に入力と選択引数を登録する。VRChat では `unityResolvedCollection.coveragePath` と Unity 採取時の `unity/<ケースID>/result.json` を使う。`resultPath` の省略時は coverage 内の `expectedPath` と同じフォルダから読み込む。対応する選択は自動選択と `--avatar 名前`。シーンのアバターは親を含むパスを照合する。Prefab 内の子アバター指定は未対応。
- 採取前に coverage と `result.json` の `expectedSha256`、選択したアセットの GUID とパスを照合する。直接指定した Prefab は入力の SHA-256 を使い、`.unitypackage` は coverage に `prefabSha256` があれば取り込み後のアセットの SHA-256 と照合する。
- Prefab は元プロジェクトと採取用コピーの参照ファイル・プロジェクト設定を登録済みの SHA-256 と照合する。比較時にも元プロジェクトを検査する。登録時になかった依存先の `.meta` が追加された場合も変更として扱う。
- 対象のアセットと依存パッケージをインポートした Unity プロジェクトを閉じ、`Assets`（meta を含む）、`Packages`、`ProjectSettings` を `.tmp_verify` 以下の専用ディレクトリにコピーする。既存の ResoPon 拡張や Contracts DLL はコピーから除く。採取スクリプトは各コピーの `Assets/Editor/ResoPonInputTest` に現在のコードを書き込む。プロジェクト外を指すジャンクションは使わない。
- `.unitypackage` は登録時の `result.json` の `dependencyFiles` を使う。選択した Prefab またはシーンの位置を基準に、依存ファイルと `.meta` の相対パス、SHA-256 を採取用コピーで照合する。FaceEmo のテンプレートも対象になる。`Library/PackageCache` 内に依存先がある場合は、事前にコピーを Unity で開いて同じ版のパッケージを復元し、閉じておく。
- Prefab と `.unitypackage` は、`jobs.json` に依存ファイルの記録と採取後の照合完了を示す `dependenciesVerified` がそろわないと、比較時に `unverified` になる。古い採取結果や中断したケースは再採取する。
- VRChat 用のコピーを複数指定すると、登録時のファイルと一致した最初のコピーを使う。Unity で GUID も検査する。NDMF があれば通常の変換と同じ Manual Bake が走る。採取後に依存ファイルを再照合し、変更があればそのケースを未検証とする。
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

集計が完了した場合、終了コードは全件一致が 0、不一致ありが 1、部分比較または未検証ありが 2。表の `?` は未比較を表す。外部 Prefab 不足で階層を取得できない場合は、採取時の `jobs.json` に記録した Prefab と meta のハッシュを照合して階層の再解析を試みる。追加結果は `supplemented/summary.json` に分け、元の集計と終了コードを維持する。

## NDMF の影響を切り分ける

NDMF のあるプロジェクトでは、テストがプレビュー用の複製から Manual Bake の直前に階層と Humanoid を `before-bake.json` に記録する。通常の右クリック変換では追加ファイルを作らない。比較には同じ実行の Bake 後の `avatar.json` と、スタンドアロンの解析結果を使う。以前の採取に Bake 前の記録がなければ、再採取するまで原因の判定は行わない。

`report.md` の「NDMF hierarchy」から `<ID>/bake.json` を開く。`transforms` は階層アドレスごとの名前・有効状態・ローカル姿勢、`humanoid` は Animator の部位ごとの骨名を比較する。Descriptor が指定する左右の目は `diff.json` の `eyes` で別に比較する。各項目に `before`（Bake 前）、`after`（Bake 後）、`standalone` と次の判定を記録する。

| origin | 読み方 |
|---|---|
| bakeOnly | Bake 前はスタンドアロンと一致し、Bake 後に差が生じた |
| preExisting | Bake 前から差があり、Bake で変化しなかった |
| mixed | Bake 前から差があり、Bake でさらに変わった |
| resolved | Bake 前の差が Bake 後に解消した |
| unverified | スタンドアロンの該当データが取れず、Bake 前後の変化だけを確認できた |

`summary.json` の `hierarchyOrigin` は Bake 後に残る **Transform の差** を集計する。差がなければ `matched`、複数の判定が混在すれば `mixed`。スタンドアロンの階層が未取得なら `unverified` になる。Humanoid は独立して確認する。例えば `aizara-111` の [Jaw の割り当て](vrchat-prefab-hierarchy.md#主モデルと骨格の統合)は階層の変化と異なる原因でずれる。

Bake 前後とも Unity 拡張の `ReadHierarchy` を通すため、`EditorOnly` の子とその配下は最初から除外される。例えば `marycia` の `PB_Breast` は Prefab にこのタグがあり、スタンドアロンの `ResolvedSnapshot` にだけ現れる。この差は `preExisting` で、最終パッケージに余分な骨があるかは別途確認が必要になる。

兄弟の挿入や並べ替えで同じアドレスの対象が変わる。差が生じた工程を調べる際は親の階層から確認する。この比較だけでは個々のプラグインや処理パスまで特定できない。

## 比較できる範囲

- VRChat では `EditorAvatar.Extract` と `VrchatAvatarParser.Extract` の結果を共通の解析・モデル変換に通す。Humanoid の骨名、視点、左右の目、口パク方式と Viseme、まばたきと初期値、表情の初期値、FX のクリップ・カーブ、PhysBone と変換用モデルの SpringChain の主要設定を比べる。
- 階層と Renderer は Unity 拡張の出力とスタンドアロン側の `ResolvedSnapshot` を比較する。名前、アクティブ状態、ローカル姿勢、スキニングの有無、骨参照、マテリアル GUID、BlendShape 名・ウェイトを調べる。Unity 側の Bake によるノード追加や並べ替えも差に含む。
- VRM 0.x は UniVRM が読み込んだ GameObject に拡張の階層・メッシュ採取処理を適用する。VRChat Descriptor と NDMF は使わない。スタンドアロンの VRM 解析と照合する項目は、読み込み用の親を除く階層名、Humanoid の骨名と位置（階層内のアドレス）、メッシュごとの BlendShape 名。
- 階層は親からの兄弟インデックス列、配列は要素順で照合する。数値の絶対差は `0.00001` まで許容する。兄弟の追加で後続要素の差分が増えることがある。頂点データ、テクスチャ、シェーダー設定、最終パッケージ全体の一致は判定しない。
