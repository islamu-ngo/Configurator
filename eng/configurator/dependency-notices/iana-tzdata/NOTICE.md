# IANA Time Zone Database: names-only data

Configurator includes 598 exact identifiers from IANA tzdata release `2026f`.
The implementation team verified the data-only archive, selected its Zone
and Link names, and reviewed the data-file terms for this implementation.
Independent pre-merge and release review remain separate.

Source: [IANA tzdata 2026f release](https://www.iana.org/time-zones/releases/2026f).
The input was the [data-only `tzdata2026f.tar.gz` archive](https://data.iana.org/time-zones/releases/tzdata2026f.tar.gz),
with the [release-specific `LICENSE`](https://data.iana.org/time-zones/tzdb-2026f/LICENSE)
verified against the archive.

| Input | SHA-256 |
|---|---|
| Original data-only archive | `01b4a91cec5167ed48c11e8ab78f2048cead78ce94b0cafcad0ae8c5a3044d3d` |
| Repository names list | `8725722643bf1f4ff4fc4b22268ade98b6fae047a86897219c3a13d4c4ced93d` |

The archive's `version` file reports `2026f`. Its `LICENSE` declares the
selected data files public domain. The BSD exception for `date.c`,
`newstrftime.3`, and `strftime.c` does not apply to the selected files.
Configurator retains no upstream code, comments, rules, offsets, or
transition data. Its own generator and matcher are first-party code.

## Reproduce offline

Given a local copy of the pinned archive, verify its hash above before
processing it. The following extraction keeps only `Zone` column 2 and
`Link` column 3 from the selected data files:

```bash
set -o pipefail
tar -xOzf "$archive" africa antarctica asia australasia europe northamerica \
  southamerica etcetera factory backward \
  | LC_ALL=C awk '$1 == "Zone" { print $2 } $1 == "Link" { print $3 }' \
  | LC_ALL=C sort -u > "$TMPDIR/tzdata-zones.txt"
sha256sum "$TMPDIR/tzdata-zones.txt"
```

From the repository root, regenerate and check the C# data table with the
repository SDK. Neither command needs the archive or contacts the network
once local SDK restore assets exist.

```bash
dotnet run --file eng/configurator/GenerateZoneNames.cs --no-restore -- --write
dotnet run --file eng/configurator/GenerateZoneNames.cs --no-restore -- --check
```

Pin a new release, repeat the provenance review, and regenerate deliberately
to update the set. The runtime validates identifiers only; the bundled list
does not compute time-zone offsets or conversions.
