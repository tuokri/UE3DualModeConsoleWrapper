# Releasing

## Development release inputs

Production builds come from the pinned .NET SDK in `global.json`. MinVer derives
the version from tags using the `v` prefix:

- `vX.Y.Z` for a stable release;
- `vX.Y.Z-prerelease` for a prerelease.

Push only complete, reviewed tags. The release workflow validates that the
semantic version in the tag exactly matches the MinVer version and the published
executable version.

## Release workflow

Pushing a matching `v*` tag triggers `.github/workflows/release.yml`.

The workflow first reuses the complete CI workflow. It then downloads the
validated `win-x64` runtime and symbols artifacts and verifies:

- one runtime ZIP and one symbols ZIP;
- the runtime ZIP contains no PDB;
- the symbols ZIP contains the matching PDB;
- every recorded SHA-256 checksum;
- `--help` and `--version` from the extracted package;
- MinVer metadata, executable version, and tag equality.

The workflow stops if a GitHub release already exists for the tag. It never
overwrites an existing release.

## Release assets

A release publishes:

- the self-contained `win-x64` runtime ZIP;
- the matching symbols ZIP;
- `SHA256SUMS.txt`;
- `build-metadata.json`;
- `LICENSE`;
- `README.md`;
- `THIRD_PARTY_NOTICES`, when present.

GitHub's generated source archives remain available automatically. Release notes
are generated from merged pull requests through the GitHub release API.

## Local package verification

Run:

```powershell
pwsh -File scripts/ci/New-WindowsPackage.ps1 -Configuration Release
pwsh -File scripts/ci/Test-ReleaseAssets.ps1 `
  -Tag vX.Y.Z `
  -AssetsPath artifacts/package
```

The package script creates deterministic runtime and symbols ZIPs and records
the binary/PDB association and checksums in `build-metadata.json` and
`SHA256SUMS.txt`.
