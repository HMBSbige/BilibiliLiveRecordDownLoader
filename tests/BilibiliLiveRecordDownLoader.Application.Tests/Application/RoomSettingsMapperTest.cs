namespace BilibiliLiveRecordDownLoader.Application.Tests.Application;

public sealed class RoomSettingsMapperTest
{
	[Test]
	public async Task ConversionToConfigAppliesDefaultsAsync()
	{
		RoomConfig config = new RoomSettingsDto { RoomId = 1, StatusCheckInterval = TimeSpan.Zero, CodecPriority = [] }.ToConfig();

		await Assert.That((config.StatusCheckInterval, config.CodecPriority)).IsEqualTo((TimeSpan.FromSeconds(10), null));
	}
}
