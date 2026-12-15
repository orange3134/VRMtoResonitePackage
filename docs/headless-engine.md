# ヘッドレス FrooxEngine 実装

この資料は `Converter.cs`、`Program.cs`、`ResoniteLocator.cs`、`LocalDbMaintenance.cs` を変更するときに読む。

## DLLの読み込み

ResoPonはResonite DLLを配布せず、ビルド時と実行時の両方でインストール済みResoniteを参照する。

- マネージドDLLは `AppDomain.CurrentDomain.AssemblyResolve` からResoniteディレクトリを探索する。
- ネイティブDLLは `runtimes/win-x64/native` と `runtimes/win10-x64/native` を含め、
  `AssemblyLoadContext.Default.ResolvingUnmanagedDll` で解決する。
- `EngineInitializer` はカレントディレクトリから `ProtoFluxBindings.dll` を探すため、エンジン起動前に
  CWDをResoniteディレクトリへ変更する。省略するとProtoFlux初期化で失敗する。

## Resonite APIのバイナリ互換性

Resonite 2026.11.25.87 の `Renderite.Host.runtimeconfig.json` は .NET 11 を指定する。
メジャーバージョン更新時は同ファイルの `runtimeOptions.frameworks` を確認し、
ResoPon 本体とテストプロジェクトのターゲット、配布版に必要な Desktop Runtime を合わせる。

FrooxEngineの公開プロパティや列挙型の戻り値型が変わると、ソース互換でも既存EXEは
`MissingMethodException` になる。Resonite更新後にこの例外や `TypeLoadException` が出た場合は、
更新済み DLL の場所を `-p:ResonitePath="D:\Games\Resonite"` のように指定して再ビルドする。配布版も対象 DLL で作り直す。

配布版と報告環境の比較には、変換ログ先頭の ResoPon バージョン、Resonite バージョン、
`FrooxEngine.dll` のサイズ・更新日時・SHA-256 を使う。同じ表示バージョンでも DLL の内容は異なる場合がある。

互換性を長く保つ必要がある箇所では、戻り値型が変わりやすいコレクションの直接列挙を避け、
安定したメソッド、件数、インデクサーなどを優先する。保存済みのデコンパイル結果は古い場合があるため、
変更前に `ilspycmd` 等で実行対象の DLL のシグネチャを確認する。

Resonite 2026.12.14.1415 の `Elements.Assets.dll` では、ブレンドシェイプに
Dense と Sparse の 2 形式がある。Unity の頂点差分を書き込むときは
`MeshX.AddDenseBlendShape` で作成し、読み込み済みメッシュの法線を書き換える前に
`EnsureDenseBlendShapes()` を呼ぶ。読み取りには両形式で使える `GetNormalDelta` や
`FillDensePositionBuffer` などを使う。旧 API を参照した EXE は再ビルドが必要になる。
この対応ではインストール済み DLL の公開 API を参照し、外部コードや DLL の同梱は追加していない。

同版で法線と接線を含む 128 頂点・2 フレームの合成データに
`ConvertBlendShapesToSparseIfEfficient()` を適用すると、変換後に `HasNormals` と
`HasTangents` が両方とも false になった。ResoPon の変換処理ではこの自動圧縮を使わない。
`PrefabSceneSmoke` でも、法線だけが変化するメッシュを `LocalDB.SaveAssetAsync(mesh)` で保存すると、
再読込時に Sparse 形式になり、輪郭線の幅に法線差分が反映されなかった。
このテストでは変換処理と同じ `MeshAssetWriter.SaveAsync` でメッシュを保存する。
`PrefabInputSmoke` の `CheckSparseRename` では両フラグを明示した Sparse 形式を作り、
名前の修復前後でフレームの重み、位置・法線・接線の差分が保持されることを確認する。

## LocalDB

Resonite本体とResoPon、または複数のResoPonプロセスでDataディレクトリを共有してはいけない。
`Instance.lock` や暗号鍵が競合し、`Invalid password` やDB破損につながる。

- 実行ごとに `%LOCALAPPDATA%/ResoPon/Data-<GUID>` を作る。エンジンを起動するテストは、この書き込みのためサンドボックス外での実行許可が必要な場合がある。
- 終了前はLocalKeyだけを保存してDataのロックを維持し、プロセス終了後の孤児ディレクトリを次回起動時に掃除する。
- ディレクトリを作る前に、同じ親にある `Data-<GUID>.lock` を排他的に開く。
  掃除側も同じロックを取得し、エンジンの `Instance.lock` を確認してから削除する。
  これにより、エンジン起動前のディレクトリも並行実行中は保持される。
- `LocalKey.bin` だけは共有し、MachineIDを安定させる。
- 初回の異常終了で共有鍵が未保存なら、次回の掃除で実行ディレクトリから回収する。
  コピー完了後に共有名へ移し、読み取りに失敗したディレクトリは再試行用に残す。
  掃除対象は `Data-<32桁の16進数>` と旧版の `Data-<8桁の16進数>`・`Data` に限り、
  `Data-backup` などの退避先は保持する。
