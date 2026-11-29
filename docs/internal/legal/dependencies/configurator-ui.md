# Configurator UI Dependency Transfer Record

> **Audience:** Maintainers and release reviewers
> **Status:** Active dependency transfer record; Desktop distribution follow-up deferred
> **Owner:** Platform/Ops
> **Last Verified:** 2026-11-29
> **Source Anchors:** `Directory.Packages.props`, `src/Configurator.Desktop/packages.lock.json`

## Reviewed Components

| Component | Version | Role | Terms |
|---|---|---|---|
| Spectre.Console | 0.57.2 | CLI human rendering | MIT |
| Spectre.Console.Cli | 0.56.1 | CLI grammar | MIT |
| Spectre.Console.Ansi | 0.57.2 | Transitive CLI rendering | MIT |
| Avalonia | 12.1.3 | Explicit XAML build and native framework dependency | MIT |
| Avalonia.Desktop | 12.1.3 | Native desktop runtime | MIT |
| Avalonia.Themes.Fluent | 12.1.3 | Native controls and theme | MIT |
| Avalonia.Angle.Windows.Natives | 2.1.27548.20260419 | Windows rendering assets in the restore graph | BSD-3-Clause |
| Avalonia.Headless | 12.1.3 | Test-only real-control harness | MIT |
| Avalonia.Fonts.Inter | 12.1.3 | Headless harness dependency; not shipped | MIT package metadata |
| MudBlazor | 9.7.0 | Browser controls and local theme assets | MIT |

The source review records permissive component terms applicable to the MIT utility. The transfer preserves those terms; it is not a new native-host support claim. They do not transfer
third-party ownership to ISLAMU. Preserve every shipped component's copyright,
license conditions and disclaimer. ANGLE additionally prohibits unauthorized
endorsement using the named companies or contributors.

## ANGLE File-License Metadata

The exact ANGLE package stores its terms in `LICENSE` rather than an SPDX
expression. The installed file contains the three BSD redistribution and
non-endorsement conditions. The dependency-policy entry records that
classification for **2.1.27548.20260419 only**; it is not a general license
bypass or approval of future versions.

The generated lock records package SHA-512:

`l17nI3XVDN3oMnpjf2pnmJg0YTwK4m6NLsn/itAjDMdObTFxN77D5F1M9sRMSfViSY3KKcse1ROczwgoWLJsnA==`

This metadata decision does not establish Windows runtime or protected-save
support. Windows/macOS file output remains disabled pending native host
permission evidence.

## Native Closure And Distribution Gate

The desktop lock resolves a coherent SkiaSharp 3.119.4 and HarfBuzzSharp
8.3.1.3 family, including the matching native assets. Central versions used
by other independently hosted projects are not proof of the desktop's actual
runtime versions. Review the desktop lock and published RID dependency
manifest, not only `Directory.Packages.props`.

Each published target must exclude other targets, Event adapters, platform clients
and unapproved telemetry. Native asset presence is RID-specific: a restore
graph containing Windows or WebAssembly packages does not imply those files
ship in the Linux executable. Retain the third-party license material with
the distribution; a passing metadata validator alone is insufficient release
evidence.

The headless harness and its font dependency remain private test dependencies.
Native release-contract tests reject both packages in a shipped target's
dependency manifest. This record does not authorize moving test fonts into
application assets or changing their upstream font terms.

## Desktop SukiUI development hold

The Desktop development graph pins `SukiUI` and resolves `SukiUI.Motion` at
`7.0.2-nightly20261121.525`, pins `Material.Icons.Avalonia` at `3.0.2` with
`Material.Icons` at `3.0.2`, and aligns `Avalonia.Themes.Simple` with Avalonia
`12.1.6`. The product and its two Desktop harness locks record the exact
NuGet content hashes. The library packages declare MIT; that declaration is
not clearance for their embedded artwork, fonts, or icon vectors.

