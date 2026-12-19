# アバタールートの動的変数

アバタールート直下の水色の `DV` を開くと、名前空間ごとに変数を編集できる。
[AvatarVariables](../src/ResoPon/Conversion/Avatar/AvatarVariables.cs) が固定名の変数を `DV/<名前空間>/<変数名>` に置く。
例えば `Avatar/EyeSwing` は `DV/Avatar/EyeSwing` にある。
`DynamicVariableSpace` は他の枝からも参照できるようにアバタールートに置き、`OnlyDirectBinding=true` とする。

- `DV/Avatar` は ResoPon が生成したアバターの動作に使う。用途と型が一致する変数には [Avatar standard](https://wiki.resonite.com/index.php?title=Avatar_standard&oldid=122513) の名前を使う。
- `DV/modular_avatar` は従来の変数名を使う外部装備向けに、`DV/vrm` は VRM のメタデータの公開に使う。
  この2つのスロットを削除しても ResoPon の機能は動く。
  そこから値を読む外部装備は使えなくなる。`vrm/meta` を削除してもルートの `License` は残る。
- [表情用の名前空間](../src/ResoPon/Conversion/Expressions/ExpressionSpaces.cs)は `Avatar System/Expressions` 以下にある。
  表情の [ProtoFlux](../src/ResoPon/Conversion/Expressions/ExpressionFlux.cs) は `Avatar/HasUser` と `Avatar/HasLocalUser` を読む。

## 固定名

入力とセットアップの条件に応じて次の変数を作る。旧名の列には外部装備から参照できる完全名を示す。

| Avatar の完全名 | 旧名 | 型 | 公開元と用途 |
|---|---|---|---|
| `Avatar/Root` | `modular_avatar/AvatarRoot` | `Slot` | 装着判定を構築するときに、アバタールート自身を公開する。 |
| `Avatar/Systems` | なし | `Slot` | 標準の変数。装着判定や表情などをまとめる `Avatar System` を指す。 |
| `Avatar/Settings` | なし | `Slot` | ResoPon の拡張変数。描画設定か揺れものの設定を作るときに `Avatar Settings` を公開する。 |
| `Avatar/HasUser` | なし | `bool` | 割り当てられた装着者が非 null かつ `GetActiveUserSelf` と一致するときに true。表情と読み込み中の代替表示が読む。 |
| `Avatar/HasLocalUser` | なし | `bool` | 装着者がローカルユーザーのときだけ true。一人称表示、手のレイキャスト除外、表情入力に使う。 |
| `Avatar/EyeSwing` | `modular_avatar/EyeSwing` | `float` | 両目の回転を設定するときに `EyeRotationDriver.MaxSwing` と共有する。初期値は VRM で 4、VRChat で 10。 |
| `Avatar/Proxy.Head` | なし | `Slot` | 頭の骨に加え Head の `AvatarPoseNode` があれば、そのスロットを公開する。代替表示の `VirtualParent` が追従する。 |
| `Avatar/HumanBonePose.head` | なし | `float4x4` | 頭の骨の `LocalToGlobal` を変換時に記録する。代替表示の大きさを決める。 |
| `Avatar/MeshNotLoaded` | なし | `bool` | 対象メッシュの読み込み中だけ **false** を公開する。完了時は変数名を null に戻し、各ドライバーの既定値を使う。 |
| なし | `vrm/meta` | `string` | VRM の `MetaJson` が空白以外のとき、`DV/vrm/meta` の `DynamicField` がルートの `License.CreditString` を公開する。 |

[AvatarSetup](../src/ResoPon/Conversion/Avatar/AvatarSetup.cs) は両手のレイキャストを設定する前に装着判定を作る。
全メッシュが `Both` で表情のない VRM でも、自分が装着している間は両手のコライダーをレイキャストから除外する。
[表情の構築](../src/ResoPon/Conversion/Expressions/ExpressionSystemSetup.cs)でも同じ装着判定を使う。
[読み込み表示](../src/ResoPon/Conversion/Avatar/MeshLoadingSetup.cs)は対象メッシュがあるときに設定する。
[代替表示](../src/ResoPon/Conversion/Avatar/LoadingStandInSetup.cs)の生成だけでは装着判定は作られない。
VRM では `--no-avatar` でも[メタデータ](../src/ResoPon/Formats/Vrm/VrmMetadataSetup.cs)と読み込み表示の処理を通る。

## 揺れものの可変名

[SpringBoneSetup.cs](../src/ResoPon/Conversion/Avatar/SpringBoneSetup.cs) の `Converter.GenerateTemplateControls` は
`Avatar/dynamic_bone_template.<テンプレート名>.<フィールド名>` を組み立てる。
例えば `Avatar/dynamic_bone_template.hair.Damping` は髪の減衰を共有する。
変換時に `DV/Avatar/dynamic_bone_template` の下にグループごとのスロットを作る。
各グループの下に21項目のスロットを作る。髪の減衰は `DV/Avatar/dynamic_bone_template/hair/Damping` の `DynamicValueVariable<float>` で調整する。
DV 側のグループ名は自由に変更できる。変数名は `Avatar Settings/Dynamic Bone Settings` のテンプレート名に連動する。
複製や改名をしたときも設定を共有できるよう、テンプレートと実チェーンに `DynamicField` を残す。
テンプレート側はスロット名、実チェーン側は `ValueField<string>` でテンプレート名を決める。

| 型 | フィールド名 |
|---|---|
| `float` | `Inertia`、`InertiaForce`、`Damping`、`Elasticity`、`Stiffness`、`GrabRadiusTolerance` |
| `bool` | `SimulateTerminalBones`、`DynamicPlayerCollision`、`CollideWithOwnBody`、`CollideWithHead`、`CollideWithBody`、`UseParentSpace`、`UseUserGravityDirection`、`IsGrabbable`、`GrabSlipping`、`GrabTerminalBones` |
| `float3` | `Gravity`、`LocalForce` |
| `VibratePreset` | `HandCollisionVibration`、`GrabVibration` |
| `RootSpace.DefaultSpace` | `Default` |

末尾は `field.Name` を使うため、`GravitySpace.UseParentSpace` と `GravitySpace.Default` は末尾のフィールド名だけを使う。
角度制限を個別に設定する実チェーンは [3項目の共有を省く](avatar-conversion.md#揺れものの共通出力)。

`Avatar/dynamic_bone_activator.DBGroup_<GUID>` はテンプレートごとに生成する **参照専用の名前**。
ResoPon は `bool` のドライバーだけを作り、変数がないときはテンプレートの `Enabled` を false にする。
旧版の `modular_avatar/dynamic_bone_controller` タグは付けない。各コントローラーには `DynamicBoneChain` とテンプレートを選ぶ `ValueField<string>` があり、子に各項目の `DynamicField` がある。

## 旧版との互換性

固定名で旧名を残すのは `modular_avatar/AvatarRoot` と `modular_avatar/EyeSwing`。
前者の `DynamicReference<Slot>` は `Avatar/Root` の `Reference` を指す。
後者の `DynamicField<float>` は `Avatar/EyeSwing` の値を共有する。

次の変数は変換後のアバター内で読まないため、新しいパッケージでは公開しない。
外部装備から参照している場合は、用途に応じて参照先を変更する。

| 公開を終了した名前 | 参照先 |
|---|---|
| `modular_avatar/AvatarWorn` | `Avatar/HasUser` |
| `modular_avatar/AvatarWornLocal` | `Avatar/HasLocalUser` |
| `modular_avatar/HumanBonePose.head` | `Avatar/HumanBonePose.head` |
| `modular_avatar/AvatarPoseNode.Head` | `Avatar/Proxy.Head` |
| `modular_avatar/MeshNotLoaded` | `Avatar/MeshNotLoaded` |
| `modular_avatar/AvatarSettingsRoot` | `Avatar/Settings` |
| `Avatar/BodyNode.Head`、`modular_avatar/HumanBone.head` | `BipedRig` の `BodyNode.Head` |
| `Avatar/User` | 装着者の参照は公開しない。装着の有無だけなら `Avatar/HasUser` を使う。 |

揺れものの各項目も `DV/modular_avatar/dynamic_bone_template/<グループ名>/<項目名>` に旧名を置く。
例えば `modular_avatar/dynamic_bone_template.hair.Damping` を編集すると、髪のテンプレートと実チェーンに反映される。
設定側のテンプレートを改名すると両方の名前空間で変数名が変わる。DV 側のグループ名は変わらない。
設定側の `hair` だけを複製して `bangs` に改名すると、複製先で `Avatar/dynamic_bone_template.bangs.Damping` と
`modular_avatar/dynamic_bone_template.bangs.Damping` を読み書きできる。DV 側に新しいグループは増えない。
`DV/modular_avatar` を削除すると複製先でも旧名の公開が終わり、`Avatar/` の変数は引き続き使える。
`dynamic_bone_activator.DBGroup_<GUID>` は旧版でも外部に値を公開しない入力用の名前で、ドライバーは `Avatar/` を参照する。

`DV/Avatar/Systems` と `DV/Avatar/Settings` の `DynamicReferenceVariable<Slot>` は参照先を改名しても使える。
[パッケージ検査](../src/ResoPon/Conversion/PackageInspector.cs)は `Avatar/Settings` を優先する。
参照を解決できないときは旧名の参照、次にルート直下の標準名を使う。
標準の `Visible` は表示の切り替え用で、読み込み中だけ公開する `MeshNotLoaded` とは用途が異なる。
ローカル装着判定、眼球の回転上限、頭の変換行列、揺れものの設定にも ResoPon 独自の名前を使う。

### 照合範囲

ResoPon の `689ed60` と `v1.0.0-alpha.3` の生成コードで既存名を確認した。
旧版の `modular_avatar` の各固定名または接頭辞と揺れものの接頭辞は
[modular-avatar-resonite の ResoNamespaces.cs](https://github.com/blhsrwznrghfzpr/modular-avatar-resonite/blob/1ec58b5637f85149d0fea4cd5785024118290df9/Resonite~/ResoniteHook/Puppeteer/ResoNamespaces.cs)
にもある。個々の外部装備が参照する範囲は未確認。
Wiki（Resonite Wiki contributors、CC BY-SA 4.0）と同プロジェクト（MIT、Copyright (c) 2025 bd_）は名称、型、用途の照合に限って参照した。
ローカルの reso-decompile（`5b2c91380`）で `DynamicReference<Slot>.TargetReference` の型を調べ、
Resonite `2026.12.17.1160` の実 DLL で検証した。
外部の文章、コード、素材を取り込まず、配布物の通知に変更はない。
