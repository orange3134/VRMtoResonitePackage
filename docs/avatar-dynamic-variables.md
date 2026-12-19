# アバタールートの動的変数

ResoPon がアバタールートに作る `DynamicVariableSpace` は `modular_avatar` と `vrm` の2種類で、どちらも `OnlyDirectBinding=true`。
ルート自身に付く変数は `modular_avatar/AvatarRoot`。子スロットから同じ名前空間に登録する変数も下表に含めた。
[表情用の名前空間](../src/ResoPon/Conversion/Expressions/ExpressionSpaces.cs)は `Avatar System/Expressions` 以下にある。
表情の [ProtoFlux](../src/ResoPon/Conversion/Expressions/ExpressionFlux.cs) がルートから読むのは `AvatarWorn` と `AvatarWornLocal`。

## 固定名

入力とセットアップの条件に応じて次の変数を作る。読み手だけがあって変数が存在しない場合もある。

| 完全名 | 型 | 公開元と用途 |
|---|---|---|
| `modular_avatar/AvatarRoot` | `Slot` | 装着判定を構築するときに、ルート自身への参照を公開する。 |
| `modular_avatar/AvatarSettingsRoot` | `Slot` | 描画、視線、揺れもの、読み込み表示のいずれかが設定スロットを用意すると、`Avatar Settings` が自身を参照する。 |
| `modular_avatar/AvatarWorn` | `bool` | `Avatar Root Identification` で装着者が非 null かつ `GetActiveUserSelf` と一致すると true。表情と読み込み中の代替表示が読む。 |
| `modular_avatar/AvatarWornLocal` | `bool` | 同じ装着条件に加え `IsLocalUser` が true のときだけ true。一人称表示、手の当たり判定のレイキャスト除外、表情入力に使う。 |
| `modular_avatar/EyeSwing` | `float` | 両目の回転を設定するときに `Avatar Settings/Eye Swing` と `EyeRotationDriver.MaxSwing` が共有する。初期値は VRM で 4、VRChat で 10。 |
| `modular_avatar/HumanBone.head` | `Slot` | 読み込み表示の設定時に `BipedRig[BodyNode.Head]` があれば、頭の骨自身を公開する。 |
| `modular_avatar/HumanBonePose.head` | `float4x4` | 同じ頭の骨の `LocalToGlobal` を変換時に記録する。代替表示の大きさを決める。 |
| `modular_avatar/AvatarPoseNode.Head` | `Slot` | 頭の骨に加え Head の `AvatarPoseNode` があれば、そのスロットを公開する。代替表示の `VirtualParent` が追従する。 |
| `modular_avatar/MeshNotLoaded` | `bool` | 対象メッシュの読み込み中だけ `Mesh loaded check` が **false** を公開する。完了時は変数名を null に戻し、各ドライバーの既定値を使う。 |
| `vrm/meta` | `string` | VRM の `MetaJson` が空白以外のとき、`VRM Metadata` の `DynamicField` がルートの `License.CreditString` を公開する。 |

[AvatarSetup](../src/ResoPon/Conversion/Avatar/AvatarSetup.cs) の装着判定は一人称表示や[表情の構築](../src/ResoPon/Conversion/Expressions/ExpressionSystemSetup.cs)から呼ばれる。
[読み込み表示](../src/ResoPon/Conversion/Avatar/MeshLoadingSetup.cs)は対象メッシュがあるときに設定する。
[代替表示](../src/ResoPon/Conversion/Avatar/LoadingStandInSetup.cs)の生成だけでは装着判定は作られない。
VRM では `--no-avatar` でも[メタデータ](../src/ResoPon/Formats/Vrm/VrmMetadataSetup.cs)と読み込み表示の処理を通る。

## 揺れものの可変名

[SpringBoneSetup.cs](../src/ResoPon/Conversion/Avatar/SpringBoneSetup.cs) の `Converter.GenerateTemplateControls` は
`modular_avatar/dynamic_bone_template.<テンプレート名>.<フィールド名>` を組み立てる。
例えば `modular_avatar/dynamic_bone_template.hair.Damping` は髪の減衰を共有する。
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

`modular_avatar/dynamic_bone_activator.DBGroup_<GUID>` はテンプレートごとに生成する **参照専用の名前**。
ResoPon は `bool` のドライバーだけを作り、変数がないときはテンプレートの `Enabled` を false にする。
`modular_avatar/dynamic_bone_controller` はスロットのタグ。

## Avatar standard への対応案

以下は未実装。Resonite Wiki の [Avatar standard](https://wiki.resonite.com/index.php?title=Avatar_standard&oldid=122513) はコミュニティ提案で、`Avatar/` を含む完全名での接続を求めている。
標準の意味と型が一致する項目から `Avatar` を追加し、既存の名前を使う装備や設定との互換性を保つ。

| 候補 | 既存名との関係 |
|---|---|
| `Avatar/Root` | `modular_avatar/AvatarRoot` と同じルートを参照する。 |
| `Avatar/BodyNode.Head` | `modular_avatar/HumanBone.head` と同じリグの頭を参照する。他の部位は別途追加する。 |
| `Avatar/User`、`Avatar/HasUser` | 装着者の参照とその非 null 判定を公開する。`AvatarWorn` と `AvatarWornLocal` は追加条件があるため別に維持する。 |
| `Avatar/Proxy.Head` | Head のプロキシへの参照を確認できた場合に限る。`AvatarPoseNode.Head` という名前だけでは判断できない。 |
| `Avatar/Systems` | システムの配置先を別途決める。`AvatarSettingsRoot` が指す設定スロットと `Avatar System` は別のスロット。 |

`EyeSwing`、`HumanBonePose.head`、`MeshNotLoaded`、揺れもの、`vrm/meta` には提案中に同じ用途の標準名がない。
これらの既存名を維持し、特に書き換え可能な設定の保存先を二重に作らない。
`MeshNotLoaded` を常時存在する `Avatar/Visible` に置き換えると、読み込み後に各描画設定へ戻る動作が変わる。

`AvatarSetup.SetupFirstPersonVisibility` と `ApplyFirstPersonAutoAsync` は最初に見つけた名前空間を
`modular_avatar` に改名する。`Avatar` の追加前に、両方で名前を指定して検索する必要がある。
[保存処理](../src/ResoPon/Conversion/Converter.cs)と[パッケージ検査](../src/ResoPon/Conversion/PackageInspector.cs)も
`modular_avatar/AvatarSettingsRoot` で設定スロットを識別する。

### 照合範囲

ResoPon の `689ed60` と `v1.0.0-alpha.3` の生成コードで既存名を確認した。
`modular_avatar` の各固定名または接頭辞と揺れものの接頭辞は
[modular-avatar-resonite の ResoNamespaces.cs](https://github.com/blhsrwznrghfzpr/modular-avatar-resonite/blob/1ec58b5637f85149d0fea4cd5785024118290df9/Resonite~/ResoniteHook/Puppeteer/ResoNamespaces.cs)
にもある。個々の外部装備が参照する範囲は未確認。
Wiki（Resonite Wiki contributors、CC BY-SA 4.0）と同プロジェクト（MIT、Copyright (c) 2025 bd_）は名称、型、用途の照合に限って参照した。
外部の文章、コード、素材を取り込まず、配布物の通知に変更はない。
