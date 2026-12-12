# Native profile qualification

Phase13 source adds three required guards to the existing thirty. The executable
requires exactly `--minimum-expected-checks 33` and completion of the entire
named set. No previous guard is removed.

- `D01-offline-intake` also checks that the active Open workspace card, short
  digest, Copy action and Continue action fit within the native viewport.
  Continuing retains the same admitted workspace. Framebuffer runs capture
  the card as `open-active-workspace.png` in each locale.
- `D31-profile-library-custody`: real `NativeProfileContainerCodec` seal/open,
  blind inspection refusal, secret-stripped comparison and protected local store.
- `D32-profile-controls-focus`: rendered password and confirmation masking,
  deliberate Open click, credential retirement and focus, nonempty retained
  slots, ordinary snapshot and visible text/editor/automation disclosure checks.
  It visits Open and Settings/Privacy using the real profile views, verifies
  that leaving Settings clears unsubmitted credentials and that Review does
  not expose credential controls, and approves the rendered
  discard prompt when opening the saved profile would replace a dirty workspace.
  It also saves an encrypted revision from Settings, selects the named
  portable recipient for the freshly listed revision, and checks that Settings
  displays `VerifiedForSnapshot`, clears the passphrase, and restores focus.
  It also opens and cancels the managed X11 folder chooser and checks that
  the previously entered directory stays selected. The separate packaged
  smoke tests Escape; nonlocal results are tested at the storage boundary.
- `D33-profile-protected-target`: held secret composition through the native
  protected writer, exact synthetic output, owner-only permissions and
  create-only conflict without replacement.

All inputs are synthetic. These scenarios do not create keyring entries.
They do not establish actual-host recovery, assistive-technology conformance,
published Desktop execution or Browser custody/performance qualification.

## Run the full Linux X11 checks

Run from the repository root on Linux x64 with `xvfb-run`, `Xvfb`, `xauth`
and `xdotool` on `PATH`. Each culture gets a private X11 display. Clear the
Wayland variables inside the subshell so Avalonia connects to that display.

```bash
(
  set -eu
  export TMPDIR="$HOME/.cache/agent-tmp"
  mkdir -p "$TMPDIR"
  unset WAYLAND_DISPLAY WAYLAND_SOCKET
  export XDG_SESSION_TYPE=x11
  host=tests/Configurator.Desktop.NativeHost
  dotnet build "$host/Configurator.Desktop.NativeHost.csproj" \
    --configuration Release -p:RestoreLockedMode=true --verbosity quiet
  for locale in en ar; do
    CONFIGURATOR_NATIVE_UI_CULTURE="$locale" \
      xvfb-run -a -s '-screen 0 1920x1080x24 -dpi 96 -nolisten tcp' \
      dotnet "$host/bin/Release/net10.0/Configurator.Desktop.NativeHost.dll" \
      --expected-rid linux-x64 --minimum-expected-checks 33
  done
)
```

Check for `native-qualification:passed:33:linux-x64:X11` in each run. D15
uses real X11 pointer input to press the SukiUI title-bar close button while
a write is held. An English run with the default Xvfb screen timed out waiting
for the closing event. The explicit geometry and DPI above make the input
environment reproducible, but timing can still vary. Record failures with
the culture and screen settings. These checks cover the synthetic X11 session
only. Real desktop sessions and published builds require separate checks.

## Capture the rendered views

For profile captures, append `--capture-directory "$PWD/.tmp/profile-native/$locale"`
to the host arguments inside the loop.

The profile capture state prefixes are `profile-open-masked`,
`profile-open-held`, `profile-review-held`, `profile-settings-held` and
`profile-protected-target`. Each uses the existing real `RenderTargetBitmap`
capture with Light and Dark themes, desktop/minimum/wide sizes,
and top/end scroll positions: 90 profile PNGs per culture, 180 across both
invocations, plus JSON metadata and all existing captures. These are expected
counts, not executed evidence. The parent must inspect the rendered PNGs for
clipping, overlap, focus visibility, RTL layout and masking. Capture metadata
contains no textbox values.

