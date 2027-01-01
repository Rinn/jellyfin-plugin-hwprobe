# CLAUDE.md

Operating manual for this repo: what it is, commands, conventions, the traps that cost real time, and the work still to do. End-user docs are in `README.md`; how to build, test, and release is in `DEVELOPMENT.md`; how the engines, caches, and suggestions work is in `ARCHITECTURE.md`.

## What this is

A device-verified hardware-transcode detector for Jellyfin, shipped as a CLI (`src/HwProbe.Cli`) and a plugin (`src/HwProbe.Plugin`) over a shared engine (`src/HwProbe.Core`, with Jellyfin's own `EncodingHelper` wired in by `src/HwProbe.Jellyfin`). Jellyfin's hardware acceleration dropdown is a fixed list in jellyfin-web, so it offers backends that fail every job; HwProbe runs small real transcodes and reports what works, with a fix for each failure. The page has five tabs: Hardware Probe, Recommended Settings (per working backend and software, with Apply, history and Revert), Performance Tests and Test Results (transcode speed per backend, and audio speed in software, single runs or test suites, driven by `src/HwProbe.Core/Data/catalog.yaml`; "speed" in code, "performance" in user-facing text), and Help (diagnostics zip with HwProbe's log lines, and optionally the test results and measurements; a list of the saved runs, measurements, and cache contents, each with its own delete; Delete clips; and Delete all data).

Public at https://github.com/Rinn/jellyfin-plugin-hwprobe (`origin`).

## Commands

```sh
dotnet build -warnaserror          # must be clean
dotnet format --verify-no-changes  # formatting/style, non-mutating
dotnet test                        # Unit + FakeFfmpeg traits only
sh scripts/check-page.sh           # syntax-checks the plugin page's script
editorconfig-checker               # .editorconfig rules on files dotnet format skips

HWPROBE_HW_TESTS=1 dotnet test     # adds RealFfmpeg + Hardware traits
sh scripts/container-plugin.sh     # installs the plugin in Jellyfin 12.2 (podman) and checks it through the API
```

The first five must pass before every commit; `scripts/pre-commit` enforces them, skipping the page and editorconfig checks when node or editorconfig-checker isn't installed. A test run with zero tests exits 8 and fails the gate; don't hide it with `--ignore-exit-code`.

Releases: run `release.yml` by hand (see `DEVELOPMENT.md`). Releases are immutable, so a used version can never be reused. The version comes only from the release tag; `Directory.Build.props` holds `0.0.0`. Release notes become the manifest changelog: Markdown bullets, short and plain, with no version or issue numbers.

## Environment

- Dev machine: macOS. Only VideoToolbox is exercisable here. ffmpeg at `/opt/homebrew/bin/ffmpeg` is not the binary the server uses; always report the resolved path and flag non-Jellyfin builds.
- Real hardware: an Intel NAS (QSV over VAAPI) and an RTX 5080 Windows PC; see the NAS and Windows testing memories.
- No AMD or Rockchip hardware: ship those as argument-string tests plus recorded logs and report them `Untested` until users' diagnostics confirm them (AMF, AMD VAAPI, and rkmpp so far; see Known limits). Never imply a verdict that wasn't tested.
- Pinned argument strings: Linux in `LinuxDriftTests` (from recorded jellyfin-ffmpeg builds in `tests/Corpus/ffmpeg/`), Windows in `WindowsDriftTests` (blessed on the PC with `HWPROBE_BLESS`). Each runs only on its OS; re-bless when upstream changes.
- Jellyfin versions: 12.2 is the minimum (`Jellyfin.Controller` in `Directory.Packages.props`, `targetAbi` in `build.yaml`), and upstream citations are v12.2. 12.3 and 12.4 are supported too: no cited symbol changed (the one cited file that did, `MediaEncoder.cs`, changed only `ExtractImageInternal`'s 3D filter in 12.3; 12.4 only moved .NET from 10.0.11 to 10.0.14), and their images bundle the same jellyfin-ffmpeg (8.1.3). For a new release, compare it with the cited version (`gh api 'repos/jellyfin/jellyfin/compare/v12.2...v12.4'`, and the same for jellyfin-web), check its image's jellyfin-ffmpeg version, and make it the newest version in the plugin e2e matrix in `release.yml`.

## Consulting upstream Jellyfin source

```sh
gh api 'repos/jellyfin/jellyfin/contents/<path>?ref=v12.2' --jq '.content' | base64 -d > /tmp/x.cs
```

Pull files with `gh` and grep locally. WebFetch truncates `EncodingHelper.cs` (8000+ lines) and summarises the part it saw as if it were the whole file. Quote the URL in zsh. jellyfin-web works the same way (`repos/jellyfin/jellyfin-web`, e.g. `src/apps/dashboard/routes/playback/transcoding.tsx`, `src/strings/en-us.json`).

| Path | Landmarks (grep by symbol; line numbers drift) |
|---|---|
| `MediaBrowser.Controller/MediaEncoding/EncodingHelper.cs` | `IsOpenclFullSupported` · device args · `GetInputVideoHwaccelArgs` · `GetVideoProcessingFilterParam` and the tier dispatch · decoder args · `GetNumberOfThreads` · `ScaleBitrate` |
| `MediaBrowser.MediaEncoding/Encoder/EncoderValidator.cs` | capability lists, parsing regexes, `CheckVaapiDeviceByDriverName` |
| `MediaBrowser.Model/Configuration/EncodingOptions.cs` | every setting the plugin reads or writes |
| `Jellyfin.Api/Helpers/StreamingHelpers.cs`, `MediaBrowser.Model/Dlna/ResolutionNormalizer.cs` | how the server picks output size from bitrate |

## House rules

- **Verify against source; never describe upstream behaviour from memory.** The owner checks provenance and has caught real errors. Anything claimed about Jellyfin should trace to a file and symbol; if it rests on a summary, say so.
- **Put catalog-like data in `catalog.yaml`, not code.** Lists, labels, defaults, orderings, thresholds, and the report's remedy, fix, and finding text (`texts`, read with `Catalog.Text`) belong in the catalog, served to the page by `HwProbe/Catalog`; the page shouldn't keep its own copy. Upstream constants and logic stay in code.
- **Don't hardcode ffmpeg arguments.** Generate them through `EncodingHelper`. The pinned drift strings detect upstream changes; they aren't the source of truth. The one exception is the bare device-open probe, which upstream never emits.
- **Keep this file current in every PR**, along with `README.md`, `CONTRIBUTING.md`, `DEVELOPMENT.md`, `ARCHITECTURE.md`, and `build.yaml`: state, commands, traps, and the to-do list.
- **Never auto-apply settings and never restart the server.** Apply writes only advised `EncodingOptions` values through `SaveConfiguration`, with history and Revert.

## Code style

- **Docstrings on every member**, private included: `<summary>`, a `<param>` per parameter, `<returns>` for non-void, one line each where possible. Enforced by StyleCop SA1600 (with `documentPrivateElements`), SA1611 and SA1615. Never suppress these.
- **One type per file**, named after the type, small enums and records included (SA1402 + SA1649, with `topLevelTypes` widened in `stylecop.json`).
- **No null-forgiving operator (`!`)**: Nullable.Extended.Analyzer reports each as an error (NX0001 to NX0004) unless a `// !` comment justifies it. Never add such a comment; prove non-null in the code instead (a pattern, a guard, `?? throw`, `Assert.NotNull` in tests).
- **Async entry points**: `static async Task<int> Main` in an explicit `Program` class. No `Thread.Sleep` or blocking I/O; no `ConfigureAwait(false)` (CA2007 is off, as upstream has it).
- **Comments only where the code isn't self-documenting**, terse, explaining why. Upstream constraints and ffmpeg quirks are the usual reason; cite the source.
- **Gate platform- and hardware-bound tests declaratively** with `[Fact(Skip = "Requires …", SkipUnless = nameof(TestEnvironment.X), SkipType = typeof(TestEnvironment))]` from `tests/TestSupport/TestEnvironment.cs`, never an `if (OperatingSystem.Is…)` inside a test. Real ffmpeg comes from `TestEnvironment.RealFfmpeg`.
- **Tag tests whose result can differ by OS** (processes, filesystem, environment variables, OS branches, native calls) `[Trait("Category", "Platform")]`, in classes of their own: CI runs only those on macOS and Windows, and everything on Linux. Pushes to main skip macOS and Windows, and the required `CI` check doesn't wait for them, so check their results before merging.

## Plugin page conventions

The page should look and behave like a native Jellyfin dashboard page, stay calm while work runs, and say only what's needed.

- **Consistency**: the same kind of thing looks and reads the same everywhere. Sections on every tab use the same collapsible heading, and buttons for the same kind of action share a style: raised for an action, red for a destructive one. Notices are the same banner, and icons mean one thing across tabs. Each concept has one term, used alike on the page, in the CLI, in the docs, and in `catalog.yaml`: setting, backend, input, output, Duration. When a term or style changes, change it everywhere in the same commit.
- **Wording**: terse, impersonal (no "you"), plain words. Serial commas in every list. "requires", not "needs". "performance" in UI text, "speed" in code. A label shouldn't repeat what an icon or heading already says. Help text only where the control isn't self-explanatory.
- **Recommendations**: use Jellyfin's own terms and, where it has one, its own sentence (jellyfin-web `en-us.json`, the hardware acceleration guides), with the source cited beside the text. One point per line: the Recommendation line holds the claim and its reason, and caveats, savings, and measurements each take a line of their own. Every row of a suggestion table but the server's own has Apply, as long as the value is one the server can take, whatever it measured.
- **Look**: only jellyfin-web classes and `--jf-palette` variables; no `${` anywhere in `configPage.html`. When jellyfin-web's legacy styles differ from the dashboard's MUI components (disabled buttons and selects), match the MUI look. Status uses emoji icons placed before the item: ✅ works, ❌ failed, ⚠️ software fallback, ➖ not used, 🚫 unavailable, ❔ untested.
- **Layout**: the page uses the window's full width, never narrower than the dashboard's 54em (short of a narrower screen). Tables full width and sortable, by value for numbers and naturally for text. Distinct header and group rows, no alternating stripes. Action buttons right-aligned. Destructive actions are red, and the bulk one asks first, the question going away on a click elsewhere. Main actions go at the top of a tab, and long settings sit in collapsible sections that keep their open state across redraws.
- **Order and defaults**: follow Jellyfin's own order (the Hardware acceleration dropdown, the Transcoding page), with None (software) first. Real video comes before test video, and defaults favour real video.
- **While work runs**: give feedback the moment a button is pressed. Show progress as a loading bar with the count done and the time elapsed, updated about every 250 ms, without changing the layout's size. Redraw only what changed, never rebuilding controls under the cursor. Disable whatever the server would refuse. Hide results that a running probe will replace instead of showing them as current.
- **Data**: lists, labels, defaults, and orderings come from `catalog.yaml` through `HwProbe/Catalog`, not from copies in the page.

## Zero warnings

`Directory.Build.props` promotes every warning to an error (empty `WarningsAsErrors`), with `AnalysisMode=AllEnabledByDefault`, `EnforceCodeStyleInBuild` and `GenerateDocumentationFile`. `.editorconfig` rules are `:warning` or `:error`, never `:suggestion` or `:silent`. Suppressions are narrow `[SuppressMessage(..., Justification = "…")]` at the member; a rule that's wrong for this codebase is turned off once in `.editorconfig` with a comment.

## Traps that will bite

1. **Probes and speed measurements run strictly serially.** `GetInputVideoHwaccelArgs` sets process-wide environment variables as a side effect; concurrent generation corrupts a neighbour's environment and gives plausible, wrong results. Snapshot, generate, launch, await, restore is one critical section (`SerialProbeGate`).
2. **`GetInputVideoHwaccelArgs` returns empty** when neither decoder nor encoder matches the backend. Empty means the probe can't be built, not that no arguments are needed; running it anyway scores a software transcode as a hardware pass. Exception: v4l2m2m, which is encoder-only upstream and always empty.
3. **Exit code 0 is not a pass.** ffmpeg exits cleanly after falling back to software. Require exit 0, frames produced, and device-init confirmation in verbose stderr. Software tests (`MatrixCatalog.Software`) are the one exception: there is no hardware to confirm, so exit 0 with frames passes.
4. **Drain stdout and stderr concurrently**, or output past about 1 MB deadlocks (jellyfin#17429).
5. **Kill the whole process tree on timeout.** A leaked ffmpeg holding a render node makes later, unrelated probes fail.
6. **The pipeline tier comes from OpenCL/Vulkan/`alphasrc`, not codec support.** A host can pass every codec probe and still be on the slow copy-back path; reporting that is the headline feature.
7. **Replacing plugin DLLs under the same version and using Jellyfin's in-process restart marks the plugin NotSupported.** Stop and start the server instead, and reset `status` in the plugin's `meta.json` if it already happened.
8. **Counting streams can exhaust a host.** Copies run flat out at once, and an Intel GPU's video surfaces are shared memory charged to no process (about 500 MB a 4K QSV copy), so 14 at once filled an 8 GB container and its OOM killer picked Jellyfin; without a limit the host hung. Every stream count goes through `CopyBudget`'s memory and CPU caps and memory guard (decode-only tests count none).
9. **Never rename the package** (build.yaml `name`, `Plugin.Name`). Jellyfin removes an updated plugin's old folder by name, not GUID (`PluginManager.DiscoverPlugins`), so after an update both versions load and every `HwProbe/` route returns 500 (AmbiguousMatchException). Reproduced 2026-10-03 updating 0.10.2 to a renamed build.
10. **Tone mapping can be on with no tone map.** With VPP tone mapping on, Jellyfin's QSV chains add no tone-map filter after a software decoder and keep OpenCL's off (`GetIntelQsvVaapiVidFiltersPrefered`, v12.2). A run of that chain times a transcode that isn't tone mapped. `ProbeArguments.TonemapDropped` marks it.

## Known limits

- Vulkan DRM interop isn't probed. An AMD probe uses the server's Vulkan DRM support only when the server's own VA-API device is AMD, and resolves to `FullVulkan` only when Jellyfin's arguments then derive a Vulkan device from DRM (confirmed on an RX 570); otherwise it takes the non-Vulkan path and a finding says the Vulkan one is untested.
- An i965 device is reported `Untested` by the plugin unless Jellyfin started with Hardware acceleration set to VAAPI on an i965 device, since probing it sets `LIBVA_DRIVER_NAME`, which the server's own transcodes would pick up. That includes the only GPU on a host still set to None. Its row on the Hardware Probe tab, and the Recommended Settings card when it's the configured device, say to set it as the VA-API Device and restart Jellyfin, as the server reads the device's driver only at start-up (`MediaEncoder.SetFFmpegPath`). The CLI can test it as is. AMD devices are probed whatever the server uses: `AMD_DEBUG`, which only AMD's Mesa driver reads, is undone right after generation.
- AMD VAAPI is confirmed through Jellyfin on one Radeon RX 480 (Polaris, radeonsi, Mesa 26.0.8) beside an Intel UHD 630, from a user's diagnostics, on the non-Vulkan path only. A tone map through OpenCL that fails where OpenCL doesn't start (a check that fails or aborts, or a crash) is put down to OpenCL: `DeviceUnavailable` with the OpenCL remedy on Intel, `Untested` on AMD, where Jellyfin takes Vulkan when interop works.
- The memory cap and guard on concurrent streams read memory on Linux only (`/proc/meminfo`, the server's cgroup); elsewhere only `SpeedMeter.MaxStreams` and the CPU cap limit the copies, and the CPU cap there requires resource usage to be measured, since the server's busy time comes from its cgroup or `/proc/stat`. Memory a host reports as used but would give back, such as ZFS's ARC (by common report left out of `MemAvailable`, not verified here), makes the cap lower than it need be.
- CUDA is probed at index 0 only; `EncodingHelper` hard-codes device 0.
- Intel low power is untested on real hardware: the Intel NAS has no HuC firmware, so the Intel low power suite and its per-codec comparisons rest on unit tests alone.
- AMD GPU power (amdgpu hwmon `power1_input` or `power1_average`, sampled every 200 ms and summed by `EnergySpan`) is untested, as no AMD hardware is available. On APUs the reading includes the CPU, so it overlaps the CPU package's.
- Audio inputs leave out DSD (ffmpeg has no DSD encoder and FATE has no `.dsf` sample) and Shorten (FATE's sample is cut mid-frame and stops instead of looping).
- macOS has no power figures: IOReport is a private API whose CPU channels read 0 on macOS 27.
- v4l2m2m is confirmed from a recorded Raspberry Pi run (`Using device /dev/videoN`), not yet through Jellyfin.
- rkmpp is confirmed through Jellyfin on an RK3588S (Orange Pi 5B), full matrix, from users' diagnostics (`tests/Corpus/stderr`). jellyfin-ffmpeg's RKMPP encoder logs EAGAIN as "Failed to … queue: -11" at debug level, so those lines are in `StderrMarkers.Harmless`.
- AMF is confirmed through Jellyfin on an RX 7700 XT (Windows, jellyfin-ffmpeg 8.1.3), full matrix, from a user's diagnostics (`tests/Corpus/stderr`). AMF's runtime warns "CreateEncodeService() not supported VCN instance 1!" in ffmpeg's debug log for AV1 and then encodes every frame, so that line is in `StderrMarkers.Harmless`. MPEG-2 and VC-1 fail there: D3D11VA can't set up, and ffmpeg crashes on the software fallback.
- Page and CLI text are English only. Behaviour doesn't depend on locale: ffmpeg runs with `LC_ALL=C`, numbers are formatted and parsed invariantly, and the page reads structured fields rather than message text. `CultureScope` tests and `HWPROBE_LOCALE` in `container-plugin.sh` check it.
- The busy check (`ProbeService.IsTranscoding`) skips direct play and remux, but a transcode that finished ahead of playback still blocks until playback stops: `TranscodeManager.OnFfMpegProcessExited` leaves the session's `TranscodingInfo` set, and Jellyfin has no API to list running jobs by session.

## To do

- Probe Vulkan DRM interop per AMD device, as upstream does with `EncoderValidator.CheckVulkanDrmDeviceByExtensionName`, so AMD probes take Jellyfin's Vulkan pipeline (tone mapping, overlays) instead of the OpenCL one; removes the first known limit. Deferred: larger, and untestable without AMD hardware.
