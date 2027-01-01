using Jellyfin.Plugin.HwProbe.Core.Model;
using Jellyfin.Plugin.HwProbe.Core.Pipeline;
using Jellyfin.Plugin.HwProbe.Core.Probes;
using Jellyfin.Plugin.HwProbe.TestSupport;
using Xunit;

namespace Jellyfin.Plugin.HwProbe.Jellyfin.Tests;

/// <summary>How the VPP, native-decoder and deinterlace settings change real jellyfin-ffmpeg 8.1.2 args.</summary>
[Trait("Category", "Unit")]
[Collection(TestCollections.EncodingHelperEnvironment)]
public sealed class LinuxSettingsTests
{
    private const string Node = "/tmp/hwprobe-renderD128";
    private const string Skip = "Requires Linux: EncodingHelper only takes these branches there.";
    private const string Amd64 = "jellyfin-8.1.2-linux-amd64";

    /// <summary>On Intel with VPP enabled, Jellyfin tone-maps with VPP rather than OpenCL.</summary>
    /// <param name="type">QSV or VAAPI.</param>
    /// <returns>A task representing the test.</returns>
    [Theory(Skip = Skip, SkipUnless = nameof(TestEnvironment.IsLinux), SkipType = typeof(TestEnvironment))]
    [InlineData(HwType.qsv)]
    [InlineData(HwType.vaapi)]
    public async Task VppTonemapIsUsedOnIntel(HwType type)
    {
        var vpp = Assert.Single(MatrixCatalog.For(type), c => c.Cell.VppTonemap).Cell;

        var args = await BuildAsync(type, vpp);

        Assert.True(args.HardwareTonemap);
        Assert.False(args.TonemapDropped);
    }

    /// <summary>With VPP on and the video decoded in software, QSV adds no tone-map filter for HDR10, with Enable Tone mapping on or off; QSV tone-maps HLG with OpenCL, SDR needs none, and VAAPI and software tone-map HDR10 themselves.</summary>
    /// <param name="type">The backend.</param>
    /// <param name="transfer">The source's colour transfer, or null for an untagged SDR source.</param>
    /// <param name="tonemap">Whether Enable Tone mapping is on.</param>
    /// <param name="dropped">Whether the tone-map is dropped.</param>
    /// <returns>A task representing the test.</returns>
    [Theory(Skip = Skip, SkipUnless = nameof(TestEnvironment.IsLinux), SkipType = typeof(TestEnvironment))]
    [InlineData(HwType.qsv, "smpte2084", true, true)]
    [InlineData(HwType.qsv, "smpte2084", false, true)]
    [InlineData(HwType.qsv, "arib-std-b67", true, false)]
    [InlineData(HwType.qsv, null, true, false)]
    [InlineData(HwType.vaapi, "smpte2084", true, false)]
    [InlineData(HwType.none, "smpte2084", true, false)]
    public async Task VppTonemapAfterSoftwareDecodeIsDroppedOnlyForHdr10OnQsv(HwType type, string? transfer, bool tonemap, bool dropped)
    {
        var vpp = Assert.Single(MatrixCatalog.For(HwType.qsv), c => c.Cell.VppTonemap).Cell with { HardwareDecode = false, ColorTransfer = transfer, Tonemap = tonemap };

        var args = await BuildAsync(type, vpp);

        Assert.Equal(dropped, args.TonemapDropped);
    }

    /// <summary>With "Prefer OS native decoders" off, QSV decodes with a different decoder.</summary>
    /// <returns>A task representing the test.</returns>
    [Fact(Skip = Skip, SkipUnless = nameof(TestEnvironment.IsLinux), SkipType = typeof(TestEnvironment))]
    public async Task QsvDecoderDiffersFromNative()
    {
        var native = Assert.Single(MatrixCatalog.For(HwType.qsv), c => c.Group == MatrixGroup.Decode && c.Key == "hevc").Cell;
        var qsvDecoder = Assert.Single(MatrixCatalog.For(HwType.qsv), c => c.Group == MatrixGroup.Decode && c.Key == "hevc_qsvdecoder").Cell;

        var nativeArgs = await BuildAsync(HwType.qsv, native);
        var qsvArgs = await BuildAsync(HwType.qsv, qsvDecoder);

        Assert.NotNull(qsvArgs.HardwareDecoder);
        Assert.NotEqual(nativeArgs.HardwareDecoder, qsvArgs.HardwareDecoder);
    }

    /// <summary>Interlaced input is deinterlaced in hardware on the full Intel pipelines.</summary>
    /// <param name="type">QSV or VAAPI.</param>
    /// <returns>A task representing the test.</returns>
    [Theory(Skip = Skip, SkipUnless = nameof(TestEnvironment.IsLinux), SkipType = typeof(TestEnvironment))]
    [InlineData(HwType.qsv)]
    [InlineData(HwType.vaapi)]
    public async Task InterlacedIsDeinterlacedInHardware(HwType type)
    {
        var cell = Assert.Single(MatrixCatalog.For(type), c => c.Group == MatrixGroup.Deinterlace).Cell;

        var args = await BuildAsync(type, cell);

        Assert.NotNull(args.HardwareDeinterlacer);
    }

    /// <summary>Text subtitle burn-in generates a subtitles= filter without reaching unmodelled server services.</summary>
    /// <param name="type">The backend.</param>
    /// <returns>A task representing the test.</returns>
    [Theory(Skip = Skip, SkipUnless = nameof(TestEnvironment.IsLinux), SkipType = typeof(TestEnvironment))]
    [InlineData(HwType.vaapi)]
    [InlineData(HwType.qsv)]
    [InlineData(HwType.nvenc)]
    public async Task SubtitleBurnInIsGenerated(HwType type)
    {
        var cell = Assert.Single(MatrixCatalog.For(type), c => c.Group == MatrixGroup.Subtitles).Cell with { SubtitlePath = "/tmp/hwprobe-subtitles.ass" };
        var recorder = new CallRecorder();
        await File.WriteAllTextAsync(Node, string.Empty, TestContext.Current.CancellationToken);
        var caps = await CorpusCapabilities.LoadAsync(Amd64, VaapiDriver.IntelIhd);

        var args = new ArgumentSource(caps, recorder).Build(type, type == HwType.nvenc ? "0" : Node, cell);

        Assert.Contains("subtitles=f='/tmp/hwprobe-subtitles.ass'", args.FilterArgs, StringComparison.Ordinal);
        Assert.Empty(recorder.Unexpected);
    }

    /// <summary>Builds args over the recorded amd64 build on an iHD device.</summary>
    /// <param name="type">The backend.</param>
    /// <param name="cell">The cell.</param>
    /// <returns>The args.</returns>
    private static async Task<ProbeArguments> BuildAsync(HwType type, ProbeCell cell)
    {
        await File.WriteAllTextAsync(Node, string.Empty, TestContext.Current.CancellationToken);
        var caps = await CorpusCapabilities.LoadAsync(Amd64, VaapiDriver.IntelIhd);
        return new ArgumentSource(caps, new CallRecorder()).Build(type, Node, cell);
    }
}
