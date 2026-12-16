# Release

Releases are published from the local machine because the build needs local
Resonite DLL references.

Prerequisites:

- Install the .NET 11 SDK for Windows x64.
- Install the .NET 11 version of Resonite locally, or pass `-ResonitePath` to point to that installation.
- GitHub CLI is installed.
- `gh auth login` has already been completed.

## SemVer and Unity distribution

Use a clean checkout of the commit being released. Choose the tag once (examples below).
The script passes its version to publish.ps1 and checks the EXE product version before upload.
Development builds default to `0.0.0-dev`. Keep the asset name `ResoPon.exe` for the updater.

```powershell
.\release.ps1 -Tag v1.2.3 -CreateTag -PushTag
.\release.ps1 -Tag v1.3.0-rc.1 -CreateTag -PushTag -Prerelease
```

For an existing tag, check it out and omit both tag switches. Use a new version for
changed code. Prereleases require a suffix and use `--latest=false`. The updater checks
only stable releases, including the final version of an installed release candidate.
Users moving from calendar versions must install the first SemVer build manually.

## VPM

Run `python vpm/package.py v1.2.3` from the tag to preview the ZIP under
`.tmp_verify/vpm/` (Python 3.10+). For immutable releases, attach that ZIP and
the matching EXE built with `.\publish.ps1 -Version 1.2.3` to the draft before
publishing. Include a link to the matching EXE in the release notes.

The release workflow checks ResoPon.exe and attaches the matching Unity ZIP.
Retries verify existing ZIP bytes and reject conflicts. Never reuse a version.
The [shared listing](https://github.com/orange3134/vpm) polls registered repositories
hourly and publishes `jp.pipipigiken.resopon` at https://vpm.pipipigiken.jp/vpm.json.
For an immediate refresh, run Build Repo Listing in orange3134/vpm after upload.
