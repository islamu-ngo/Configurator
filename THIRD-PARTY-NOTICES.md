# Third-Party Notices

The root MIT license covers ISLAMU-owned Configurator material under the Project
Steward's explicit transfer direction. It does not replace component licenses,
copyright notices or disclaimers. Preserve the original license material from
each conveyed NuGet/native artifact with distributions.

## IANA time-zone identifiers

Configurator includes 598 exact zone and link names from the public-domain
data files in IANA tzdata `2026f` for offline name validation. It includes
no tzdata code, transition rules, or BSD-exception files. The terms for the
selected data files are stated in the [2026f LICENSE](https://data.iana.org/time-zones/tzdb-2026f/LICENSE).
The implementation team's provenance record identifies these inputs:

| Input | SHA-256 |
|---|---|
| IANA [data-only `tzdata2026f.tar.gz`](https://data.iana.org/time-zones/releases/tzdata2026f.tar.gz) | `01b4a91cec5167ed48c11e8ab78f2048cead78ce94b0cafcad0ae8c5a3044d3d` |
| Derived Configurator names list | `8725722643bf1f4ff4fc4b22268ade98b6fae047a86897219c3a13d4c4ced93d` |

For the extraction recipe, see `eng/configurator/dependency-notices/iana-tzdata/NOTICE.md`
in the source repository.

## Official Terminal.Gui and embedded assets

Terminal packages use official `Terminal.Gui` `2.5.0` under MIT, retaining
Copyright 2007-2011 Novell Inc and Copyright 2017 Microsoft Corp.
Its transitive `TextMateSharp` and `TextMateSharp.Grammars` `2.0.4` retain
Daniel Peñalba's MIT terms. Embedded grammars, snippets and themes also retain
their original MIT, Apache, BSD and permissive TextMate Bundle terms; the NuGet
MIT label does not replace those component licenses.

The published `dependency-notices/` tree retains upstream package metadata,
Terminal.Gui and TextMateSharp licenses, and the reviewed grammar/theme notice
supplement. `Onigwrap` `1.0.11` already supplies its own
`THIRD-PARTY-NOTICES.TXT`, including the native Oniguruma BSD notice; that file
is retained unchanged. Keep the complete notice tree with distributions.

Reviewed supplemental text lives in `eng/configurator/dependency-notices/` and
is matched to exact restored package versions and canonical NuGet content
hashes. It contains license material only, not vendored implementation or asset
source. See the [decision, source register and history](docs/internal/TERMINAL_GUI_DEPENDENCY.md).

## Native and client framework closure

Native encrypted-profile operations use `jose-jwt` `5.3.0` under MIT, retaining
Copyright (c) 2014-2024 dvsekhvalnov. The native notice generator retains its
original `LICENSE` and package metadata with each consuming distribution.
The [profile dependency record](docs/internal/legal/dependencies/encrypted-local-profiles.md)
binds the reviewed archive, original terms and update ownership. The isolated
Browser profile worker uses `jose` `6.2.17` under MIT, retaining Copyright (c)
2018 Filip Skokan. Its generated `profile-worker/vendor/profile-crypto.LICENSE.txt`
preserves the complete original permission notice and warranty disclaimer.
Keep it and the exact asset manifest with the worker bundle. The root MIT
license does not replace these terms; no npm, Node or Bun executable ships
in this static asset.

Shared cryptographic operations use `BouncyCastle.Cryptography` `2.7.0` under
MIT, copyright 2000–2026 The Legion of the Bouncy Castle Inc. Its original
license is retained in the package notice tree and the hash-bound supplemental
notice directory. It has no transitive package dependencies. See the
[cryptography contract](docs/internal/SECRET_CRYPTOGRAPHY.md) for the source
register, exact package identity and qualification limits.

The transferred dependency review records Spectre.Console `0.57.2`,
Spectre.Console.Cli `0.56.1`, Spectre.Console.Ansi `0.57.2`, and Avalonia
`12.1.3` framework/Desktop/Fluent/Headless packages under MIT package terms.
Avalonia ANGLE Windows native assets `2.1.27548.20260419` retain BSD-3-Clause
redistribution, disclaimer and non-endorsement obligations.

Desktop's resolved SkiaSharp `3.119.4` and HarfBuzzSharp `8.3.1.3` native families
must be reviewed from the actual published RID graph. Test-only Avalonia.Headless
and its font dependency do not become approved application assets. Package
metadata for a font-bearing package does not replace the font's own terms.
See `docs/internal/legal/dependencies/configurator-ui.md`.

Other resolved framework, YAML, MVVM and testing packages retain their original
NuGet license/copyright files. Central version declarations are not a claim that
all declared packages ship in every client.

## Release renderer

The static Browser additionally distributes MudBlazor `9.7.0` under its MIT
terms, preserving `Copyright (c) 2021 MudBlazor` from the package license.
Its identity, resolved closure and local asset usage are documented in the
[UI dependency record](docs/internal/legal/dependencies/configurator-ui.md).
Published dependency notices retain the package's own terms; no external fonts
are imported by the browser UI.

## Curated store project icons

The curated `ISLAMU Event` store entry embeds a `128×128` downscaled PNG icon
inside `store/curation/islamu-event.json` derived from
`islamu-logo-text-only-v2-square.png`. That draft logo remains licensed under
the Creative Commons Attribution 4.0 International License (`CC BY 4.0`),
Copyright © 2026 Amir Akrari: **Draft ISLAMU logo by Amir Akrari, licensed under
CC BY 4.0.** The root MIT license does not relicense the logo asset or grant
trademark rights; keep this attribution notice with distributions containing
the curated `ISLAMU Event` store icon.

git-cliff `2.13.1` is an operator-supplied build-time tool with the MIT option
selected from `MIT OR Apache-2.0`. No renderer binary or Event production trust
is transferred. If conveyed later, retain its copyright/permission notice and
complete statically linked component notices; the retained review explicitly
does not establish that complete binary component inventory.
See `docs/internal/legal/dependencies/git-cliff.md`.

## Local Browser editor

The local CodeMirror editor uses the 17-component MIT closure recorded in
`docs/internal/legal/dependencies/codemirror.md`. Its generated
`vendor/configuration-editor.manifest.json` retains exact component identities,
versions, archive integrities and license hashes. Keep
`vendor/configuration-editor.LICENSE.txt` with the Browser bundle: it contains
the complete original notices and disclaimers, including Marijn Haverbeke's and
Arun Srinivasan's applicable copyright lines.

These paths are relative to the published Browser web root. In this repository,
the generated files live under `src/Configurator.Browser/wwwroot/vendor/`.
The root MIT license does not replace these original terms or transfer
third-party ownership. No npm, Node or Bun executable is conveyed by this
Browser asset bundle.

## Browser hosting container

The optional Browser image uses pinned Microsoft .NET SDK and ASP.NET Core
runtime images. The SDK does not ship in the final image. Preserve the runtime's
original .NET and third-party notices. Ubuntu and its installed components keep
their separate licenses, including any component-specific source obligations;
they are not relicensed under Configurator's MIT license.

Keep the complete base-image layers and their notices/package metadata, together
with the published Browser dependency notices. See the exact identities,
source register and distribution limits in
[the container dependency record](docs/internal/legal/dependencies/browser-container.md).

## Excluded expressive corpus

The Evolve Demo site corpus and tokenized GitBook assets under the source
`.agents/skills/gitbook/resources/example-site` have no verified transfer
license. All 154 tracked entries are excluded, not relicensed. The GitBook skill
and independently authored project-native example guidance remain available.
