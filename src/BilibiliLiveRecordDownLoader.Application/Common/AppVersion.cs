namespace BilibiliLiveRecordDownLoader.Application.Common;

internal static class AppVersion
{
	public static string Current { get; } = ThisAssembly.Info.InformationalVersion.Split('+', 2)[0];
}
