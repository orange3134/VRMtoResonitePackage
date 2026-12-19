# アバタールートの動的変数

アバタールート直下の水色の `DV` を開くと、名前空間ごとに変数を編集できる。
[AvatarVariables](../src/ResoPon/Conversion/Avatar/AvatarVariables.cs) が固定名の変数を `DV/<名前空間>/<変数名>` に置く。
例えば `Avatar/EyeSwing` は `DV/Avatar/EyeSwing` にある。
`DynamicVariableSpace` は他の枝からも参照できるようにアバタールートに置き、`OnlyDirectBinding=true` とする。

- `DV/Avatar` は ResoPon が生成したアバターの動作に使う。変数名のうち `/` より後ろは旧版と同じ。
- `DV/modular_avatar` は従来の変数名を使う外部装備向けに、`DV/vrm` は VRM のメタデータの公開に使う。
  この2つのスロットを削除しても ResoPon の機能は動く。
  そこから値を読む外部装備は使えなくなる。`vrm/meta` を削除してもルートの `License` は残る。
- [表情用の名前空間](../src/ResoPon/Conversion/Expressions/ExpressionSpaces.cs)は `Avatar System/Expressions` 以下にある。
  表情の [ProtoFlux](../src/ResoPon/Conversion/Expressions/ExpressionFlux.cs) がルートから読むのは `AvatarWorn` と `AvatarWornLocal`。

## 固定名

入力とセットアップの条件に応じて次の変数を作る。表の `Avatar/` で始まる6項目は、
接頭辞を `modular_avatar/` に替えた旧名でも同じ型と公開条件で参照できる。

| 完全名 | 型 | 公開元と用途 |
|---|---|---|
| `modular_avatar/AvatarRoot` | `Slot` | 装着判定を構築するときに、ルート自身への参照を公開する。 |
| `modular_avatar/AvatarSettingsRoot` | `Slot` | 描画、揺れもの、読み込み表示のいずれかが設定スロットを用意すると、`Avatar Settings` への参照を公開する。 |
| `Avatar/AvatarWorn` | `bool` | `Avatar Root Identification` で装着者が非 null かつ `GetActiveUserSelf` と一致すると true。表情と読み込み中の代替表示が読む。 |
| `Avatar/AvatarWornLocal` | `bool` | 同じ装着条件に加え `IsLocalUser` が true のときだけ true。一人称表示、手の当たり判定のレイキャスト除外、表情入力に使う。 |
| `Avatar/EyeSwing` | `float` | 両目の回転を設定するときに `DV/Avatar/EyeSwing` と `EyeRotationDriver.MaxSwing` が共有する。初期値は VRM で 4、VRChat で 10。 |
| `modular_avatar/HumanBone.head` | `Slot` | 読み込み表示の設定時に `BipedRig[BodyNode.Head]` があれば、頭の骨自身を公開する。 |
| `Avatar/HumanBonePose.head` | `float4x4` | 同じ頭の骨の `LocalToGlobal` を変換時に記録する。代替表示の大きさを決める。 |
| `Avatar/AvatarPoseNode.Head` | `Slot` | 頭の骨に加え Head の `AvatarPoseNode` があれば、そのスロットを公開する。代替表示の `VirtualParent` が追従する。 |
| `Avatar/MeshNotLoaded` | `bool` | 対象メッシュの読み込み中だけ `Mesh loaded check` が変数名を設定して **false** を公開する。完了時は変数名を null に戻し、各ドライバーの既定値を使う。 |
| `vrm/meta` | `string` | VRM の `MetaJson` が空白以外のとき、`DV/vrm/meta` の `DynamicField` がルートの `License.CreditString` を公開する。 |

[AvatarSetup](../src/ResoPon/Conversion/Avatar/AvatarSetup.cs) の装着判定は一人称表示や[表情の構築](../src/ResoPon/Conversion/Expressions/ExpressionSystemSetup.cs)から呼ばれる。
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
`modular_avatar/dynamic_bone_controller` はスロットのタグ。

## 旧版との互換性

旧版の変数を読む装備では `modular_avatar/` をそのまま使える。新しい装備には `Avatar/` を推奨する。
例えば `modular_avatar/EyeSwing` と `Avatar/EyeSwing` は同じ値を共有する。
`modular_avatar/MeshNotLoaded` も読み込み完了時に公開を終了する。

揺れものの各項目も `DV/modular_avatar/dynamic_bone_template/<グループ名>/<項目名>` に旧名を置く。
例えば `modular_avatar/dynamic_bone_template.hair.Damping` を編集すると、髪のテンプレートと実チェーンに反映される。
設定側のテンプレートを改名すると両方の名前空間で変数名が変わる。DV 側のグループ名は変わらない。
`dynamic_bone_activator.DBGroup_<GUID>` は旧版でも外部に値を公開しない入力用の名前で、ドライバーは `Avatar/` を参照する。

[パッケージ検査](../src/ResoPon/Conversion/PackageInspector.cs)は両方の名前空間を検出し、
引き続き `modular_avatar/AvatarSettingsRoot` から設定スロットを特定する。

Resonite Wiki の [Avatar standard](https://wiki.resonite.com/index.php?title=Avatar_standard&oldid=122513) に合わせて
`Avatar/` を含む完全名を使う。個別の変数名には ResoPon 独自のものを含む。
`Avatar/AvatarWorn` は装着者とアクティブユーザーの一致も調べるため、提案の `Avatar/HasUser` とは条件が異なる。
公開専用の `modular_avatar/AvatarRoot` と `modular_avatar/HumanBone.head` は従来の名前のまま残る。

### 照合範囲

ResoPon の `689ed60` と `v1.0.0-alpha.3` の生成コードで既存名を確認した。
旧版の `modular_avatar` の各固定名または接頭辞と揺れものの接頭辞は
[modular-avatar-resonite の ResoNamespaces.cs](https://github.com/blhsrwznrghfzpr/modular-avatar-resonite/blob/1ec58b5637f85149d0fea4cd5785024118290df9/Resonite~/ResoniteHook/Puppeteer/ResoNamespaces.cs)
にもある。個々の外部装備が参照する範囲は未確認。
Wiki（Resonite Wiki contributors、CC BY-SA 4.0）と同プロジェクト（MIT、Copyright (c) 2025 bd_）は名称、型、用途の照合に限って参照した。
外部の文章、コード、素材を取り込まず、配布物の通知に変更はない。
