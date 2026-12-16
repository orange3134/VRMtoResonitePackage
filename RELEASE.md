# Release

Releases are published from the local machine because the build needs local
Resonite DLL references.

Prerequisites:

- Install the .NET 11 SDK for Windows x64.
- Install the .NET 11 version of Resonite locally, or pass `-ResonitePath` to point to that installation.
- Install Python 3.10 or later as `python` and GitHub CLI.
- `gh auth login` has already been completed.

## SemVer and Unity distribution

Use a clean checkout of the commit being released. Choose the tag once (examples below).
The script passes the same version to publish.ps1 and the local Unity packager.
It checks the EXE product version, ZIP integrity and package manifest before creating
or pushing a tag. Both assets go into one GitHub Release via `gh release create`.
Development builds default to `0.0.0-dev`. Keep the asset name `ResoPon.exe` for the updater.

```powershell
.\release.ps1 -Tag v1.0.0 -CreateTag -PushTag
.\release.ps1 -Tag v1.1.0-rc.1 -CreateTag -PushTag -Prerelease
```

For an existing tag, check it out and omit both tag switches. Use a new version for
changed code. Prereleases require a suffix and use `--latest=false`. The updater checks
only stable releases, including the final version of an installed release candidate.
Users moving from calendar versions must install the first SemVer build manually.

## VPM

The first command above produces `publish/ResoPon.exe` and
`publish/ResoPon.Unity-1.0.0.zip`. Use `-Output` to change their directory.
To preview just the ZIP without publishing, run `python vpm/package.py v1.0.0`
(output under `.tmp_verify/vpm/`). Run `python -B vpm/test_package.py -v` to test packaging.

If GitHub CLI fails during upload, check the release draft and its assets before
retrying. Only publish a draft with both matching files.

The [shared listing](https://github.com/orange3134/vpm) polls registered repositories
hourly and publishes `jp.pipipigiken.resopon` at https://vpm.pipipigiken.jp/vpm.json.
For an immediate refresh, run Build Repo Listing in orange3134/vpm after upload.
