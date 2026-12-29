# Continuous integration

GitHub Actions builds PAL3 and PAL3A with the Unity version in
`ProjectSettings/ProjectVersion.txt`. Each variant covers Android, iOS,
macOS, Linux, and 32-bit/64-bit Windows. The workflows run only on pull requests.
New commits cancel superseded runs for the same pull request and workflow.
Successful desktop/Android builds upload artifacts.

Unity embeds the current game's official packages from `Mods/PAL3/` or
`Mods/PAL3A/`. After checking the actual packed assets in the Unity build
report, the build writes `build/Pal3Packs/<game>.json`. Every PR and release
build compares that file with the source index before uploading or signing.
No external mod development directory is required.

Android PR jobs explicitly prepare Mono with ARMv7 before starting Unity and
verify the APK's native libraries afterward, so the job cannot silently drift
back to IL2CPP. [Unity 6.7 supports Android Mono only on ARMv7](https://docs.unity.com/en-us/engine/6000.7/manual/programming-environment/scripting-backends/intro).
These APKs are build-validation artifacts; they do not validate ARM64 or IL2CPP.
The release workflow separately builds IL2CPP for both ARMv7 and ARM64 with the
existing distribution signing and packaging checks.

Android jobs check available space before cleanup. With at least 40 GiB free,
they skip it; otherwise they remove unused host SDK directories until enough
space is available. Unity uses the Android toolchain inside its container.
They preserve Docker layers and swap, instead of unconditionally removing them.

To build and publish a release manually, see the [release workflow guide](Release.md).

The README badges show each workflow's latest pull request build using
`event=pull_request`, with no branch filter. Without the event filter, GitHub's
badges prefer the default branch and can keep showing old push builds after a
workflow switches to PR-only triggers. The badge links filter the build history
to pull requests as well.

Run `dotnet run --project Tools/CI/FontCoverage` from the repository root to check
runtime C# literals for both games on the five target platforms, UXML text and
bundled plugin titles and descriptions. The pull request check reports the first
file and Unicode value for each missing character. Add supported characters to
`Assets/Resources/Fonts/charset.txt` and bake them into `LXGWWenKai-Regular SDF`
before submitting both files. For a symbol outside the bundled TTF, choose a
supported equivalent or draw an icon. The check reads the serialized atlas and
does not require Unity or the original game data. When replacing game data,
scan its decoded strings locally as well.

The separate `Code style` workflow runs the .NET CLI in `Tools/CodeStyle`, using
`.editorconfig` and the SDK pinned in `global.json`.
It calls the SDK's `dotnet format` for whitespace and StyleCop 1.3.180 layout rules
SA1107, SA1502, SA1507 and SA1516 to enforce separate statements, multiline blocks
and blank lines between members. StyleCop is restored only into the temporary
formatting project.
It parses both PAL3 and PAL3A conditional branches without Unity or game data.
Run `dotnet run --project Tools/CodeStyle --` locally to format current changes,
then `dotnet run --project Tools/CodeStyle -- --check` to verify them.
The formatter and its tests require no Python, Unity installation or game data.
CI runs `dotnet test Tools/CodeStyle.Tests`, then uses the SDK's
`dotnet format whitespace --verify-no-changes` on both `Tools/CodeStyle` and
`Tools/CodeStyle.Tests` to check the tool's own sources. Finally, it selects PR changes with
`--check --base <base-sha>`; `--all` is an explicit full-source audit, not the default.
Default and `--base` runs apply formatting only to changed lines and deletion
boundaries, preserving existing formatting elsewhere. Explicit file/directory
paths and `--all` format whole files. Check mode operates on temporary copies.
This checks whitespace and layout, not semantic correctness or Unity behavior.
See the [formatter guide](CodeStyle.md) and [regression tests](CodeStyle.Tests.md) for commands and scope.

The same workflow runs standalone game tests from the repository's `Tests/`
directory without starting Unity. `Core.Tests` compiles the production SCE parser,
model color readers and BMP loader. It reuses the Unity tests and reads the selected
game's checked-in command snapshot from `Assets/Tests/Editor/Baselines/`.
`MiniGames.Tests` runs the shared inventory, session and sailing simulations.
Both projects default to PAL3 and keep each game's restore and build files in
separate `obj/<game>/` and `bin/<game>/` directories. Run the CI selection from
the repository root with the pinned SDK and no original game data.

```sh
dotnet test Tests/Core.Tests -p:GameVariant=PAL3
dotnet test Tests/MiniGames.Tests -p:GameVariant=PAL3
dotnet test Tests/Core.Tests -p:GameVariant=PAL3A
dotnet test Tests/MiniGames.Tests -p:GameVariant=PAL3A
dotnet test Tests/Battle.Tests
dotnet test Tests/Pathfinding.Tests/Pathfinding.Tests.csproj
dotnet test Tests/Display.Tests/Pal3.Display.Portable.Tests.csproj
dotnet test Tests/Bink.Tests/Pal3.Bink.Portable.Tests.csproj --filter 'FullyQualifiedName!~OriginalMovie'
```

The [display checks](Display.Tests.md) also cover the Android adapter and Java receipt tests.

Codacy is not part of this repository's CI. Its repository webhook is disabled;
there is no Codacy workflow or Codacy-required branch protection check. Re-enabling
that external integration would resume its checks independently of these workflows.

The workflows use checkout v7.0.1, cache v6.1.0, upload-artifact v7.0.2,
setup-dotnet v6.1.0, and unity-builder v6.0.0 with GameCI CLI v0.1.77.
The CD macOS runner uses the standalone Unity CLI to install the editor.
Update and validate the GameCI CLI pin together with builder upgrades.
Unity 6000.7 uses editor image version `4`. The registry manifests for
`ubuntu-6000.7.0f1-{base,android,ios,mac-mono,windows-mono,linux-il2cpp}-4`
were checked on 2026-12-11. Linux builds resolve to `linux-il2cpp` in the pinned
CLI, even when the project's build method selects Mono; `linux-mono` is not a
published image tag. All CD targets use IL2CPP. Both Windows architectures use
the native Windows editor with the corresponding MSVC tools. macOS CD uses a
native macOS editor.
All build workflows explicitly pin this image
version (the CLI treats it as a rolling major number, so `4.0.0` would become
`NaN`). `versioning: None` preserves the release version and Android version code
from `ProjectSettings/ProjectSettings.asset`, rather than replacing them with a
version derived from the latest Git tag. Bump the Android version code when
preparing a new installable release.

PR builds isolate `Library` caches by game, target platform, and a hash of
`ProjectVersion.txt`, `manifest.json`, and `packages-lock.json`. The full key also
contains the commit SHA, allowing a successful run to save refreshed imports;
restore prefixes reuse only the same game/target/editor/package combination.
There is no fallback to the old cross-variant `Library-` prefix. A new editor or
package set starts with a clean cache. These caches remain disposable and are
subject to GitHub's cache quota and eviction.

Android PR caches use `Library-v3` keys with explicit host OS/architecture,
game, Mono/ARMv7, editor and packages. They cannot restore the old IL2CPP cache.
They save the full Library after a successful build and APK verification,
repairing container-created file ownership first. Cache service/save failures
remain nonblocking. The summary distinguishes exact/prefix/miss and save results,
and times disk/cache preparation, Unity setup/build and cache/artifact upload.

Release jobs have a separate `CDImports-v2` cache, enabled by the
`cache_library` dispatch input. It stores imported artifacts/databases, package
sources and script assemblies. Unity 6.7's `Library/DataStore` is included with
the artifact databases; optional `Library/Artifacts` covers other storage layouts.
DataStore's locks and `Temp` directory are excluded from both archives and size
accounting. The v2 prefix prevents exact hits on older incomplete import caches.
The subset excludes Bee/native build intermediates, shader
caches, temporary files, locks and build outputs. Keys also isolate host OS,
architecture and scripting backend. This accelerates imports; native compilation
still runs. Linux jobs restore runner ownership before saving. Cache saves run
after successful builds and before signing, and upload failures do not block a
release.

`cache_unity_installation` is opt-in (default **false**). When enabled, macOS
caches the exact version's editor directory including the Universal IL2CPP module;
Windows x64 and ARM64 share the cache of verified installer downloads and remove
them before building. Keys are shared between games only for these immutable
toolchain downloads/installations, with no cross-version restore prefix. The
current pinned CLI does not implement its advertised macOS installation cache,
so the workflow uses explicit cache actions. No license, Hub account state,
signing material, signed build output or user home directory is cached.

The four .NET jobs cache `~/.nuget/packages` under separate job-specific keys.
Formatter keys include the source that pins StyleCop's version. NuGet restore
still runs on cache hits. PR caches are scoped to their PR merge ref; a fresh PR
may start cold. Caches written by a release on a feature branch are not visible
to main. These rules follow [GitHub's cache scope rules](https://docs.github.com/en/actions/reference/workflows-and-actions/dependency-caching).

Release and .NET jobs report exact/prefix/miss/skipped restores, elapsed phases
and uncompressed cache-directory sizes in the job summary. Measure cold/hot runs
before enabling the large installation cache: the repository's default shared
cache allowance is 10 GB, and the matrix can exceed it. Old entries can be
evicted; adding a cache does not guarantee a hit. Do not cache complete Docker
images without measuring their transfer overhead first.

Keep the committed project configured for PAL3. PAL3A workflows switch their own
checkout before building. Do not add original game data to CI inputs.

When investigating a failure, inspect the failed job's Unity/build logs first.
Retry an isolated runner or network failure after checking the log; fix reproducible
source/build problems without bypassing the build checks. A successful CI build
checks compilation and packaging, and does not replace device or game-data runtime
validation.
