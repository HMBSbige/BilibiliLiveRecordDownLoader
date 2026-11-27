namespace MediaToolkit.Tests.Samples;

// x264 对 testsrc 编码得到的 SPS，尺寸来自 ffprobe；1080 和 854 宽都要靠裁剪，都带防竞争字节
internal static class SpsSamples
{
	public const string Avc1080 = "67640028acd940780227e5c044000003000400000300f03c60c658";
	public const string Avc480 = "674d401feca06c1ef3780880000003008000001e078c18cb";
	public const string Avc444720 = "67f4001f919b280a00b76022000003000200000300781e30632c";
}