**Development only; do not distribute a Desktop package with this closure.**
`SukiUI.dll` contains the extractable Icons8 image
`Content/Images/icons8-file-explorer-new-48.png`, SHA-256
`0c3249eff3e91db5cd7830d42cc0119dbece86b8185683ca7202ae922bd60252`.
The image matches the blob at SukiUI revision
`f636e09dea8f950ab28da4d66b61d544fedbcdc5`. No asset-specific redistribution
grant was verified. Local development retains the official artifact as-is;
do not copy the image, substitute a fork, or treat a metadata check as clearance.

The packaged fonts' own name tables identify Roboto Regular and Medium
`2.137` as Apache-2.0 and the five Quicksand `3.006` faces as SIL OFL 1.1
with reserved font name `Quicksand`. The exact Material Design Icons corpus
and applicable terms, any remaining asset provenance, and reviewed notices
must be reconciled before release along with the image. See the
[Desktop provider responsibility assessment](../../../../islamic-value-sensitive-design/workstreams/i-vsd-desktop-sukiui-adoption.md#ivsd-f002--exact-dependency-and-embedded-asset-attribution).

## Source Register And Independent Design

Accessed 2026-09-30; only package/interface facts and legal terms were used.
No external implementation source, tests, snippets or UI assets were copied.
The implementation follows repository Core operations, framework-neutral
workspace state and the shared protected-output adapter.

- [Spectre.Console metadata](https://api.nuget.org/v3-flatcontainer/spectre.console/0.57.2/spectre.console.nuspec)
- [Spectre.Console.Cli metadata](https://api.nuget.org/v3-flatcontainer/spectre.console.cli/0.56.1/spectre.console.cli.nuspec)
- [Avalonia.Desktop metadata](https://api.nuget.org/v3-flatcontainer/avalonia.desktop/12.1.3/avalonia.desktop.nuspec)
- [Avalonia Fluent theme metadata](https://api.nuget.org/v3-flatcontainer/avalonia.themes.fluent/12.1.3/avalonia.themes.fluent.nuspec)
- [Avalonia headless metadata](https://api.nuget.org/v3-flatcontainer/avalonia.headless/12.1.3/avalonia.headless.nuspec)
- [Headless font package metadata](https://api.nuget.org/v3-flatcontainer/avalonia.fonts.inter/12.1.3/avalonia.fonts.inter.nuspec)
- [ANGLE package license](https://www.nuget.org/packages/Avalonia.Angle.Windows.Natives/2.1.27548.20260419/license)

## Browser UI dependency decision

MudBlazor `9.7.0` is pinned in central package versions and resolved by native
NuGet restore. Package metadata declares MIT, upstream repository
`https://github.com/MudBlazor/MudBlazor`, revision
`eba929f63366edee9ff916fee748148bb7921a87`. Its .NET 10 dependency closure
includes ASP.NET Core components and Microsoft.Extensions.Localization.
Generated package locks record exact closure and content hashes.

The local component CSS/JavaScript assets are shipped through static web assets;
no CDN/font request is required. The dependency's MIT copyright and permission
notice must remain in assembled distribution notices. This addition is
compatible with the existing MIT utility distribution; it does not relicense
the library or authorize copying its implementation source. The package LICENSE
states `Copyright (c) 2021 MudBlazor`; package metadata identifies Copyright 2026
MudBlazor. Preserve the package's own notice through the generated notice owner.

Event first-party transfer rights are separately recorded in
[Browser UI provenance](../../extraction/BROWSER_UI_TRANSFER.md). Official
[installation documentation](https://mudblazor.com/getting-started/installation)
supplies only public facts about AddMudServices, providers and local asset paths.
No source snippets or remote fonts are incorporated.

## Curated store icon notice

The curated `ISLAMU Event` store entry embeds an offline `128×128` PNG
representation (`data:image/png;base64,...`) derived from
`islamu-logo-text-only-v2-square.png`, licensed under **CC BY 4.0** by Amir
Akrari (`Draft ISLAMU logo by Amir Akrari, licensed under CC BY 4.0.`). Both the
machine-validated `iconLicense` / `iconAttribution` metadata in
`store/islamu-event/curation.json` and `THIRD-PARTY-NOTICES.md` preserve that
attribution without relicensing the asset or bundling external fonts.
