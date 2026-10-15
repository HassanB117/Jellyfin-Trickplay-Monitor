using Jellyfin.Plugin.TrickplayMonitor.Services;

namespace Jellyfin.Plugin.TrickplayMonitor.Tests;

public sealed class TrickplayProcessParserTests
{
    [Fact]
    public void TryParseAcceptsMatchingJellyfinCommand()
    {
        var fixture = CreateFixture();

        var parsed = TrickplayProcessParser.TryParse(42, 1234, fixture.Args, fixture.TempRoot, out var process);

        Assert.True(parsed);
        Assert.NotNull(process);
        Assert.Equal(fixture.InputPath, process.InputPath);
        Assert.Equal(0.1D, process.FramesPerSecond);
        Assert.Equal(320, process.ActualWidth);
        Assert.False(process.KeyFrameOnly);
    }

    [Fact]
    public void TryParsePreservesSpacesInNullDelimitedPath()
    {
        var fixture = CreateFixture(inputName: "Movie With Spaces (2026).mkv");

        var parsed = TrickplayProcessParser.TryParse(42, 1234, fixture.Args, fixture.TempRoot, out var process);

        Assert.True(parsed);
        Assert.Equal(fixture.InputPath, process!.InputPath);
    }

    [Fact]
    public void TryParseAcceptsFfmpegAtDifferentLocationAndScientificFps()
    {
        var fixture = CreateFixture(executable: "/custom/jellyfin/bin/ffmpeg", fps: "1e-1");

        var parsed = TrickplayProcessParser.TryParse(42, 1234, fixture.Args, fixture.TempRoot, out var process);

        Assert.True(parsed);
        Assert.Equal(0.1D, process!.FramesPerSecond);
    }

    [Fact]
    public void TryParseDetectsKeyframeOnlyExtraction()
    {
        var fixture = CreateFixture(keyFrameOnly: true);

        var parsed = TrickplayProcessParser.TryParse(42, 1234, fixture.Args, fixture.TempRoot, out var process);

        Assert.True(parsed);
        Assert.True(process!.KeyFrameOnly);
    }

    [Theory]
    [InlineData("fps=0.1,scale_vaapi=w=640:h=360:format=nv12", 640)]
    [InlineData("fps=0.1,scale_qsv=w=640:h=360:format=nv12", 640)]
    [InlineData("setpts=N/23.976/TB,fps=0.1,scale_qsv=w=640:h=360:format=nv12", 640)]
    [InlineData("fps=0.1,libplacebo=tonemapping=bt.2390:format=yuv420p:w=960:h=540", 960)]
    public void TryParseReadsHardwareFilterWidth(string filter, int expectedWidth)
    {
        var fixture = CreateFixture(filter: filter);

        Assert.True(TrickplayProcessParser.TryParse(42, 1234, fixture.Args, fixture.TempRoot, out var process));
        Assert.Equal(expectedWidth, process!.ActualWidth);
    }

    [Fact]
    public void MissingFilterWidthDoesNotRejectOtherwiseValidProcess()
    {
        var fixture = CreateFixture(filter: "fps=0.1,scale_vaapi=format=nv12");

        Assert.True(TrickplayProcessParser.TryParse(42, 1234, fixture.Args, fixture.TempRoot, out var process));
        Assert.Null(process!.ActualWidth);
    }

    [Fact]
    public void TryParseRejectsPlaybackTranscode()
    {
        var tempRoot = CreateTempRoot();
        var args = new[]
        {
            "/usr/lib/jellyfin-ffmpeg/ffmpeg",
            "-i",
            "file:/media/movie.mkv",
            "-c:v",
            "libx264",
            Path.Combine(tempRoot, "transcodes", "stream.m3u8")
        };

        Assert.False(TrickplayProcessParser.TryParse(42, 1234, args, tempRoot, out _));
    }

    [Fact]
    public void TryParseRejectsNonImage2Output()
    {
        var fixture = CreateFixture();
        fixture.Args[^2] = "mp4";

        Assert.False(TrickplayProcessParser.TryParse(42, 1234, fixture.Args, fixture.TempRoot, out _));
    }

    [Fact]
    public void TryParseRejectsMalformedAndNonFiniteFps()
    {
        var fixture = CreateFixture(fps: "1e999");

        Assert.False(TrickplayProcessParser.TryParse(42, 1234, fixture.Args, fixture.TempRoot, out _));
    }

    [Fact]
    public void TryParseRejectsOutputOutsideJellyfinTempDirectory()
    {
        var fixture = CreateFixture();
        fixture.Args[^1] = Path.Combine(Path.GetTempPath(), "other-app", "%08d.jpg");

        Assert.False(TrickplayProcessParser.TryParse(42, 1234, fixture.Args, fixture.TempRoot, out _));
    }

    [Fact]
    public void OutputMatcherCountsOnlyTheExactNumberedSequence()
    {
        var fixture = CreateFixture();
        Assert.True(TrickplayProcessParser.TryParse(42, 1234, fixture.Args, fixture.TempRoot, out var process));

        Assert.True(process!.OutputMatcher.IsMatch("00000001.jpg"));
        Assert.False(process.OutputMatcher.IsMatch("1.jpg"));
        Assert.False(process.OutputMatcher.IsMatch("cover.jpg"));
        Assert.False(process.OutputMatcher.IsMatch("00000001.jpeg"));
    }

    private static ParserFixture CreateFixture(
        string inputName = "Movie.mkv",
        string executable = "/usr/lib/jellyfin-ffmpeg/ffmpeg",
        string fps = "0.1",
        bool keyFrameOnly = false,
        string? filter = null)
    {
        var tempRoot = CreateTempRoot();
        var inputPath = Path.Combine(Path.GetTempPath(), "media", inputName);
        var outputPattern = Path.Combine(tempRoot, "job-id", "%08d.jpg");
        var args = new List<string>
        {
            executable,
            "-loglevel",
            "error"
        };
        if (keyFrameOnly)
        {
            args.Add("-skip_frame");
            args.Add("nokey");
        }

        args.AddRange(
        [
            "-threads",
            "1",
            "-i",
            "file:" + inputPath,
            "-an",
            "-sn",
            "-vf",
            filter ?? "fps=" + fps + ",scale=trunc(min(max(iw\\,ih*(a*sar))\\,320)/2)*2:trunc(ow/(a*sar)/2)*2,format=yuv420p",
            "-threads",
            "1",
            "-c:v",
            "mjpeg",
            "-qscale:v",
            "4",
            "-fps_mode",
            "passthrough",
            "-f",
            "image2",
            outputPattern
        ]);

        return new ParserFixture(tempRoot, inputPath, args.ToArray());
    }

    private static string CreateTempRoot()
        => Path.Combine(Path.GetTempPath(), "jellyfin-trickplay-monitor-tests", "temp");

    private sealed record ParserFixture(string TempRoot, string InputPath, string[] Args);
}
