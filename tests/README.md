# 変更内容からテストを選ぶ

リポジトリ直下の PowerShell で、変更した処理に対応するコマンドを実行する。ソリューションのビルドでコンパイルされるのは ResoPon 本体だけなので、下表のテストは個別に起動する。

Unity 拡張のエクスポーターやスタンドアロンの解析を変更したときは、[登録アバターで両経路の入力を比較する](../docs/avatar-input-parity.md)。

## 合成データで比較ツールを検証する

Python 3.11 以降を使う。これらのテストは標準ライブラリと合成データで実行できる。各コマンドの終了コードが 0 で、`unittest` の集計に実行件数が 1 件以上と `OK` が出ることを確認する。

| 変更した処理 | 実行コマンド | 確認できること |
|---|---|---|
| Unity 参照の採取・再利用・比較 | `python -B -m unittest discover -s tests/UnityReferenceComparison -v` | 採取・再検査の制御、v1・v2 参照の照合、欠落・差分・入力変更の判定。[比較する項目](UnityReferenceComparison/README.md) |
| 保存後の骨・メッシュ・視点の比較 | `python -B -m unittest discover -s tests/ConvertedStructureComparison -v` | 階層、骨接続、表面形状、視点、VRM の基準値の照合。[階層比較の手順](../docs/converted-structure-tests.md) |
| 保存パッケージの期待値判定 | `python -B -m unittest discover -s tests/PackageRegressionComparison -v` | 採取済みスナップショットのスロット・コンポーネントを期待条件と比較した結果。[保存パッケージの構造検査](../docs/local-avatar-tests.md#保存パッケージの構造を自動検査する) |
| 登録アバターの一括実行・結果集約 | `python -B -m unittest discover -s tests/LocalAvatarBatch -v` | 登録簿からの入力解決、変換結果の集約、Unity 未採取・不一致時の報告。[一括変換の手順](../docs/local-avatar-tests.md#登録アバターをすべて変換して一か所へ集約する) |

## pstack で既存テストを確認する

pstack の `preserve.py` は POSIX シグナルを使う。Windows では、Git と Python が使える WSL の既定ディストリビューションで実行する。Windows の Git で作ったリンク先 worktree も扱えるよう、PowerShell から Git ディレクトリと作業ツリーを渡す。

作業開始時に `$startCommit = git rev-parse HEAD` でコミットを記録する。次は視点比較テストを選ぶ例。変更に応じて `--command` 以降を対象のテストに置き換える。

```powershell
$linuxRoot = wsl.exe -- wslpath -a (git rev-parse --show-toplevel)
$linuxGit = wsl.exe -- wslpath -a (git rev-parse --absolute-git-dir)
wsl.exe --cd $linuxRoot -- env "GIT_DIR=$linuxGit" "GIT_WORK_TREE=$linuxRoot" python3 -B .agents/skills/pstack-harness/scripts/preserve.py --since $startCommit --python python3 --command python3 -B -m unittest discover -s tests/ConvertedStructureComparison -p test_viewpoint.py
```

## 検証用 EXE のビルド先を確認する

Windows で Git と .NET 11 SDK が使える状態で `.\tests\AgentBuild\test-agent-build.ps1` を実行する。テスト用の2つの worktree でビルド先が一致し、作業中のソースが反映され、実行中の成果物が上書きされないことを確認する。成功時は `Agent build worktree checks passed.` と表示し、終了コード 0 を返す。

## Resonite の DLL を使って変換処理を検証する

Windows x64、.NET 11 SDK、インストール済みの Resonite を使う。下表のランナーは Git で主 worktree と現在のコミットを識別するため、クローンしたリポジトリまたはその worktree のルートで実行する。標準の Steam パスと異なる場合は `RESONITE_PATH` を設定する。
[起動スクリプト](../scripts/run-agent-build.ps1) は作業中のソースを Release ビルドし、メインの worktree にある `.tmp_verify/smoke-build/<プロジェクト名>/<プロジェクト名>.exe` を起動する。各テストの絶対パスは worktree 間で共通になる。入力・結果の相対パスはコマンドを実行した場所が基準になる。各コマンドは `smoke checks passed.` を含む行と終了コード 0 で成功を確認する。

| 変更した処理 | 実行コマンド | 入力と確認範囲 |
|---|---|---|
| Prefab の解析・参照解決 | `./scripts/run-agent-build.ps1 PrefabInputSmoke` | 自動生成する Prefab・FBX 等でパーサーの解決結果や初期値を照合する。[入力解析のテスト](PrefabInputSmoke/README.md) |
| 表情の取り込み・入力・再生・保存 | `./scripts/run-agent-build.ps1 ExpressionSmoke` | 合成データでヘッドレスエンジンを起動し、表情グラフ、メニュー、出力、保存後の再読込を検査する。[実アバターパッケージを指定する場合](ExpressionSmoke/README.md) |
| Prefab から生成したシーン・スキン・マテリアル | `./scripts/run-agent-build.ps1 PrefabSceneSmoke "D:\Models\avatar.fbx" Body` | パスと `Body` を手元の FBX とその Renderer 名に置き換える。対象はスキンとブレンドシェイプを持つメッシュ。ヘッドレスエンジンで骨・描画設定や保存後の構造を検査する。[保存済みパッケージを使う各モード](PrefabSceneSmoke/README.md) |

ソース ZIP を展開した場合は、たとえば `dotnet run --project tests/PrefabInputSmoke -c Release -p:UseAppHost=false` でインストール済みの `dotnet` から実行する。他の Smoke も同様にプロジェクト名を指定し、テストに渡す引数は `--` の後に置く。

## Unity 拡張の入力を検証する

`PrefabInputSmoke` は `avatar.json` のノード参照と `meshes.bin` の読み込みを検証する。MeshX の再読込と、不正な頂点番号の拒否も確認する。

### Unity 拡張の起動先とログを検証する

Unity 2022.3 の検証用プロジェクトで [ResoPonConversionWindowSmoke.cs](../tools/unity/Tests/ResoPonConversionWindowSmoke.cs) を `ResoPonPrefabConverter.cs` と同じフォルダーに置く。VPM 版は [配布用 ZIP](../RELEASE.md#vpm) を展開した `Packages/jp.pipipigiken.resopon/Editor/`、手動配置版は `Assets/Editor/` を使う。

- `-batchmode -quit -executeMethod ResoPonConversionWindowSmoke.Run` で、変換ウインドウが EXE に渡す起動パスとログ保存先を確認する。終了コード 0 とログの `PASS: ResoPon conversion window waits for explicit start` を確認する。
- `-batchmode -executeMethod ResoPonConversionWindowSmoke.RunReload` で、スクリプトの再読み込み後に同じタブで対象を選べるか確認する。再読み込み後にテストが Unity を終了するため、`-quit` は付けない。終了コード 0 とログの `PASS: ResoPon tab accepts a new target after script reload` を確認する。
- Resonite をインストールした環境で `-batchmode -quit -executeMethod ResoPonConversionWindowSmoke.RunConversion` を使う。手動配置版では `UserSettings/ResoPon/ResoPon.exe` にも EXE を置く。立方体の変換でパッケージが生成され、`UserSettings/ResoPon/Logs/` にログが残ると、終了コード 0 とログの `converted the cube and wrote` で成功を確認できる。

### Unity 拡張の表情参照を検証する

Unity 2022.3 と VRChat SDK を導入した検証用プロジェクトで、右クリック拡張と同じ `Assets/Editor/` に [ResoPonDescriptorSmoke.cs](UnityEditor/ResoPonDescriptorSmoke.cs) を置く。Unity を `-batchmode -quit -executeMethod ResoPonDescriptorSmoke.Run` で起動し、終了コード 0 とログの `ResoPon descriptor smoke passed.` を確認する。視線追従の有無による目とまぶたの参照、通常の FX Controller と未対応の Override Controller が混在した場合の採取を検証する。

### Manual Bake を検証する

Unity 2022.3、VRChat SDK、NDMF 1.15.1 を導入した検証用プロジェクトで、[Unity 拡張](../docs/unity-extension.md#unity-拡張を手動でインストールする)と同じ `Assets/Editor/` に [ResoPonManualBakeSmoke.cs](UnityEditor/ResoPonManualBakeSmoke.cs) を配置する。Hierarchy で Bake 可能なアバターのルートを選択し、**Tools → ResoPon Tests → Manual Bake** を実行する。

Bake の完了時にだけ追加した子が取得結果に含まれることと、成功時・意図的に失敗させたときの両方で元の階層、シーンの変更状態、生成フォルダの後片付けを確認する。成功時は Unity Console に `ResoPon Manual Bake smoke passed.` と表示する。テスト用スクリプトは NDMF に直接依存するため、NDMF 未導入の確認時は取り外す。

未保存アセットの検査には編集済みのテスト用シーンでルートを選び、`ResoPonManualBakeSmoke.RunWithTemporaryAssets()` を呼ぶ。検査用の複製に未保存の Mesh、Material、Texture2D を割り当て、両方の Bake が終わっても各参照が同じ未保存オブジェクトを指すことを確認する。

## 実アバターで確認する

変換結果を実データで確かめる場合は、[登録ケースの実行手順](../docs/local-avatar-tests.md) で同じ入力・選択アバターを変換し、保存パッケージを再読込する。装着感や機器入力、複数クライアントの同期は Resonite クライアントで確認する。

[UnityReferenceDump](UnityReferenceDump/Program.cs) は ResoPon の変換前解析を、[PackageRegressionDump](PackageRegressionDump/Program.cs) は保存パッケージの値を採取する。採取した JSON は同じ入力の [Unity 基準値](../docs/unity-reference-tests.md) や[期待条件](../docs/local-avatar-tests.md#保存パッケージの構造を自動検査する)と照合して判定する。