For focused field readability, use `--framebuffer-directory` **instead of**
`--capture-directory` in the full 33-check run. This captures the actual X11
window during D27 using ImageMagick (`magick` on `PATH`). Use a private Xvfb
session with a framebuffer of at least 1480×940 and an empty output directory
per culture. The three captures pair 600×540 Dark with 200% text, 900×700
Light with 150% text, and 1440×900 System with 100% text. JSON records the
resolved theme, viewport, editor bounds, text scale, and assembly hashes
without recording the editor value. Use only synthetic fixtures; these images
are local visual evidence, not an assistive-technology result. At 600×540 and
900×700 the harness also captures `-rest.png` after transferring focus to
Configure tools. Focus transfer can change the scroll offset, so use the
framebuffer bounds in each image's own JSON when comparing the same edge.
A 600×540 resize must reach the collapsed stage rail before measurement:
the client resize event arrives sooner than the rail's width transition.
A color configured in the theme is not proof that the native template paints it.
The compact Dark/200% run also uses X11 Tab and Page Down to focus and scroll
overflowing footer status. The footer capture and JSON record the visible
focus outline, viewport bounds, and before/after scroll offsets. A separate
pointer check opens each of the three context selectors with a native click
without first scrolling the header; Escape closes each popup. It also
captures the Document and Diff tabs separately.
It checks that each active pane gets the drawer's width, Preview leaves the
workspace revision unchanged, and closing and reopening preserves the draft.
The medium Light/150% run also captures the unchecked Optional Editors
checkbox with the Orange accent, at rest and with keyboard focus. Its JSON
records the indicator and control bounds for sampling the painted outline
and adjacent surfaces.

## Scoped profile checks

`D33-profile-protected-target` drives the rendered Review Prepare and Save
actions for a blind profile. Prepare must not write or expose a preview; Save
must report a protected installation, then report `TargetExists` on a new
attempt without changing the original file.

Earlier full runs failed `D27-responsive-scale-focus` in the rail, compact
settings and inspector controls. The retained logs are
`profiles-nativehost-{en,scale-diagnosis,scale-ancestry}.log` under the cached
agent temporary directory. Type/ancestor/font-size diagnostics contain no UI
values. The view templates now inherit the window's text scale. A development
checkpoint passed 33/33 guards in each of English and Arabic on Linux x64/X11.
That result applies to the assemblies recorded in its qualification receipts,
not later edits. Manual dialog, keyboard, RTL, scaling, assistive-technology and
published-payload checks remain separate qualification work.

An explicit cohort selector exercises exactly D31-D33 without claiming a full
native qualification. It requires a minimum of three and reports
`profiles-only`; the default command still requires all 33 named guards:

```bash
CONFIGURATOR_NATIVE_UI_CULTURE=en xvfb-run -a dotnet run --project tests/Configurator.Desktop.NativeHost/Configurator.Desktop.NativeHost.csproj --configuration Release --no-build -- --expected-rid linux-x64 --minimum-expected-checks 3 --profiles-only --capture-directory "$PWD/.tmp/profile-native/profiles-only/en"
CONFIGURATOR_NATIVE_UI_CULTURE=ar xvfb-run -a dotnet run --project tests/Configurator.Desktop.NativeHost/Configurator.Desktop.NativeHost.csproj --configuration Release --no-build -- --expected-rid linux-x64 --minimum-expected-checks 3 --profiles-only --capture-directory "$PWD/.tmp/profile-native/profiles-only/ar"
```

The package owner must first publish CLI, Terminal, Desktop for Linux x64 and
Browser through the commands in [the packaging guide](../../docs/public/packaging.md#2-compile-specific-interfaces).
Missing real inputs produce `PROFILE_PACKAGE_PRECONDITION`, never a security
Red result. Then run the actual package probe and Architecture owner:

```bash
dotnet run .ci/scripts/validate-cli-package.cs -- --package-directory artifacts/configurator/cli/linux-x64 --expected-rid linux-x64
dotnet build tests/Configurator.Architecture.Tests/Configurator.Architecture.Tests.csproj --configuration Release --verbosity quiet
dotnet test --project tests/Configurator.Architecture.Tests/Configurator.Architecture.Tests.csproj --configuration Release -- --treenode-filter "/*/*/*ProfilePackageTests/*"
dotnet test --project tests/Configurator.Architecture.Tests/Configurator.Architecture.Tests.csproj --configuration Release
```

`ProfilePackageTests` has five cases: three native closure cases, one Browser
worker/notice/custody-contract case and one actual CLI synthetic probe case.
The probe's `encrypted-profile-policy` cohort seals and unlocks a synthetic
profile through the packaged CLI's real facade, checks the independent JWE
format/cipher/KDF specification and restricted file mode, and refuses alternate
cipher/KDF requests. Non-Linux probe runs require protected-save refusal instead.
Package metadata does not prove runtime network/cache behavior. Product Browser
AOT execution, responsive KDF/termination, network/storage observations,
native-provider recovery and release authority remain separate parent gates.

The original source-only task executed no commands or captures. Later
qualification is recorded separately; the commands above remain procedures,
and their presence does not establish a complete 33-guard or release pass.

## Scoped verification on 2026-11-14

The exact staged source built in Release with zero warnings and errors.
English and Arabic Xvfb executions each passed the explicit three-guard
`profiles-only` cohort. No screenshots were captured by these runs.
All five `ProfilePackageTests` cases passed against the available real published
CLI, Terminal, Desktop and Browser inputs. Those inputs were not freshly
republished by this check. The existing full-run D27 failure and separate
capture/provenance, actual-host and assistive-technology gates remain open.