- Cacheは `%LOCALAPPDATA%/ResoPon/Cache` を共有する。

## ワールドと終了処理

`DoNotAutoLoadHome=true` のヘッドレス環境では、`Userspace.ExitWorld` や `RunAction` がフォーカス移譲先を
待ち続けることがある。そのためワーカーごとに変換用ワールドを1つ作り、入力間で再利用する。

変換エンジンはCLI専用プロセス（GUIも子プロセス）に所有させる。全入力の出力処理を await し、
結果とログを確定した後、`Program.Main` の `Environment.Exit` で終了する。`runner.Shutdown()` は
呼ばない。非同期のGatherJob等が残る間にWorkProcessorを破棄すると、`ToBackground.OnCompleted` の
例外が `ThrowAsync` 経由で別スレッドに届き、Windowsの0xe0434352ダイアログと異常終了になる。
Shutdown呼び出し元のtry/catchでは捕捉できない。

変換ワーカーは工程ごとに `RESOPON_PROGRESS:` に続けて [ConversionStage](../src/ResoPon.Contracts/ConversionMessage.cs) の名前を標準出力へ書く。
GUI と Unity 拡張はこの名前から進捗の表示文を選ぶ。未知の工程名は無視する。Unity のデータ取得と NDMF の進捗は拡張が直接表示する。
変換ワーカーはログを開く前に `RESOPON_LOG:` に続けてログの予定パスを標準出力へ書く。
パッケージの書き出しが完了すると `RESOPON_OUTPUT:` に続けて出力先の絶対パスを書く。GUI は各子プロセスの出力からその実行のファイルを特定する。
複数ジョブの一部が失敗した場合は、最初の失敗のログと書き出し済みのパッケージを表示する。
子プロセスを起動できなかった場合もそのジョブのエラーを記録し、残りのジョブを続ける。

Windowsの同じ `0xe0434352` 表示はテストの未処理例外でも発生する。Applicationログの
イベント1000/1026で実行ファイル名とスタックを確認し、変換本体の終了エラーと区別する。
`PrefabInputSmoke` は修正前の回帰確認で意図的にassertionを失敗させるため、入口で例外を捕捉し、
詳細を標準エラーへ出して終了コード1を返す。テスト失敗の検出は維持し、WERへ未処理例外を渡さない。

終了前にLocalKeyだけを保存し、LocalDBのロックはプロセス終了まで保つ。一時Dataは次回起動時に
孤児として掃除する。ログイベントの解除では実行中のコールバックを待ち、解除済みの呼び出しを
無効化する。Consoleの古いTee参照が残っても、閉じたログへ書き込まない。

## パッケージ出力

一括変換ではワーカー内のワールドを再利用し、保存済みのアバターのルートを入力ごとに破棄する。
GUIとCLIは同じ処理でワーカーを起動する。変換設定と入力パスの一覧はバッチごとのJSONに一度だけ保存し、
ワーカーにはそのパスと開始位置を渡す。多数の相対パスを絶対パスに展開しても、子プロセスの
コマンドライン長は入力件数に依存しない。再開時も元の入力順と重複を保つ。
親プロセスはワーカーの標準入力パイプを開いたままにする。GUIの終了やCLIの強制終了でパイプが閉じると、
ワーカーも終了する。外部から一括変換を打ち切った後に、残りの入力を変換し続けることを防ぐ。
モデルのインポートは待機がタイムアウトしてもバックグラウンドで続く場合がある。
その場合はワーカーを終了し、親プロセスが終了を確認してから残りの入力を新しいワーカーに渡す。
作成済みの出力パスは次のワーカーにも引き継ぐ。タイムアウトした入力は失敗として数える。
ワーカーは終了時に処理件数と出力パスを記録する。正常終了の判定には、終了コード0に加え、
要求件数に対応する結果とパッケージの存在を確認する。初期化中の早期終了もここで検出する。

変換用のGLBとFBXは入力ごとに一時ディレクトリへ準備する。VRMの前処理や追加FBXのコピーの途中で
失敗した場合も後片付けの対象に含める。`--keep-working-files` 指定時はディレクトリを保持し、ログにパスを出す。

現在の出力経路は次の順序である。

1. `Slot.SaveObject(DependencyHandling.CollectAssets)`
2. `RecordHelper.CreateForObject<Record>`
3. `PackageCreator.BuildPackage`

出力先と同じディレクトリの一時ファイルに書き込み、完了後に目的の名前へ移す。
同じ一括変換で出力名が重複した場合は、2件目から ` (2)`、` (3)` の順に空いている名前を使う。
GUIは入力順にジョブを作り、個別設定が不要なVRMが連続するときだけまとめる。
一括変換で作成済みのパスを次のジョブに渡すため、形式が混在しても指定順に連番が付く。

生成後は `--inspect` でRecordPackageを再読込し、スロット、コンポーネント、アセットを確認できる。
