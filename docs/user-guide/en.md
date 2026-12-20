# ResoPon — Upload Your Avatar to Resonite in One Shot!

A tool that makes uploading avatars to Resonite super easy!

Supports VRChat avatar Unitypackages and Prefabs, as well as VRM files. You don't have to use VRoid!

[日本語のドキュメントはこちらです。](ja.md)

This guide describes the current workflow. The expression screenshots show Tolass. The other screenshots are from the initial version, so labels and layouts may differ from the current app.

![BoothImageResoPon.png](assets/hero.png)

## ✨️Setup

Install [Resonite](https://store.steampowered.com/app/2519830/Resonite/?l=japanese) and launch it at least once.

Download the standalone app from [Booth](https://orange3134.booth.pm/items/8515694) or [GitHub Releases](https://github.com/orange3134/VRMtoResonitePackage/releases). The Unity extension includes the app when installed through VPM.

If Resonite isn't detected automatically, open the gear icon in ResoPon and set the "Resonite folder."
The Unity extension also uses the saved Resonite folder.

## 🔰Getting Started

### Standalone app

Launch `ResoPon.exe`.

(On first launch, you may be asked to allow network access because ResoPon starts Resonite's engine during conversion.)

![image.png](assets/start.png)

Drag the avatar file you want to upload onto the ResoPon window. Unitypackage, Prefab, and VRM files are supported.

- VRM 0.x and 1.0 are supported.
- If a `.unitypackage` contains multiple avatars, select the one you want to convert.
- The standalone app can convert `.unitypackage` and `.prefab` files without Unity Editor installed. Select a `.prefab` inside its original Unity project with the related assets and required packages available. The standalone app does not run Modular Avatar or NDMF builds.

Conversion starts. The time required depends on your avatar and PC.
The resulting `.resonitepackage` is saved next to the input file by default. To change this, open the gear icon and set the "Output folder."

![image.png](assets/converting.png)

Once conversion finishes, launch Resonite, enter a world, and drag the icon on screen into the Resonite window.

![image.png](assets/import-to-resonite.png)

### Unity extension

In a project with the VRChat SDK, [add ResoPon with ALCOM or VCC](https://github.com/orange3134/VRMtoResonitePackage/blob/main/docs/unity-extension.md#unity-拡張を-vpm-でインストールする). For a [manual installation](https://github.com/orange3134/VRMtoResonitePackage/blob/main/docs/unity-extension.md#unity-拡張を手動でインストールする), use matching versions of the extension and EXE.

Add a VRChat Avatar Descriptor to the avatar root. You can convert a scene object directly, including unsaved meshes and materials.
Save any changes to custom FX Controllers, clips, and Avatar Masks before converting. NDMF may save modified assets during conversion.

**Start Conversion** saves the settings shared with the standalone app. **Disable avatar protection** and **Skip avatar setup** apply only to this conversion. Skipping setup also omits protection and expressions.

1. Right-click the avatar root in **Hierarchy** or a Prefab in **Project** and choose **ResoPon**. If you open **Tools → ResoPon** instead, drag the avatar into the **GameObject** field.
2. Open **Conversion Options** to change the settings. If you leave **Output folder** blank, ResoPon saves the package beside the Prefab or in `ResoPon/` at the project root for a scene object.
3. Click **Start Conversion**. If NDMF is installed, it runs Manual Bake on a copy of the avatar so the conversion includes changes made by Modular Avatar and other plugins.
4. When conversion finishes, click **Show in Explorer**. Enter a world in Resonite and drag the generated `.resonitepackage` into the Resonite window.

### Equip and save your avatar

![image.png](assets/imported-avatar.png)

Click the avatar and choose "Equip Avatar."

![image.png](assets/equip-avatar.png)

It's on! Open your inventory and use "Save Current Avatar" to keep it.

![Tolass equipped in Resonite](assets/equipped-avatar.png)

![image.png](assets/save-avatar.png)

Enjoy Resonite with your favorite avatar!

## ☺️Changing Expressions

Open the context menu while wearing or holding the avatar.
(Quest: B/Y button　Index: B button　Desktop: mouse wheel button)

Press `Expressions` → `Select expression`.

![Expressions menu with Select expression, Hand gestures, and Reset](assets/expression-menu.png)

Tap the expression you want to switch to. If there are nine or more, choose from `Group 1`, `Group 2`, and so on.
The selected expression and its group appear in green.
Your selection stays active. Tap the same expression again or use `Reset` under `Expressions` to release it.
Equipping the avatar resets the expression you chose while holding it.
The example below shows Tolass's `Group 1`. Expression names and counts depend on the avatar.

![Expressions in Tolass's Group 1](assets/select-expression.png)

### Keyboard controls

Wear the avatar to change expressions with the keyboard or hand gestures.
Use `Shift + numpad 0–7` to change the expression assigned to the left hand, and `Ctrl + numpad 0–7` to change the expression assigned to the right hand.

The numpad numbers correspond to these hand gestures:

| Number | Hand gesture |
|---|---|
| 0 | Neutral |
| 1 | Fist |
| 2 | HandOpen |
| 3 | FingerPoint |
| 4 | Victory |
| 5 | RockNRoll |
| 6 | HandGun |
| 7 | ThumbsUp |

The standard VRM assignments are 3 for sadness, 4 for joy, 5 for anger, 6 for surprise, and 7 for relaxation.

## ⚠Notes

Please carefully review the usage terms and license info of the avatar and assets you're using, along with Resonite's Terms of Use and EULA, and follow the rules.

Resonite policies
[https://resonite.com/policies/index.html](https://resonite.com/policies/index.html)

## ❓️Q&A

### Is the uploaded avatar private to me? (Can other people save it?)

By default, avatar setup adds protection that prevents others from saving your avatar. If you skip setup or the rig lacks required humanoid bones, the package is saved without protection. The Unity extension warns you about missing bones when conversion finishes.

You can also make it usable by anyone by choosing "Do not add avatar protection" from the gear icon in the app.

### I want to use the avatar at its original size (so it doesn't get huge when I reset scale after equipping)

Turn on "Keep the avatar's original scale" from the gear icon in the app, then convert.

### Parts of my avatar glow in dark areas

Semi-transparent materials (MToon's AlphaMode set to Transparent) get converted this way.

Because of how XiexeToon works, it's hard to have both semi-transparency and shadow reception at once, so semi-transparency is prioritized.

You can choose how this is handled during conversion by turning on the following setting from the gear icon in the app.

Enable **Choose how to convert transparent materials** to select `Alpha` or `Cutout` for each eligible material. Each conversion starts with `Alpha` selected.

This applies to transparent MToon materials in VRM files and materials that convert to Alpha in VRChat avatars. The standalone app lists UnityPackage and Prefab materials by asset path. The Unity extension shows a number, the material name, and the asset path if available. Use the number to distinguish unsaved or baked materials with identical names.

Choose Cutout to stop those parts from glowing. (In exchange, transparency becomes binary — fully transparent or fully opaque.)

![image.png](assets/transparency-setting-en.png)

![image.png](assets/transparency-mode-en.png)

### Conversion failed / it converted but doesn't work right in Resonite

Please post the following in the [ResoPon thread](https://discord.com/channels/1155744905604366489/1514226522813239346) on the [Resonite Japan Discord](https://discord.gg/pvjt2BDMRG).

- The avatar you tried to convert
- What isn't working
- The log file (in `UserSettings/ResoPon/Logs/` in your Unity project or in `Logs/` next to the standalone EXE)

If conversion fails in Unity and a log is available, click **Open log**.
In the standalone app, click **Open log folder** at the bottom of Settings or on the conversion failure screen.
If some inputs failed, you can still drag the icon into Resonite to import the packages that were saved.

### How do I upload a face-tracking-compatible avatar?

Turn on "Generate face-tracking drivers" from the gear icon in the app.

The avatar needs shape keys that meet Resonite's face-tracking requirements.

### There's no Expressions button in the context menu

Check that "Do not generate an expression menu" is off in the gear settings, then convert and import the avatar again.
The menu is also omitted if there are no importable facial expressions.

"Do not generate an expression menu" only omits the menu. Hand gestures and keyboard expression controls remain available.

## License

MIT license

## Special Thanks

Contributors

yoshi1123\_

Claude Fable 5

Claude Opus 4.8

ChatGPT GPT5.5

Logo

YOUR

Everyone who joined the testing

All the avatar creators
