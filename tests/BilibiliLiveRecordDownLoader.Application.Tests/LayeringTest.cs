using BilibiliLiveRecordDownLoader.Application.Contracts.Accounts;
using BilibiliLiveRecordDownLoader.ViewModels;

namespace BilibiliLiveRecordDownLoader.Application.Tests;

// 领域层、契约和界面模型只用自有类型，哔哩哔哩接口和媒体处理的库换掉时不受影响
public sealed class LayeringTest
{
	[Test]
	[Arguments(typeof(StreamQuality), DisplayName = "Domain.Shared")]
	[Arguments(typeof(AppConfig), DisplayName = "Domain")]
	[Arguments(typeof(IAccountAppService), DisplayName = "Application.Contracts")]
	[Arguments(typeof(ViewModelBase), DisplayName = "ViewModels")]
	public async Task InnerLayersDoNotReferenceTheLibrariesAsync(Type type)
	{
		string?[] references = [.. type.Assembly.GetReferencedAssemblies().Select(static name => name.Name)];

		await Assert.That(references).DoesNotContain("BilibiliLive").And.DoesNotContain("MediaToolkit");
	}
}
