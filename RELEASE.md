# Release

Releases are published from the local machine because the build needs local
Resonite DLL references.

Prerequisites:

- Install the .NET 11 SDK for Windows x64.
- Install the .NET 11 version of Resonite locally, or pass `-ResonitePath` to point to that installation.
- Install Python 3.10 or later as `python` and GitHub CLI.
- `gh auth login` has already been completed.

## SemVer and Unity distribution

Run from a clean checkout of the release commit with access to origin.
Use `.\release.ps1 -CreateTag -PushTag` to choose a version interactively.
The script reads both local and origin tags without modifying them. It ignores
calendar tags and refuses a duplicate before building. Enter selects the first
choice, 0 cancels, and Custom accepts a version with or without the leading v.
Confirm with y or yes to build and publish. The default answer cancels.

- First release: Stable (`v1.0.0`) is the default.
- After a stable release: Patch is the default. Minor and Major reset the lower
  components. Alpha, Beta and RC start at .1 on the next minor version.
- For `alpha.N`, `beta.N`, or `rc.N`, the default increments the serial number.
  You can also advance to a later stage or choose Stable. Patch targets the
  last stable line when it differs from the final version of the prerelease.
- For other suffixes, check the first choice before pressing Enter.
  For example, after `v1.1.0-rc.preview` the default is the stable release `v1.1.0`.

For unattended releases, use either `-Bump` or `-Tag`. Both skip the menu and
confirmation. Only choices available in the current menu work with `-Bump`.
Use `-Tag` for a different target version. The suffix automatically selects
prerelease mode. The legacy `-Prerelease` switch is optional and requires a suffix.

The script passes the same version to publish.ps1 and the local Unity packager.
It checks the EXE product version, ZIP integrity and package manifest before creating
or pushing a tag. Both assets go into one GitHub Release via `gh release create`.
Development builds default to `0.0.0-dev`. Keep the asset name `ResoPon.exe` for the updater.

```powershell
.\release.ps1 -Tag v1.0.0 -CreateTag -PushTag
.\release.ps1 -CreateTag -PushTag -Bump Patch
.\release.ps1 -CreateTag -PushTag -Bump Alpha
.\release.ps1 -CreateTag -PushTag -Bump Stable
.\release.ps1 -Tag v1.1.0-rc.1 -CreateTag -PushTag
```

For an existing tag, check it out and use only `-Tag vX.Y.Z`. The script stops before
building if the checkout has pending changes or the tag points to a different commit
locally or on origin. Use a new version for changed code.
Prereleases require a suffix and use `--latest=false`. The updater checks
only stable releases, including the final version of an installed release candidate.
Users moving from calendar versions must install the first SemVer build manually.

## VPM

The first command above produces `publish/ResoPon.exe` and
`publish/ResoPon.Unity-1.0.0.zip`. Use `-Output` to change their directory.
To preview just the ZIP without publishing, run `python vpm/package.py v1.0.0`
(output under `.tmp_verify/vpm/`). Run `python -B -m unittest discover -s vpm -v`
to test packaging and tag checks. The tests use a temporary local Git remote.

If GitHub CLI fails during upload, check the release draft and its assets before
retrying. Only publish a draft with both matching files.

For the first stable release, follow the [shared listing instructions](https://github.com/orange3134/vpm#新しいツールを追加する).
Add `orange3134/VRMtoResonitePackage` to `githubRepos` in that repository's `source.json`.
Add the ResoPon link to its `Website/index.html`.

The listing checks registered repositories about once an hour. It skips drafts and prereleases.
For an immediate refresh, run **Build Repo Listing** in `orange3134/vpm` after upload.
Check that `jp.pipipigiken.resopon` in [vpm.json](https://vpm.pipipigiken.jp/vpm.json)
has the same version as the EXE.
