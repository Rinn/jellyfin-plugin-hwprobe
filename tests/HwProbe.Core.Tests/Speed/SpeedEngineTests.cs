using Jellyfin.Plugin.HwProbe.Core.Data;
using Jellyfin.Plugin.HwProbe.Core.Devices;
using Jellyfin.Plugin.HwProbe.Core.Ffmpeg;
using Jellyfin.Plugin.HwProbe.Core.Model;
using Jellyfin.Plugin.HwProbe.Core.Probes;
using Jellyfin.Plugin.HwProbe.Core.Speed;
using Jellyfin.Plugin.HwProbe.Core.Tests.Devices;
using Jellyfin.Plugin.HwProbe.Core.Tests.Fixtures;
using Jellyfin.Plugin.HwProbe.Core.Tests.Probes;
using Xunit;

namespace Jellyfin.Plugin.HwProbe.Core.Tests.Speed;

/// <summary>What <see cref="SpeedEngine"/> measures, on a fake macOS host.</summary>
[Trait("Category", "Unit")]
[Trait("Category", "Platform")]
public sealed class SpeedEngineTests : IDisposable
{
    private const string Device = "/dev/dri/renderD128";

    private readonly string _root = Directory.CreateTempSubdirectory("hwprobe-speed-").FullName;
    private readonly EngineRunner _runner = new();
    private readonly FakeArgumentSource _arguments = new();

    /// <summary>With VPP tone mapping on, a test whose arguments have no tone-map filter isn't measured, and says why.</summary>
    /// <returns>A task representing the test.</returns>
    [Fact]
    public async Task DroppedTonemapIsNotMeasured()
    {
        _arguments.TonemapDropped = true;

        var result = await RunVppAsync(reuse: false);

        Assert.Equal((null, Catalog.Text("noteTonemapDropped")), (result.Fps, result.Note));
    }

    /// <summary>With VPP tone mapping on, a test whose arguments have a tone-map filter is measured.</summary>
    /// <returns>A task representing the test.</returns>
    [Fact]
    public async Task KeptTonemapIsMeasured()
    {
        var result = await RunVppAsync(reuse: false);

        Assert.NotNull(result.Fps);
    }

    /// <summary>A saved measurement of the same command isn't reused once the tone map is known to be dropped.</summary>
    /// <returns>A task representing the test.</returns>
    [Fact]
    public async Task DroppedTonemapDoesNotReuseAnEarlierMeasurement()
    {
        var earlier = await RunVppAsync(reuse: true);
        _arguments.TonemapDropped = true;

        var result = await RunVppAsync(reuse: true);

        Assert.NotNull(earlier.Fps);
        Assert.Equal((null, null, Catalog.Text("noteTonemapDropped")), (result.ReusedFromUtc, result.Fps, result.Note));
    }

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>Measures the generated HDR test video to H.264 on QSV with VPP tone mapping on.</summary>
    /// <param name="reuse">Whether saved measurements are reused.</param>
    /// <returns>The result.</returns>
    private async Task<SpeedResult> RunVppAsync(bool reuse)
    {
        var hdr = Assert.Single(SpeedCatalog.Videos, v => v.Fixture is { IsHdr10: true, RequiredEncoder: not null }).Key;
        var speed = new SpeedOptions(SpeedMethod.Quick, [hdr], ["h264-8mbps"], new SpeedSettings { Tonemap = true, VppTonemap = true }) { Backends = [HwType.qsv], TestDelay = TimeSpan.Zero, ReuseResults = reuse };
        using var engine = new SpeedEngine(_runner, _arguments, new FakeHostPlatform(HostOs.MacOS), TimeProvider.System, EnvironmentRules.Standalone()) { FixtureDownloader = ScriptedDownloader.Offline };
        var report = await engine.RunAsync(Options(), speed, [(HwType.qsv, Device)], null, TestContext.Current.CancellationToken);
        return Assert.Single(report.Results);
    }

    /// <summary>Builds engine options rooted in the test's temp directory.</summary>
    /// <returns>The options.</returns>
    private EngineOptions Options() => new(
        new FfmpegLocation("/opt/homebrew/bin/ffmpeg", FfmpegSource.CommandLine),
        StopStage.Matrix,
        new HashSet<HwType>(),
        null,
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(5),
        Path.Combine(_root, "fixtures"),
        Path.Combine(_root, "reports"),
        false);
}
