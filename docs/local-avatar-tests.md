# ローカルアバター回帰テスト

全件変換のコマンドと集約先は[登録アバターの一括変換](#登録アバターをすべて変換して一か所へ集約する)に記載する。
両経路が変換前に取得した値を調べるには、[Unity 拡張とスタンドアロンの入力比較](avatar-input-parity.md)を実行する。
Unity基準の採取には[Unity参照テスト](unity-reference-tests.md)、変換後の骨やメッシュの照合には[保存パッケージの階層比較](converted-structure-tests.md)を使う。

## テストアバターを追加する

調査の最初に `.local/avatar-tests.json` にケースID、元の入力パス、変換引数を記録する。
既存ケースは保持し、同じ入力・選択アバターのケースは更新して以後の回帰検証に再利用する。
**登録時には、同じ入力・選択アバターの解析情報を必ず Unity Editor で取得する。**
同じパッケージでも `--avatar` の選択が異なる場合は、選択ごとに採取する。

- **Prefab / unitypackage** は、登録時の引数（既定選択を含む）に対応するアバターの継承・上書きを
  Unity で解決し、階層・Renderer・骨参照などの v2 基準値を保存する。該当ケースの
  `unityResolvedCollection.coveragePath` または `prefabUnityCheck.coveragePath` から
  採取結果を参照できるようにする。[Unity 参照データの採取手順](unity-reference-tests.md)
- **VRM** は、登録した VRM と SHA-256 が同じファイルを対応世代の UniVRM で読み込み、
  生成されたアバターの階層・Renderer と、検証対象の表情などを Unity で採取する。
  入力の SHA-256、Unity・UniVRM の版、結果ファイルの保存先をケースに記録する。
  [VRM の Unity 基準と保存パッケージの照合](converted-structure-tests.md)

採取結果はローカルに保存し、その参照先を該当ケースに記録して登録完了とする。
依存不足などで取得できない場合は、理由を記録し、Unity 解析未採取・登録未完了として報告する。

```json
{
  "version": 1,
  "cases": [
    {
      "id": "example-variant",
      "inputPath": "D:\\ExampleProject\\Assets\\Avatar.prefab",
      "reportedLog": "D:\\ExampleLogs\\convert.log",
      "tags": ["prefab", "variant", "removed-gameobjects"],
      "issue": "継承した Descriptor が見つからず変換に失敗する",
      "expected": "変換と inspect が成功し、削除した衣装が含まれない",
      "arguments": [],
      "unityResolvedCollection": {
        "status": "captured",
        "coveragePath": "D:\\work\\ResoPon\\.local\\unity-resolved\\example-run\\coverage.json"
      },
      "notes": "追加の目視確認項目や調査結果を記録する"
    }
  ]
}
```

Git が使える PowerShell で、クローンしたリポジトリまたはその worktree のルートから実行する。スクリプトは Windows PowerShell 5.1 に対応している。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/test-local-avatar.ps1 -List
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/test-local-avatar.ps1 -CaseId example-variant -Mode Dump
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/test-local-avatar.ps1 -CaseId example-variant
```

別の worktree にある登録簿は `-RegistryPath` で指定できる。たとえば、元のチェックアウトと
作業用の worktree が隣り合う場合、作業用のルートで次を実行する。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/test-local-avatar.ps1 -RegistryPath '../VRMtoResonitePackage/.local/avatar-tests.json' -CaseId example-variant
```

`-RegistryPath` の相対パスは呼び出し元の現在地、登録された相対 `inputPath` は登録簿のあるディレクトリを基準にする。
ケース別のログ、生成パッケージ、直近の結果は実行したスクリプトの worktree に保存する。

`-List` はパスの存在とタグを表示する。変更箇所に関係するケースを選び、必要なら `notes` の
追加確認も行う。パスが存在しない場合は実行せず、その環境のパスに登録を更新する。
`arguments` は変換オプション（例: `--avatar`, アバター名）だけを配列で指定する。
`--output` や解析モードのフラグはスクリプト側で管理するため登録しない。
非標準の Resonite インストールには実行前に `RESONITE_PATH` を設定する。

既定の Convert は通常のアバター変換後、出力パッケージを `--inspect` で
再読込する。Dump は Prefab / unitypackage を `--vrchat-dump`、VRM を `--assimp-dump` で解析する。
個別に調べる場合、変換ログは起動した EXE と同じディレクトリの `Logs/convert_*.log` にある。
保存パッケージの詳細は `--inspect-verbose` で確認できる。`--inspect` と `--inspect-verbose` はエンジンを起動しない。
入力と同じ場所には出力しない。

実行ごとのログ、生成パッケージ、`result.json` は `.tmp_verify/local-avatar-tests/<id>/<実行ID>/`、
各ケース・モードの直近結果は `.local/avatar-test-results/<id>.<Convert|Dump>.json` に保存する。
結果には入力と実行 DLL（ResoPon・Core・Contracts）の SHA-256、Git HEAD、未コミット変更の有無、コマンド引数、終了コードを残す。
終了コード 0 は変換・パッケージ構造の確認までを示す。外観や動作の目視確認は別途記録する。

コミット前に `git check-ignore .local/avatar-tests.json` と `git diff --cached` で、
パス・ログ・アバター本体がステージされていないことを確認する。

## 検証用 EXE の固定パス

リンクされた worktree からも、手動検証・登録ケース・Smoke は次の EXE を使う。表の起点は `git worktree list` の先頭にある主 worktree。テストごとに EXE の名前と絶対パスが一定なので、Windows ファイアウォールのアプリ規則を次回も同じパスに適用できる。

| 対象 | 主 worktree からの相対パス |
|---|---|
| ResoPon | `.tmp_verify/test-build/ResoPon.exe` |
| Prefab 入力 | `.tmp_verify/smoke-build/PrefabInputSmoke/PrefabInputSmoke.exe` |
| シーン生成 | `.tmp_verify/smoke-build/PrefabSceneSmoke/PrefabSceneSmoke.exe` |
| 表情 | `.tmp_verify/smoke-build/ExpressionSmoke/ExpressionSmoke.exe` |

手動検証は作業中の worktree から実行する。たとえば次のコマンドは現在のソースを Release ビルドし、固定 EXE で指定のパッケージを検査する。

```powershell
.\scripts\run-agent-build.ps1 ResoPon --inspect ".tmp_verify\example\Avatar.resonitepackage"
```

登録ケースで `-SkipBuild` を使うときは、同じ worktree・コミットで直前に作った成果物を使う。ソースを編集したら通常実行で再ビルドする。ランナーはビルドからプロセス終了まで対象 EXE のロックを保持する。

## 収集した解析データを回帰テストで再利用する

継続利用するデータセットは `.local/avatar-analysis/<採取ID>/` に保存する。
一時ビルド・展開したアバターは引き続き `.tmp_verify/` に置く。
`.local/avatar-analysis/latest.json` の `path` が直近の `index.json` を指す。
登録一覧のコピー、入力SHA-256、採取したGit HEAD、実行DLLのSHA-256、元ログ、
比較用の `parser.expected.json`、取得できたケースの `unity.expected.json` を保持する。
各ケースの `analysisCollection` からも採取先を参照できる。

Python 3.11以降と現在の開発ビルドで、Unityを起動せず再検査する例:

```powershell
dotnet build tests/UnityReferenceDump -c Release -o .tmp_verify/avatar-analysis-build
$index = (Get-Content -Raw .local/avatar-analysis/latest.json | ConvertFrom-Json).path
python -B scripts/test-avatar-analysis.py $index `
  --converter .tmp_verify/avatar-analysis-build/ResoPon.dll `
  --reference-dump .tmp_verify/avatar-analysis-build/UnityReferenceDump.dll `
  --output .tmp_verify/avatar-analysis-replay
```

出力先は毎回新しいディレクトリを指定する。`--case <ケースID>` は複数指定できる。
入力・記録済み依存ファイル・期待値のハッシュが変わった場合は失敗し、期待値を自動更新しない。
Prefab入力の依存記録はAssets/Packages内のserialized GUID参照とパッケージmanifestであり、
ネイティブアセット内部の外部参照やPackageCache全体を網羅するプロジェクトバックアップではない。

終了コード0は、選択した全ケースの解析結果と、`verified` のUnity参照が一致したことを示す。
Unity参照を照合するケースでは、`--converter` と `--reference-dump` の隣にある
`ResoPon.dll`、`ResoPon.Core.dll`、`ResoPon.Contracts.dll` の SHA-256 を開始時に照合する。別ディレクトリの同一ビルドも指定できる。
Unity参照の照合時には、登録引数で本番パーサが選ぶPrefabのGUIDも検証する。
複数の `--avatar` は最後の指定を使う。指定を省略したケースでは既定選択を照合する。
1は実行失敗・ハッシュ変更・差分、2はコマンド引数の誤りを示す。
`report.json` の `unityMatched` を別に確認する。未対応・採取失敗・保留中のUnityケースは
`not-verified` として理由を残し、Unityの成功件数には含めない。

解析スナップショットは、VRChatでは選択アバターの診断セクション、VRMではメッシュ診断を
行単位で保持する。起動時のバージョン・環境表示・取り込み途中の診断は元ログ側に保存する。
これは現在の解析動作を固定する比較基準であり、正しさを独立に保証する期待値ではない。
Unity参照との一致も[採取対象のフィールド](unity-reference-tests.md#比較する範囲v1)に限られ、
実変換・inspect・クライアントでの外観と動作は別途検証する。

`-SkipBuild` 同士の並行変換では、同じ EXE から実行ごとに別の `Logs/convert_*.log` を生成する。
標準出力の `RESOPON_LOG:` でその実行のログを特定できる。ビルドを伴う単体テストは固定の出力先を
検証終了まで排他利用する。手動ビルドも実行中のテストが終了してから行う。

## 登録アバターをすべて変換して一か所へ集約する

Python 3.11以降で、登録済みの `arguments` を保った通常変換を全件実行する。
相対 `inputPath` は登録ファイルの親ディレクトリを基準にする。Prefab採取、全件変換、
PowerShellの単体検証は同じ絶対パスでハッシュ計算と実行を行う。
以前の全件変換でリポジトリ直下を基準に登録した相対パスは、`.local/avatar-tests.json` から
見たパス（例 `../Assets/A.prefab`）または絶対パスへ更新する。

```powershell
python -B scripts/convert-all-local-avatars.py --jobs 3
```

### まばたきの有無を全件の解析結果に記録する

一括変換は `--blink-smoke` の有無にかかわらず、Unity と ResoPon の解析段階の接続先を `unityComparison.blinkComparison` で照合する。全件の `blinkComparisonSummary` は一致・不一致・未採取・未検証などの件数を示す。VRChat の採取範囲は[まばたきの差分](unity-reference-tests.md#まばたきの差分)を参照。

VRM は UniVRM の `Blink`、`BlinkLeft`、`BlinkRight` に対応するモーフ割り当てを採取する。対象の UniVRM プロジェクトの `Assets/Editor/` に [ResoPonVrmBlinkReference.cs](../tools/univrm/Editor/ResoPonVrmBlinkReference.cs) を配置する。既定は VRM 0.x。VRM 1.0 用プロジェクトでは `RESOPON_VRM1` を Scripting Define Symbols に設定する。`cases` に入力 VRM と新規出力 JSON の絶対パスを指定した manifest を作り、同じ Editor を `-batchmode -projectPath <UniVRMプロジェクト> -executeMethod ResoPonVrmBlinkReference.Run -resoponVrmBlink <manifest.json>` で起動する。採取処理が終了時に Editor を閉じる。

```json
{"cases":[{"input":"C:/avatars/sample.vrm","output":"C:/captures/sample-blink.json"}]}
```

採取したファイルのパスと SHA-256 を、そのケースの `unityVrmCollection.blinkPath` と `blinkSha256` に登録する。照合時には VRM 本体の SHA-256 と Unity・UniVRM の版も確認する。UniVRM の版は Package Manager の情報から取得する。`.unitypackage` で Assets に導入した場合は、UniVRM が公開するバージョン定数を使う。

一括変換に `--blink-smoke` で ExpressionSmoke の EXE を渡すと、各ケースの保存パッケージをヘッドレス環境に読み込み、開眼 → 左目を閉じる → 右目を閉じる → 両目を閉じる → 再開眼の順に入力する。単体で試す場合は、次の1行目で新しい結果ディレクトリと検査するパッケージを指定する。同じランナーが現行ソースから固定パスの EXE をビルドする。

```powershell
.\scripts\run-agent-build.ps1 ExpressionSmoke --blink .tmp_verify/blink-example path/to/avatar.resonitepackage
python -B scripts/convert-all-local-avatars.py --jobs 3 --blink-smoke .tmp_verify/smoke-build/ExpressionSmoke/ExpressionSmoke.exe
```

各ケースの `result.json` と全件の `report.json` に `blink.status` が入る。`verified` は目の開閉入力で対象メッシュのウェイトが変わり、開眼値に戻ったことを示す。`bindings` には実際に動いた Renderer の名前と階層パス、左右の区分、シェイプ名・番号、5回の実測値を保存する。`absent` は読み込んだアバターにネイティブのまばたき割り当てが0件、`unverified` は変換・再読込または開閉検査の失敗を示す。外観や自動まばたきの発生間隔はクライアントで確認する。

開閉検査が完了し、Unity と ResoPon のまばたき解析が一致したケースでは、`blink.sourceComparison` に保存後の照合結果を記録する。Unity が記録した Renderer の階層パス、左右の区分、シェイプ名・番号ごとに割り当ての件数を比べる。たとえば、Unity の割り当てが `Head/Face` で、保存後に `Pet/Face` の同名シェイプが動いた場合は不一致になる。VRM は左右両方のプリセットがあれば左右別を、なければ両目用を照合する。

Unity の観測が0件で ResoPon が閉眼先を補った場合は、解析時の `blink.fallback.bindings` と保存後の割り当てを照合する。`blink.sourceComparison.fallbackSource` で補完元を確認できる。

割り当ての欠落・追加や接続先の相違があれば、`validationStatus` は `failed` になる。開閉を確認できても、Renderer の対応を一意に特定できなければ `sourceComparison.status` は `unverified` になる。他の検査がすべて通っていても、このケースの総合判定は `incomplete` になる。Unity の参照採取にアーカイブ外の依存を使った場合は、この照合を省く。

### 一括変換の出力と Unity 照合

現在の `UnityReferenceDump` と本番変換DLLを一度のReleaseビルドで生成し、
ケースごとにビルド出力と一時ディレクトリを分離する。
並行数の既定値は2。`--timeout` は変換・inspectそれぞれの制限秒数で、既定値は1800。
入力がないケースや変換に失敗したケースも結果に残し、残りのケースを続行する。

実行ごとに `.tmp_verify/all-avatar-conversions/<実行ID>/` を作成する。
`packages/` には変換と `--inspect` が成功したパッケージを
`<caseId>__<元の出力名>.resonitepackage` として集約する。検査開始前のSHA-256と
ケース別の一時ファイルにコピーした内容のSHA-256が一致した時点で、集約先へ移動する。
`report.json` に全件の成否、入力・実行DLL・出力のハッシュ、Git HEAD、実行引数を記録する。
実行引数を読み取った登録一覧をそのまま `registry.json` に保存する。
実行中に登録を編集しても、その実行の引数と記録は一致する。個別ログは `cases/<caseId>/` に残る。
既存の単体テストの直近結果は更新しない。

網羅的テストでは、Prefab・unitypackageの解析を変換前に照合する。VRMは変換後に保存したリグまで照合する。

1. 登録ケースの `unityResolvedCollection.coveragePath`（未登録なら
   `prefabUnityCheck.coveragePath`）から同じID・入力のUnity v2参照を選ぶ。
2. `test-unity-resolved.py` で入力・期待値・Prefab依存のハッシュを検証し、今回ビルドした
   ResoPonの解析結果と比較する。通常変換の `--avatar` または既定選択が同じPrefabを
   指すことも本番パーサで検証する。過去の一致記録を今回の結果として流用しない。
3. `unityComparison` に一致・不一致・未採取・未対応・再採取必要・失敗とレポートを保存する。
   差分があっても残りの比較・変換・inspectは続行し、手動確認用のパッケージも集約する。
   集約直前に入力のハッシュを再確認する。比較結果が一致または不一致の場合は、採取時の
   入力・依存ファイル・プロジェクト設定とも照合し、変更を検出したケースは失敗として集約から除く。
4. `conversionStatus` と `unityComparisonSummary` を分け、全体の `status` は不一致・失敗が
   あれば `failed`、未採取・未対応・再採取必要なら `incomplete` とする。アーカイブ外の依存を
   補って解析が一致した場合も、`unityComparison.status=matched` と `dependencyScope` を記録し、
   アーカイブ単独で実行した変換の `validationStatus` は `incomplete` とする。どちらも終了コード1。
   対象ケースの比較と全変換が成功した場合だけ `passed`・終了コード0になる。

VRMには `unityVrmCollection` を登録する。`status=captured`、`inputSha256`、
`unityVersion`、`uniVrmVersion` と、UnityのTransform一覧 `structurePath`、
Humanoidの役割・パス・ワールド位置を含む `bonesAndVisibilityPath` を指定する。
相対パスの基準は登録ファイルのあるディレクトリ。バッチは入力ハッシュを照合して本番パーサの
ボーンパスを採取し、保存後のBipedRigの参照先・パス・アバタールート基準の位置をUnityと比較する。
Unityの表示パスが一意に指すTransformから親をたどり、名前に含まれる `/` も含めて階層ごとに照合する。
空の相対パスは採取ルート自身を表す。
位置の許容差は0.1 mm。レポートの `projection=vrm-humanoid` はこの項目の一致を表す。
Unityで未設定の任意ボーンでも、保存リグに参照先スロットが存在しないIDがあれば差分に記録する。
視点や一人称の描画は別途検証する。UnityのVRM解析が未登録なら `not-captured` とし、
変換とinspectが成功しても全体は `incomplete` になる。

Unity 参照がない場合や依存が変わった場合は、Prefab・unitypackage は [Unity 参照の採取手順](unity-reference-tests.md)、
VRM は [UniVRM を使う登録手順](#テストアバターを追加する)に従って再採取し、登録先を更新して再実行する。期待値は比較結果から自動更新しない。
解析比較はTransform・Renderer・骨接続・PhysBone等のv2投影の範囲を検証するものであり、
生成パッケージの検査やResoniteクライアントでの外観・動作確認は引き続き別途行う。

この処理は利用条件を確認済みのローカル素材を使う。素材と結果はコミット・配布しない。
スクリプトはPython標準ライブラリと既存の変換CLIを使う独立実装で、外部コードや依存の追加はない。

## 登録アバターをすべてAlphaからCutoutへ変換する

「全材質をCutout」は、既存の不透明・加算などを変更せず、選択オプションの対象となる
Alpha材質をすべて指定する。対象がないケースも通常どおり変換する。

- `.local/avatar-tests.json` の全ケースを対象にし、登録済みの `arguments`（特に `--avatar`）を保持する。
- VRMは `VrmParser.Parse` の `IsMToon && AlphaMode == "blend"` の材質名を列挙する。
  UnityPackage / Prefabは選択したアバターを解析し、
  `VrchatMaterialBuilder.ListTransparentMaterials` が返す論理アセットパスを列挙する。
- 各対象を `--transparent-cutout <指定>` として繰り返し渡す。ワイルドカード指定は使わない。
- 各ケースの出力先は分離し、変換成功後に `--inspect` で再読込する。
  Unity系は保存データの `XiexeToonMaterial` に `BlendMode=Alpha` が残っていないことも確認する。
  VRMはMToon以外のAlphaが対象外であるため、対象材質と区別して確認する。
- Alphaから変更した材質は保存後の `AlphaClip=0.5` を確認する。
  元からCutoutの材質は別に列挙し、元データのしきい値（材質variantの継承を含む）が維持されることを確認する。
- 集約先には検証済みパッケージをコピーし、`<caseId>__<元の出力名>.resonitepackage` のように
  ケースIDを付けて同名Prefabの上書きを防ぐ。ログ・対象材質一覧・検証結果は集約先と分けて保持する。
- 並行実行する場合、ケースごとに実行DLLのディレクトリと一時ディレクトリを分ける。
  同じビルドをコピーして使い、実行中のDLLを再ビルドで上書きしない。

生成物・一覧・環境固有パス・実行結果は `.tmp_verify/` と `.local/` に置き、コミットしない。
構造検査の成功は外観の確認を意味しない。Cutout化では半透明の濃淡が失われるため、
実際のライティングや輪郭の見え方はResoniteクライアントで確認する。

## 利用中の EXE まで修正が反映されているか確認する

専用ディレクトリでの回帰テストが成功しても、通常利用する `publish/ResoPon.exe` は更新されない。
修正後も同じ症状が報告された場合は、まず実際の変換ログ冒頭の ResoPon バージョンと実行場所を
確認する。別フォルダーの検証用 EXE だけを生成して完了としない。
通常利用する publish 出力を更新する場合は、EXE と依存 DLL をまとめて publish し、
その場所の EXE を使って実入力の変換・生成パッケージの inspect を実行する。
Windows の GUI EXE を PowerShell から検証するときは `Start-Process -Wait -PassThru` と
`-WindowStyle Hidden` を使い、プロセスの終了コードとログを確認する。
表情の修正ではログの割り当て数と保存済みパッケージの再生も確認する。
アバターと検証結果は引き続き `.tmp_verify/` に置く。

単一ファイル publish は、出力先に以前からある DLL を更新しない。
DLL を直接実行・参照する環境では、同じ publish ビルドの `src/ResoPon/bin/Release/win-x64/` から
`ResoPon.dll`、`ResoPon.Core.dll`、`ResoPon.Contracts.dll` をそろえる。
EXE の実変換ログのバージョンと、参照する DLL のバージョン・SHA-256を確認する。

## 保存パッケージの構造を自動検査する

実変換後の `--inspect` に加え、開発用 `PackageRegressionDump` で保存値をJSONへ取り出し、
`check-package-snapshot.py` で明示した条件を検査できる。エンジンは起動せず、RecordPackageの
main assetを読む。メッシュの外観、表情の再生、装着・衝突の動作は検査しない。

```powershell
dotnet build tests/PackageRegressionDump -c Release -o .tmp_verify/package-check-build
dotnet .tmp_verify/package-check-build/PackageRegressionDump.dll `
  .tmp_verify/avatar-output/Avatar.resonitepackage .local/package-checks/run-001/snapshot.json
python -B scripts/check-package-snapshot.py .local/package-checks/run-001/snapshot.json `
  .local/package-checks/expectations.json --report .local/package-checks/run-001/report.json
python -B -m unittest discover -s tests/PackageRegressionComparison -v
```

出力先の親ディレクトリは先に作る。ダンプとレポートは既存ファイルを上書きしない。
比較の終了コードは一致0、条件違反1、入力・出力エラー2。ダンプは成功0、実行失敗1、引数誤り2。
スナップショットには元パッケージのSHA-256、全Slotの構造ID・名前の配列・タグ・active状態、
コンポーネントの完全な型名、SkinnedMeshRendererのBlendShapeWeightsを保存する。
未設定のnullタグは空文字列へ統一する。パスは `/` を含む名前も区別するため配列で保持する。

期待値の例（対象に応じて独立に条件を選ぶ）:

```json
{
  "format": "resopon.package-expectations",
  "schemaVersion": 1,
  "componentCounts": {
    "[FrooxEngine]FrooxEngine.BipedRig": { "min": 1, "max": 1 },
    "[FrooxEngine]FrooxEngine.FinalIK.VRIK": { "min": 1, "max": 1 },
    "[FrooxEngine]FrooxEngine.SkinnedMeshRenderer": { "min": 1 }
  },
  "slotRules": [
    {
      "selector": { "pathSuffix": ["socks"] },
      "count": 1,
      "weights": [{ "componentIndex": 0, "index": 0, "value": 0 }]
    }
  ]
}
```

`selector` は `pathSuffix`、`tag`、`componentType` のAND条件。選択件数を必須にし、
欠落や同名Slotの重複を見逃さない。`activeSelf` / `activeInHierarchy` も条件に指定できる。
weightの `componentIndex` は選択Slot内のSkinnedMeshRendererの順序、`index` はshapeの順序。
weight比較は既定で完全一致し、必要なら明示的な `absoluteTolerance` を指定する。
存在しないrenderer・shapeを0扱いしない。型名・項目名の誤記、不正数値、重複JSONキーはエラー。

回帰条件はUnity参照や仕様から決め、現在の出力をそのまま期待値へ自動更新しない。
Linaはsocksの初期weight=0、OmanekoはcatToyのactiveSelf=false、12Bは
`pathSuffix` に `["Dynamic Bone"]`、`componentType` に `[FrooxEngine]FrooxEngine.DynamicBoneChain` を指定して14件を確認する。
`--inspect` の「揺れもの構成」でも実チェーン数を確認できる。
12Bの全DynamicBoneChain数にはテンプレートも含まれるため、型の総数だけで14と比較しない。
Unityのshape weightは0–100、Resoniteの保存値は0–1であることにも注意する。

再現用には、入力・選択引数・実行DLL・生成パッケージ・期待条件・スナップショットのハッシュと、
変換およびinspectの終了コードを `.local/` に保存する。生成パッケージは `.tmp_verify/` に置く。
一般条件の成功は、登録した全rendererや物理設定がUnityと一致したという意味ではない。

## 保存スキンの追従を検査する

`PrefabSceneSmoke --skin-motion-package <package> <expectations.json>` はパッケージを
ヘッドレスエンジンへ再読込し、指定した骨を動かしたときに対象Rendererの全使用骨が追従するかを検査する。
期待条件はUnityの骨階層などから選び、実アバターの条件ファイルは `.local/` に置く。

```json
{
  "rootBonePathSuffix": ["RootNode", "Armature", "Hips"],
  "renderers": [
    { "pathSuffix": ["Avatar", "Outfit", "Shirt"], "minimumWeightedBones": 1 }
  ]
}
```

```powershell
.\scripts\run-agent-build.ps1 PrefabSceneSmoke --skin-motion-package `
  .tmp_verify/avatar-output/Avatar.resonitepackage .local/skin-motion-expectations.json
```

パスはSlot名の配列で、末尾が一致する対象を一意に選ぶ。欠落・曖昧な対象・空の使用骨は失敗する。
IK等が対象骨自身を駆動していても試験できるよう、一時的な親を `(0.1, 0.05, -0.03)` m動かす。
対照となる骨の移動を確認してから、使用骨の移動誤差を `1e-5` m以内で検査する。
試験後は親と位置を復元し、パッケージファイルは変更しない。成功0、検査失敗1。
この許容差は移動試験専用で、Unity v2比較の許容差を変更するものではない。
元からその骨に追従しない仕様のアクセサリーは対象へ含めない。クライアントでの装着・外観確認は別途必要。
